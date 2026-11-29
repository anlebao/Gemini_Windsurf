using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Adapters;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Hubs;
using VanAn.Gateway.Realtime;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Realtime;

/// <summary>
/// Interaction Ecosystem I4 (2026-11-29): conversation→action attribution link.
///   T1     — domain ctor validation
///   T2-T4  — service: create + system message + metering; dedupe Created=false
///   T5-T7  — endpoint: non-party 404 · staff 403 · invalid input 400
///   T8-T10 — endpoint: verify-exists (ref missing / wrong tenant → 404) · happy path + idempotent
/// </summary>
public class ConversationActionI4Tests : IDisposable
{
    private static readonly TenantId Tenant = new(Guid.NewGuid());
    private static readonly Guid ShopTenantId = Tenant.Value;
    private static readonly Guid CustomerId = Guid.NewGuid();

    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;

    public ConversationActionI4Tests()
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

    // === T1: domain validation ===
    [Fact(DisplayName = "T1: ConversationActionLink ctor — rejects empty/oversized inputs")]
    public void Ctor_ValidatesInputs()
    {
        var convId = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new ConversationActionLink(Tenant, Guid.Empty, "booking", "BK-1", CustomerId));
        Assert.Throws<ArgumentException>(() => new ConversationActionLink(Tenant, convId, "  ", "BK-1", CustomerId));
        Assert.Throws<ArgumentException>(() => new ConversationActionLink(Tenant, convId, "booking", " ", CustomerId));
        Assert.Throws<ArgumentException>(() => new ConversationActionLink(Tenant, convId, "booking", new string('x', 129), CustomerId));
        Assert.Throws<ArgumentException>(() => new ConversationActionLink(Tenant, convId, "booking", "BK-1", Guid.Empty));
        Assert.Throws<ArgumentException>(() => new ConversationActionLink(Tenant, convId, "booking", "BK-1", CustomerId, new string('x', 201)));

