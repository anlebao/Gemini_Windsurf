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
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Hubs;
using VanAn.Gateway.Realtime;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using Xunit;

namespace VanAn.Core.Tests.Realtime;

/// <summary>
/// Interaction Ecosystem I1: Unified Inbox — the customer-side conversation list.
///   T1  — GET /api/realtime/my/conversations: own Shop convs w/ counterpart name+slug+logo, preview, sort
///   T2  — strict participant filter (T-I2): another customer's conversations never leak
///   T3  — guest device inbox: legacy pair (CustomerId = device guid) without participant rows
///   T4  — logged-in customer also sees guest conversations made on this device (DeviceId fallback)
///   T5  — unread counts only counterpart messages (mine excluded); totalUnread sums
///   T6  — staff identity is forbidden on the customer inbox (they use shop/conversations)
///   T7  — POST .../my/conversations/{id}/read marks only counterpart messages read
///   T8  — mark-read on a conversation the caller is not a party of → 404 (no existence leak)
///   T9  — order-subject conversations appear with a generic label
///   T10 — empty inbox → empty list + totalUnread 0
///   T11 — cap at 50 conversations
/// </summary>
public class MyConversationsI1Tests : IDisposable
{
    private static readonly TenantId Scope = new(Guid.NewGuid());

    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;

    public MyConversationsI1Tests()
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

