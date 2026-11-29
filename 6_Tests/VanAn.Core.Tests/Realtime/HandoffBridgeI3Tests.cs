using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Adapters;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Hubs;
using VanAn.Gateway.Realtime;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Realtime;

/// <summary>
/// Interaction Ecosystem I3 (2026-11-29): AI↔human handoff bridge + staff AI-context viewer.
///   T1-T4 — service/domain: ExternalRef stamp + first-handoff-wins + handoff metering
///   T5-T6 — send path: AiSessionId → externalRef "ai-session:{sid}"; invalid → 400
///   T7-T9 — ai-context endpoint: ownership 404, linked → mapped messages, unlinked → 204
///   T10   — MarkShopConversationRead ownership fix (staff of another shop → 404)
///   T11   — shop inbox DTO carries hasAiContext/aiSessionRef
///   T12   — ai-context platform-tenant fallback (concierge sessions, RV fix)
/// </summary>
public class HandoffBridgeI3Tests : IDisposable
{
    private static readonly TenantId Tenant = new(Guid.NewGuid());
    private static readonly Guid ShopTenantId = Tenant.Value;
    private static readonly Guid CustomerId = Guid.NewGuid();

    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;

    public HandoffBridgeI3Tests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();
        var efServiceProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        _context = new VanAnDbContext(options);
        _context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    // === T1: ensure with aiSessionId stamps ExternalRef on the created conversation ===
    [Fact(DisplayName = "T1: ensure with externalRef → ExternalRef = ai-session:{sid} persisted")]
    public async Task Ensure_WithExternalRef_StampsConversation()
    {
        var svc = BuildMessaging();
        var conv = await svc.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId,
            RealtimeParticipantRole.Customer, RealtimeParticipantRole.Shop,
            externalRef: "ai-session:sess-abc-123");

        Assert.NotNull(conv);
        Assert.Equal("ai-session:sess-abc-123", conv!.ExternalRef);