        var ok = new ConversationActionLink(Tenant, convId, " Booking ", " BK-1 ", CustomerId, " Cắt tóc ");
        Assert.Equal("booking", ok.ActionType);         // normalized lower-case
        Assert.Equal("BK-1", ok.ActionRef);             // trimmed
        Assert.Equal("Cắt tóc", ok.ActionLabel);
        Assert.Equal(CustomerId, ok.CreatedByParticipantId);
    }

    // === T2: service create → link + system message + metering ===
    [Fact(DisplayName = "T2: RecordActionLink → created + system message in thread + conversation.action event")]
    public async Task RecordActionLink_CreatesLinkSystemMessageAndEvent()
    {
        var conv = await SeedConversationAsync();
        var metering = new CapturingMeteringClient();
        var svc = BuildMessaging(metering);

        var result = await svc.RecordActionLinkAsync(conv.Id, "booking", "BK-100", "Cắt tóc", CustomerId);

        Assert.NotNull(result);
        Assert.True(result!.Created);
        Assert.Equal("booking", result.Link.ActionType);
        Assert.Equal("BK-100", result.Link.ActionRef);
        Assert.Equal(CustomerId, result.Link.CreatedByParticipantId);

        // System message in the thread — server-formatted, sender = link creator.
        Assert.NotNull(result.SystemMessage);
        var persisted = await _context.Messages.IgnoreQueryFilters()
            .SingleAsync(m => m.ConversationId == conv.Id);
        Assert.Equal(CustomerId, persisted.SenderId);
        Assert.Contains("BK-100", persisted.Content);

        var evt = Assert.Single(metering.Events, e => e.ServiceCode == "conversation.action");
        Assert.Contains("booking", evt.MetadataJson);
        Assert.DoesNotContain("BK-100", evt.MetadataJson); // actionRef hashed, never raw
    }

    // === T3: dedupe — repeat create returns the SAME link, no second message/event ===
    [Fact(DisplayName = "T3: RecordActionLink dedupe — second call → Created=false, no dup message/event")]
    public async Task RecordActionLink_Dedupe_Idempotent()
    {
        var conv = await SeedConversationAsync();
        var metering = new CapturingMeteringClient();
        var svc = BuildMessaging(metering);

        var first = await svc.RecordActionLinkAsync(conv.Id, "booking", "BK-200", null, CustomerId);
        var second = await svc.RecordActionLinkAsync(conv.Id, "booking", "BK-200", null, CustomerId);

        Assert.True(first!.Created);
        Assert.False(second!.Created);
        Assert.Equal(first.Link.Id, second.Link.Id);
        Assert.Null(second.SystemMessage);

        Assert.Equal(1, await _context.Messages.IgnoreQueryFilters().CountAsync(m => m.ConversationId == conv.Id));
        Assert.Equal(1, metering.Events.Count(e => e.ServiceCode == "conversation.action"));
        Assert.Equal(1, await _context.ConversationActionLinks.IgnoreQueryFilters().CountAsync());
    }

    // === T4: service — unknown conversation → null ===
    [Fact(DisplayName = "T4: RecordActionLink — conversation không tồn tại → null")]
    public async Task RecordActionLink_UnknownConversation_Null()
    {
        var svc = BuildMessaging();
        var result = await svc.RecordActionLinkAsync(Guid.NewGuid(), "booking", "BK-1", null, CustomerId);
        Assert.Null(result);
    }

    // === T5: endpoint — non-party → 404 (T-I2, no existence leak) ===
    [Fact(DisplayName = "T5: endpoint — stranger device → 404")]
    public async Task Endpoint_NonParty_NotFound()
    {
        var conv = await SeedConversationAsync();
        var (controller, _, _) = BuildController(Guid.NewGuid(), tenantId: null, kind: RealtimeIdentityKind.Device);

        var result = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK-1" });
        Assert.IsType<NotFoundObjectResult>(result);
    }

    // === T6: endpoint — staff → 403 (Q-I4-6: staff-side creation deferred) ===
    [Fact(DisplayName = "T6: endpoint — staff identity → 403")]
    public async Task Endpoint_Staff_Forbidden()
    {
        var conv = await SeedConversationAsync();
        var (controller, _, _) = BuildController(Guid.NewGuid(), ShopTenantId, kind: RealtimeIdentityKind.Staff);

        var result = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK-1" });
        Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, ((ObjectResult)result).StatusCode);
    }

    // === T7: endpoint — invalid inputs rejected before persistence ===
    [Fact(DisplayName = "T7: endpoint — bad actionType / bad actionRef charset → 400")]
    public async Task Endpoint_InvalidInput_BadRequest()
    {
        var conv = await SeedConversationAsync();
        var (controller, messaging, _) = BuildController(CustomerId, tenantId: null, kind: RealtimeIdentityKind.Customer);

        var r1 = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "order", ActionRef = "X" });
        Assert.IsType<BadRequestObjectResult>(r1);

        var r2 = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK; DROP" });
        Assert.IsType<BadRequestObjectResult>(r2);

        messaging.Verify(m => m.RecordActionLinkAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // === T8: endpoint — actionRef không tồn tại trong tenant → 404 (verify-exists, KPI sạch) ===
    [Fact(DisplayName = "T8: endpoint — booking ref không tồn tại → 404")]
    public async Task Endpoint_FakeBookingRef_NotFound()
    {
        var conv = await SeedConversationAsync();
        var (controller, messaging, _) = BuildController(CustomerId, tenantId: null, kind: RealtimeIdentityKind.Customer);

        var result = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK-GHOST" });
        Assert.IsType<NotFoundObjectResult>(result);
        messaging.Verify(m => m.RecordActionLinkAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // === T9: endpoint — booking thuộc tenant khác → 404 ===
    [Fact(DisplayName = "T9: endpoint — booking của tenant khác → 404")]
    public async Task Endpoint_OtherTenantBooking_NotFound()
    {
        var conv = await SeedConversationAsync();
        var otherTenant = new TenantId(Guid.NewGuid());
        var other = new Booking(otherTenant, "BK-OTHER", Guid.NewGuid(), "Dịch vụ", 60, 100000m,
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(1), 100000m);
        _context.Bookings.Add(other);
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(CustomerId, tenantId: null, kind: RealtimeIdentityKind.Customer);
        var result = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK-OTHER" });
        Assert.IsType<NotFoundObjectResult>(result);
    }

    // === T10: endpoint — happy path 200 created → repeat 200 created=false (idempotent) ===
    [Fact(DisplayName = "T10: endpoint — booking thật → created; repeat → created=false (không dup message)")]
    public async Task Endpoint_RealBooking_CreatesThenDedupes()
    {
        var conv = await SeedConversationAsync();
        var booking = new Booking(Tenant, "BK-REAL-1", Guid.NewGuid(), "Massage 60p", 60, 250000m,
            DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(1), 250000m);
        _context.Bookings.Add(booking);
        await _context.SaveChangesAsync();

        // Real service (không mock) — kiểm chứng end-to-end link + system message.
        var svc = new RealtimeMessagingService(_context, NullLogger<RealtimeMessagingService>.Instance,
            notificationCenter: null, metering: new CapturingMeteringClient());
        var (controller, _, _) = BuildController(CustomerId, tenantId: null, kind: RealtimeIdentityKind.Customer,
            messagingOverride: svc);

        var first = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK-REAL-1" });
        var ok = Assert.IsType<OkObjectResult>(first);
        var json = Serialize(ok.Value);
        Assert.Contains("\"created\":true", json);

        var second = await controller.CreateConversationAction(conv.Id,
            new RealtimeController.CreateConversationActionRequest { ActionType = "booking", ActionRef = "BK-REAL-1" });
        var ok2 = Assert.IsType<OkObjectResult>(second);
        Assert.Contains("\"created\":false", Serialize(ok2.Value));

        Assert.Equal(1, await _context.ConversationActionLinks.IgnoreQueryFilters().CountAsync());
        var sysMsg = await _context.Messages.IgnoreQueryFilters().SingleAsync(m => m.ConversationId == conv.Id);
        Assert.Contains("BK-REAL-1", sysMsg.Content);
    }

    // === helpers ===

    private async Task<Conversation> SeedConversationAsync()
    {
        var conv = new Conversation(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        _context.Conversations.Add(conv);
        // Participant row — SendMessageAsync's participant check inside RecordActionLinkAsync.
        _context.ConversationParticipants.Add(
            new ConversationParticipant(Tenant, conv.Id, CustomerId, RealtimeParticipantRole.Customer));
        await _context.SaveChangesAsync();
        return conv;
    }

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

    private static string Serialize(object? value) => System.Text.Json.JsonSerializer.Serialize(value,
        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

    private (RealtimeController Controller, Mock<IRealtimeMessagingService> Messaging, Mock<IHubClients> HubClients) BuildController(
        Guid userId, Guid? tenantId,
        RealtimeIdentityKind kind = RealtimeIdentityKind.Customer,
        IRealtimeMessagingService? messagingOverride = null)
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
            messagingOverride ?? messaging.Object, location.Object, chatService.Object, resolver.Object, identityResolver,
            messagingHub.Object, trackingHub.Object, _context, provider,
            NullLogger<RealtimeController>.Instance, null)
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