    [Fact(DisplayName = "T1: customer inbox — own Shop conversations w/ counterpart name+slug+logo, preview, newest first")]
    public async Task MyInbox_Customer_ReturnsOwnShopConversations()
    {
        var customer = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var shopA = Guid.NewGuid();
        var shopB = Guid.NewGuid();

        SeedTenant(shopA, "Shop An Tâm", "an-tam", "logo-a.png");
        SeedTenant(shopB, "Shop Bình An", "binh-an", null);

        var convA = new Conversation(Scope, RealtimeSubjectType.Shop, shopA, customer, shopA);
        var convB = new Conversation(Scope, RealtimeSubjectType.Shop, shopB, customer, shopB);
        _context.Conversations.AddRange(convA, convB);
        _context.ConversationParticipants.AddRange(
            new ConversationParticipant(Scope, convA.Id, staff, RealtimeParticipantRole.Shop),
            new ConversationParticipant(Scope, convA.Id, customer, RealtimeParticipantRole.Customer),
            new ConversationParticipant(Scope, convB.Id, staff, RealtimeParticipantRole.Shop),
            new ConversationParticipant(Scope, convB.Id, customer, RealtimeParticipantRole.Customer));
        var msgA = new Message(Scope, convA.Id, staff, "tin shop A");
        var msgB = new Message(Scope, convB.Id, staff, "tin shop B mới hơn");
        SetSentAt(msgA, DateTime.UtcNow.AddMinutes(-10));
        SetSentAt(msgB, DateTime.UtcNow);
        _context.Messages.AddRange(msgA, msgB);
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customer);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains("Shop Bình An", json);
        Assert.Contains("an-tam", json);
        Assert.Contains("logo-a.png", json);
        Assert.Contains("tin shop B mới hơn", json);
        // Newest first — shopB (last message now) sorts above shopA.
        Assert.True(json.IndexOf("binh-an", StringComparison.Ordinal) < json.IndexOf("an-tam", StringComparison.Ordinal),
            $"sort order wrong: {json}");
    }

    [Fact(DisplayName = "T2: strict participant filter — another customer's conversations never leak (T-I2)")]
    public async Task MyInbox_Customer_DoesNotLeakOtherCustomers()
    {
        var customerA = Guid.NewGuid();
        var customerB = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var shop = Guid.NewGuid();

        // B's conversation: participant row + initiator pair both point at B.
        var convB = new Conversation(Scope, RealtimeSubjectType.Shop, shop, customerB, shop);
        _context.Conversations.Add(convB);
        _context.ConversationParticipants.AddRange(
            new ConversationParticipant(Scope, convB.Id, staff, RealtimeParticipantRole.Shop),
            new ConversationParticipant(Scope, convB.Id, customerB, RealtimeParticipantRole.Customer));
        _context.Messages.Add(new Message(Scope, convB.Id, customerB, "bí mật của B"));
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customerA);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.DoesNotContain("bí mật của B", json);
        Assert.DoesNotContain(convB.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "T3: guest device inbox — legacy pair (CustomerId = device guid) works without participant rows")]
    public async Task MyInbox_GuestDevice_ReturnsLegacyConversations()
    {
        var device = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var shop = Guid.NewGuid();
        SeedTenant(shop, "Shop Guest", "shop-guest", null);

        // Legacy order conversation: only the CustomerId pair column is set — no participant rows.
        var conv = new Conversation(Scope, Guid.NewGuid() /*orderId*/, staff, device /*customer/device*/);
        _context.Conversations.Add(conv);
        _context.Messages.Add(new Message(Scope, conv.Id, staff, "đơn đang giao"));
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, device, kind: RealtimeIdentityKind.Device);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains("đơn đang giao", json);
        Assert.Contains(conv.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "T4: logged-in customer also sees guest conversations made on this device (DeviceId fallback)")]
    public async Task MyInbox_LoggedInCustomer_IncludesDeviceConversations()
    {
        var customer = Guid.NewGuid();
        var device = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var shop = Guid.NewGuid();
        SeedTenant(shop, "Shop X", "shop-x", null);

        // Guest conv made pre-login on this device: CustomerId = device guid.
        var guestConv = new Conversation(Scope, RealtimeSubjectType.Shop, shop, device, shop);
        // Unique index (TenantId, SubjectType, SubjectId) — same shop can't host two convs, use a second shop.
        var shop2 = Guid.NewGuid();
        var memberConv = new Conversation(Scope, RealtimeSubjectType.Shop, shop2, customer, shop2);
        _context.Conversations.AddRange(guestConv, memberConv);
        _context.Messages.Add(new Message(Scope, guestConv.Id, staff, "tin lúc còn guest"));
        _context.Messages.Add(new Message(Scope, memberConv.Id, staff, "tin sau login"));
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customer, kind: RealtimeIdentityKind.Customer, deviceId: device);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains("tin lúc còn guest", json);
        Assert.Contains("tin sau login", json);
    }

    [Fact(DisplayName = "T5: unread counts only counterpart messages — my own unread-flagged messages excluded")]
    public async Task MyInbox_Unread_OnlyCountsCounterpartMessages()
    {
        var customer = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var shop = Guid.NewGuid();

        var conv = new Conversation(Scope, RealtimeSubjectType.Shop, shop, customer, shop);
        _context.Conversations.Add(conv);
        _context.Messages.AddRange(
            new Message(Scope, conv.Id, staff, "chưa đọc 1"),
            new Message(Scope, conv.Id, staff, "chưa đọc 2"),
            new Message(Scope, conv.Id, customer, "tin của tôi"));
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customer);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains("\"unreadCount\":2", json);
        Assert.Contains("\"totalUnread\":2", json);
    }

    [Fact(DisplayName = "T6: staff identity is forbidden on the customer inbox")]
    public async Task MyInbox_Staff_IsForbidden()
    {
        var (controller, _, _) = BuildController(_context, Guid.NewGuid(), tenantId: Guid.NewGuid(), kind: RealtimeIdentityKind.Staff);

        var result = await controller.GetMyConversations(CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, status.StatusCode);
    }

    [Fact(DisplayName = "T7: mark-read marks only counterpart messages, leaves mine unread")]
    public async Task MyMarkRead_Participant_MarksOnlyCounterpartMessages()
    {
        var customer = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var shop = Guid.NewGuid();

        var conv = new Conversation(Scope, RealtimeSubjectType.Shop, shop, customer, shop);
        _context.Conversations.Add(conv);
        var mine = new Message(Scope, conv.Id, customer, "tin của tôi");
        var theirs = new Message(Scope, conv.Id, staff, "tin của shop");
        _context.Messages.AddRange(mine, theirs);
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customer);
        var result = await controller.MarkMyConversationRead(conv.Id, CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains("\"markedRead\":1", json);
        Assert.True(await _context.Messages.Where(m => m.Id == theirs.Id).Select(m => m.IsRead).SingleAsync());
        Assert.False(await _context.Messages.Where(m => m.Id == mine.Id).Select(m => m.IsRead).SingleAsync());
    }

    [Fact(DisplayName = "T8: mark-read on a conversation the caller is not a party of → 404 (no existence leak)")]
    public async Task MyMarkRead_NonParticipant_NotFound()
    {
        var customerA = Guid.NewGuid();
        var customerB = Guid.NewGuid();
        var conv = new Conversation(Scope, RealtimeSubjectType.Shop, Guid.NewGuid(), customerB, Guid.NewGuid());
        _context.Conversations.Add(conv);
        _context.Messages.Add(new Message(Scope, conv.Id, customerB, "không phải của A"));
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customerA);
        var result = await controller.MarkMyConversationRead(conv.Id, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
        Assert.False(await _context.Messages.Where(m => m.ConversationId == conv.Id).Select(m => m.IsRead).SingleAsync());
    }

    [Fact(DisplayName = "T9: order-subject conversations appear with a generic label")]
    public async Task MyInbox_OrderConversations_AppearWithGenericLabel()
    {
        var customer = Guid.NewGuid();
        var shipper = Guid.NewGuid();
        var conv = new Conversation(Scope, Guid.NewGuid() /*orderId*/, shipper, customer);
        _context.Conversations.Add(conv);
        _context.Messages.Add(new Message(Scope, conv.Id, shipper, "sắp tới nơi"));
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customer);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains(conv.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Order", json); // subjectType surfaced for the UI icon/label
    }

    [Fact(DisplayName = "T10: empty inbox → empty list + totalUnread 0")]
    public async Task MyInbox_Empty_ReturnsEmpty()
    {
        var (controller, _, _) = BuildController(_context, Guid.NewGuid());
        var result = await controller.GetMyConversations(CancellationToken.None);

        var json = SerializeOk(result);
        Assert.Contains("\"totalUnread\":0", json);
        Assert.Contains("\"conversations\":[]", json);
    }

    [Fact(DisplayName = "T11: inbox caps at 50 conversations")]
    public async Task MyInbox_CappedAt50()
    {
        var customer = Guid.NewGuid();
        var staff = Guid.NewGuid();
        for (var i = 0; i < 55; i++)
        {
            var shop = Guid.NewGuid();
            var conv = new Conversation(Scope, RealtimeSubjectType.Shop, shop, customer, shop);
            var msg = new Message(Scope, conv.Id, staff, $"tin {i}");
            SetSentAt(msg, DateTime.UtcNow.AddMinutes(-i));
            _context.Conversations.Add(conv);
            _context.Messages.Add(msg);
        }
        await _context.SaveChangesAsync();

        var (controller, _, _) = BuildController(_context, customer);
        var result = await controller.GetMyConversations(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var itemsProp = ok.Value!.GetType().GetProperty("conversations");
        var items = (System.Collections.IEnumerable)itemsProp!.GetValue(ok.Value)!;
        var count = items.Cast<object>().Count();
        Assert.Equal(50, count);
    }

    // === helpers ===

    private void SeedTenant(Guid tenantId, string name, string slug, string? logoUrl)
    {
        var settings = TenantSettings.Empty().WithSlug(slug).WithLogoUrl(logoUrl);
        _context.Tenants.Add(Tenant.CreateCompany(new TenantId(tenantId), name, settings));
    }

    private static void SetSentAt(Message m, DateTime sentAt)
        => typeof(Message).GetProperty(nameof(Message.SentAt))!.SetValue(m, sentAt);

    private static string SerializeOk(IActionResult result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        return System.Text.Json.JsonSerializer.Serialize(ok.Value, new System.Text.Json.JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        });
    }

    private (RealtimeController Controller, Mock<IRealtimeMessagingService> Messaging, Mock<IHubClients> HubClients) BuildController(
        IVanAnDbContext dbContext, Guid userId, Guid? tenantId = null,
        RealtimeIdentityKind kind = RealtimeIdentityKind.Customer, Guid? deviceId = null)
    {
        var identity = new RealtimeIdentity(userId, kind, tenantId, deviceId);

        var messaging = new Mock<IRealtimeMessagingService>();
        var chatService = new Mock<IChatService>();
        var location = new Mock<ILiveLocationService>();
        var resolver = new Mock<IRealtimeSubjectResolver>();

        var identityResolver = new RealtimeIdentityResolver(
            new IRealtimeTokenValidator[] { new StubValidator(identity) },
            NullLogger<RealtimeIdentityResolver>.Instance);

        var provider = new ServiceCollection().BuildServiceProvider();

        var (messagingHub, hubClients) = HubMock<MessagingHub>();
        var (trackingHub, _) = HubMock<TrackingHub>();

        var controller = new RealtimeController(
            messaging.Object, location.Object, chatService.Object, resolver.Object, identityResolver,
            messagingHub.Object, trackingHub.Object, dbContext, provider,
            NullLogger<RealtimeController>.Instance)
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
}