        var reloaded = await _context.Conversations.IgnoreQueryFilters().FirstAsync(c => c.Id == conv.Id);
        Assert.Equal("ai-session:sess-abc-123", reloaded.ExternalRef);
    }

    // === T2: ensure without externalRef → ExternalRef stays null ===
    [Fact(DisplayName = "T2: ensure without externalRef → ExternalRef null")]
    public async Task Ensure_WithoutExternalRef_LeavesNull()
    {
        var svc = BuildMessaging();
        var conv = await svc.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);

        Assert.NotNull(conv);
        Assert.Null(conv!.ExternalRef);
    }

    // === T3: first-handoff-wins — a later handoff id does NOT overwrite the link ===
    [Fact(DisplayName = "T3: SetExternalRef — same idempotent, different throws (first-handoff-wins)")]
    public async Task SetExternalRef_FirstHandoffWins()
    {
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        conv.SetExternalRef("ai-session:first");
        conv.SetExternalRef("ai-session:first"); // idempotent no-op
        Assert.Equal("ai-session:first", conv.ExternalRef);

        Assert.Throws<InvalidOperationException>(() => conv.SetExternalRef("ai-session:second"));
        Assert.Equal("ai-session:first", conv.ExternalRef);
        Assert.Throws<ArgumentException>(() => new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, Guid.NewGuid(), ShopTenantId)
            .SetExternalRef("   "));

        // Re-ensure on an existing row (human keeps chatting after handoff) does not
        // touch the link — only the create branch stamps it.
        var svc = BuildMessaging();
        await svc.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId,
            externalRef: "ai-session:from-ensure");
        var again = await svc.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        Assert.Equal("ai-session:from-ensure", again!.ExternalRef);
    }

    // === T4: handoff metering — conversation.handoff fires with a HASHED sessionRef ===
    [Fact(DisplayName = "T4: handoff conversation emits conversation.handoff (hashed sessionRef, never raw)")]
    public async Task Ensure_HandoffConversation_EmitsHandoffEvent()
    {
        var metering = new CapturingMeteringClient();
        var svc = BuildMessaging(metering);

        var conv = await svc.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId,
            externalRef: "ai-session:raw-session-id");

        Assert.NotNull(conv);
        Assert.Contains(metering.Events, e => e.ServiceCode == "conversation.started");
        var handoff = Assert.Single(metering.Events, e => e.ServiceCode == "conversation.handoff");
        Assert.Contains("sessionRef", handoff.MetadataJson);
        Assert.DoesNotContain("raw-session-id", handoff.MetadataJson); // hashed, never raw (W2a)
    }

    // === T5: send path — AiSessionId on the request → ensure receives ai-session:{sid} ===
    [Fact(DisplayName = "T5: SendMessage with AiSessionId → ensure stamps ai-session:{sid} externalRef")]
    public async Task SendMessage_AiSessionId_PassesExternalRef()
    {
        var customerId = Guid.NewGuid();
        var (controller, messaging, _) = BuildController(customerId, tenantId: null, kind: RealtimeIdentityKind.Customer);
        messaging.Setup(m => m.EnsureConversationAsync(
                It.IsAny<TenantId>(), It.IsAny<RealtimeSubjectType>(), It.IsAny<Guid>(),
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((TenantId t, RealtimeSubjectType st, Guid sid, Guid init, Guid counter, string ir, string cr, string? extRef, CancellationToken _)
                     => new Conversation(t, st, sid, init, counter));
        messaging.Setup(m => m.SendMessageAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((Guid c, Guid s, string content, CancellationToken _) => new Message(Tenant, c, s, content));

        var result = await controller.SendMessage(
            new RealtimeController.SendRealtimeMessageRequest
            {
                SubjectType = nameof(RealtimeSubjectType.Shop),
                SubjectId = ShopTenantId,
                Content = "shop ơi còn hàng không",
                AiSessionId = "widget-session-42"
            }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        messaging.Verify(m => m.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, customerId, ShopTenantId,
            It.IsAny<string>(), RealtimeParticipantRole.Shop,
            "ai-session:widget-session-42", It.IsAny<CancellationToken>()), Times.Once);
    }

    // === T6: malformed AiSessionId rejected before it can reach the ExternalRef column ===
    [Fact(DisplayName = "T6: invalid AiSessionId → 400 (injection guard)")]
    public async Task SendMessage_InvalidAiSessionId_BadRequest()
    {
        var (controller, messaging, _) = BuildController(Guid.NewGuid(), tenantId: null, kind: RealtimeIdentityKind.Customer);

        var result = await controller.SendMessage(
            new RealtimeController.SendRealtimeMessageRequest
            {
                SubjectType = nameof(RealtimeSubjectType.Shop),
                SubjectId = ShopTenantId,
                Content = "hi",
                AiSessionId = "bad session; DROP TABLE"
            }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        messaging.Verify(m => m.EnsureConversationAsync(
            It.IsAny<TenantId>(), It.IsAny<RealtimeSubjectType>(), It.IsAny<Guid>(),
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // === T7: ai-context — staff of the conversation's tenant gets the mapped session view ===
    [Fact(DisplayName = "T7: ai-context — staff views linked AI session (role/text/sentAt only)")]
    public async Task AiContext_StaffWithLinkedSession_ReturnsMappedMessages()
    {
        var staffId = Guid.NewGuid();
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        conv.SetExternalRef("ai-session:sess-77");
        _context.Conversations.Add(conv);
        await _context.SaveChangesAsync();

        var forwarder = BuildForwarder("""{"sessionId":"sess-77","messages":[{"role":"user","content":"còn áo size L không","createdAtUtc":"2026-11-29T10:00:00Z"},{"role":"assistant","content":"dạ còn ạ","createdAtUtc":"2026-11-29T10:00:02Z","intent":"product_availability","confidence":0.9}]}""");
        var (controller, _, _) = BuildController(staffId, ShopTenantId, kind: RealtimeIdentityKind.Staff, aiForwarder: forwarder);

        var result = await controller.GetShopConversationAiContext(conv.Id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = Serialize(ok.Value);
        Assert.Contains("còn áo size L không", json);
        Assert.Contains("dạ còn ạ", json);
        Assert.DoesNotContain("confidence", json);   // internal fields never leave the boundary
        Assert.DoesNotContain("intent", json);
    }

    private static string Serialize(object? value) => System.Text.Json.JsonSerializer.Serialize(value, Json);

    // === T8: ai-context — staff of ANOTHER tenant → 404 (no existence leak, T-I2) ===
    [Fact(DisplayName = "T8: ai-context — cross-tenant staff gets 404")]
    public async Task AiContext_CrossTenantStaff_NotFound()
    {
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        conv.SetExternalRef("ai-session:sess-x");
        _context.Conversations.Add(conv);
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(Guid.NewGuid(), Guid.NewGuid(), kind: RealtimeIdentityKind.Staff);

        var result = await controller.GetShopConversationAiContext(conv.Id, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(result);
    }

    // === T9: ai-context — conversation without a handoff link → 204 ===
    [Fact(DisplayName = "T9: ai-context — unlinked conversation → 204")]
    public async Task AiContext_UnlinkedConversation_NoContent()
    {
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        _context.Conversations.Add(conv);
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(Guid.NewGuid(), ShopTenantId, kind: RealtimeIdentityKind.Staff);

        var result = await controller.GetShopConversationAiContext(conv.Id, CancellationToken.None);
        Assert.IsType<NoContentResult>(result);
    }

    // === T12: ai-context — concierge sessions live under the platform pseudo-tenant ===
    [Fact(DisplayName = "T12: ai-context — empty under shop tenant → retried under platform tenant")]
    public async Task AiContext_ConciergeSession_FallsBackToPlatformTenant()
    {
        var staffId = Guid.NewGuid();
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        conv.SetExternalRef("ai-session:concierge-sid-1");
        _context.Conversations.Add(conv);
        await _context.SaveChangesAsync();

        var forwarder = BuildForwarder(
            """{"sessionId":"concierge-sid-1","messages":[]}""",
            """{"sessionId":"concierge-sid-1","messages":[{"role":"user","content":"tìm quán ăn gần đây","createdAtUtc":"2026-11-29T10:00:00Z"}]}""");
        var (controller, _, _) = BuildController(staffId, ShopTenantId, kind: RealtimeIdentityKind.Staff, aiForwarder: forwarder);

        var result = await controller.GetShopConversationAiContext(conv.Id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Contains("tìm quán ăn gần đây", Serialize(ok.Value));
    }

    // === T10: MarkShopConversationRead — cross-tenant staff → 404 (pre-existing gap fix) ===
    [Fact(DisplayName = "T10: mark-read — staff of another shop gets 404 (ownership fix)")]
    public async Task MarkShopRead_CrossTenantStaff_NotFound()
    {
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        _context.Conversations.Add(conv);
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(Guid.NewGuid(), Guid.NewGuid(), kind: RealtimeIdentityKind.Staff);

        var result = await controller.MarkShopConversationRead(conv.Id, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(result);
    }

    // === T11: shop inbox — hasAiContext + aiSessionRef ride the conversation DTO ===
    [Fact(DisplayName = "T11: shop inbox — handoff conversation carries hasAiContext")]
    public async Task ShopInbox_HandoffConversation_HasAiContext()
    {
        var staffId = Guid.NewGuid();
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        conv.SetExternalRef("ai-session:sess-9");
        _context.Conversations.Add(conv);
        await _context.SaveChangesAsync();

        var (controller, messaging, _) = BuildController(staffId, ShopTenantId);
        messaging.Setup(m => m.GetConversationsAsync(It.IsAny<RealtimeSubjectType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(new List<Conversation> { conv });
        messaging.Setup(m => m.GetHistoryAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(new List<Message>());

        var result = await controller.GetShopConversations(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = Serialize(ok.Value);
        Assert.Contains("\"hasAiContext\":true", json);
        Assert.Contains("ai-session:sess-9", json);
    }

    // === helpers ===

    private RealtimeMessagingService BuildMessaging(IMeteringClient? metering = null)
        => new(_context, NullLogger<RealtimeMessagingService>.Instance,
               notificationCenter: null, metering: metering);

    private sealed class CapturingMeteringClient : IMeteringClient
    {
        public List<MeteringUsageEvent> Events { get; } = new();
        public Task<bool> RecordUsageAsync(MeteringUsageEvent evt, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { lock (Events) Events.Add(evt); return Task.FromResult(true); }
        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> events, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { lock (Events) Events.AddRange(events); return Task.FromResult(true); }
        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId, string serviceCode, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult<MeteringBalanceCheck?>(null);
    }

    /// <summary>Enabled forwarder backed by a stub HTTP handler returning bodies in call order.</summary>
    private static TenantAiForwarder BuildForwarder(params string[] responseBodies)
    {
        var handler = new StubHandler(responseBodies);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://vanan-ai-stub/") };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TenantAi:CtxSigningSecret"] = "test-secret" })
            .Build();
        return new TenantAiForwarder(http, config, NullLogger<TenantAiForwarder>.Instance);
    }

    private sealed class StubHandler(string[] bodies) : HttpMessageHandler
    {
        private int _call;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = bodies[Math.Min(_call++, bodies.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private (RealtimeController Controller, Mock<IRealtimeMessagingService> Messaging, Mock<IHubClients> HubClients) BuildController(
        Guid userId, Guid? tenantId,
        RealtimeIdentityKind kind = RealtimeIdentityKind.Staff,
        TenantAiForwarder? aiForwarder = null)
    {
        var identity = new RealtimeIdentity(userId, kind, tenantId);

        var messaging = new Mock<IRealtimeMessagingService>();
        messaging.Setup(m => m.GetConversationsAsync(It.IsAny<RealtimeSubjectType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(new List<Conversation>());
        messaging.Setup(m => m.GetHistoryAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(new List<Message>());

        var chatService = new Mock<IChatService>();
        var location = new Mock<ILiveLocationService>();
        var resolver = new Mock<IRealtimeSubjectResolver>();
        resolver.Setup(r => r.ResolveTenantAsync(It.IsAny<RealtimeSubjectType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Tenant);

        var identityResolver = new RealtimeIdentityResolver(
            new IRealtimeTokenValidator[] { new StubValidator(identity) },
            NullLogger<RealtimeIdentityResolver>.Instance);

        var services = new ServiceCollection();
        services.AddKeyedScoped<IRealtimeParticipantAuthorizer>(
            RealtimeSubjectType.Shop, (_, _) => new StubAuthorizer());
        services.AddKeyedScoped<IRealtimeParticipantAuthorizer>(
            RealtimeSubjectType.Order, (_, _) => new StubAuthorizer());
        var provider = services.BuildServiceProvider();

        var (messagingHub, hubClients) = HubMock<MessagingHub>();
        var (trackingHub, _) = HubMock<TrackingHub>();

        var controller = new RealtimeController(
            messaging.Object, location.Object, chatService.Object, resolver.Object, identityResolver,
            messagingHub.Object, trackingHub.Object, _context, provider,
            NullLogger<RealtimeController>.Instance, aiForwarder)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        return (controller, messaging, hubClients);
    }

    private static (Mock<IHubContext<T>> Hub, Mock<IHubClients> Clients) HubMock<T>() where T : Hub
    {
        var proxy = new Mock<IClientProxy>();
        proxy.Setup(p => p.SendCoreAsync(It.IsAny<string>(), It.IsAny<object?[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy.Object);

        var hub = new Mock<IHubContext<T>>();
        hub.Setup(h => h.Clients).Returns(clients.Object);
        return (hub, clients);
    }

    private sealed class StubValidator(RealtimeIdentity? identity) : IRealtimeTokenValidator
    {
        public string Name => "Stub";

        public Task<RealtimeIdentity?> ValidateAsync(HttpContext httpContext, CancellationToken ct = default)
            => Task.FromResult(identity);
    }

    private sealed class StubAuthorizer : IRealtimeParticipantAuthorizer
    {
        public Task<bool> CanAccessAsync(RealtimeSubjectType subjectType, Guid subjectId, Guid userId, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> CanAccessAsync(RealtimeSubjectType subjectType, Guid subjectId, Guid userId, Guid? tenantId, CancellationToken ct = default)
            => Task.FromResult(true);
    }
}
