using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Adapters;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Realtime;

/// <summary>
/// Realtime Platform P2 (2026-09-17): generic messaging + live location + order authorizer.
/// SQLite in-memory, kept open per test (same harness as ChatServiceTests).
/// </summary>
public class RealtimePlatformP2Tests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly RealtimeMessagingService _messaging;
    private readonly LiveLocationService _location;
    private readonly OrderRealtimeAuthorizer _authorizer;

    private static readonly Guid TenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherTenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly TenantId Tenant = new(TenantGuid);
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid ShopTenantId = Guid.NewGuid();
    private static readonly Guid GuestDeviceId = Guid.NewGuid();
    private static readonly Guid ShipperId = Guid.NewGuid();
    private static readonly Guid StrangerId = Guid.NewGuid();

    public RealtimePlatformP2Tests()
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

        _messaging = new RealtimeMessagingService(_context, NullLogger<RealtimeMessagingService>.Instance);
        _location = new LiveLocationService(_context, NullLogger<LiveLocationService>.Instance);
        _authorizer = new OrderRealtimeAuthorizer(_context, NullLogger<OrderRealtimeAuthorizer>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    // === T1: generic shop conversation is created with the subject keys ===
    [Fact(DisplayName = "T1: EnsureConversation_ShopSubject_CreatesWithSubjectKeys")]
    public async Task EnsureConversation_ShopSubject_CreatesWithSubjectKeys()
    {
        var conversation = await _messaging.EnsureConversationAsync(
            Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);

        Assert.NotNull(conversation);
        Assert.Equal(RealtimeSubjectType.Shop.ToString(), conversation!.SubjectType);
        Assert.Equal(ShopTenantId, conversation.SubjectId);
        Assert.Equal(Guid.Empty, conversation.OrderId); // no order behind a shop chat
        Assert.Equal(CustomerId, conversation.CustomerId);
    }

    // === T2: EnsureConversation is idempotent per (tenant, subjectType, subjectId) ===
    [Fact(DisplayName = "T2: EnsureConversation_IsIdempotent")]
    public async Task EnsureConversation_IsIdempotent()
    {
        var first = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        var second = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);

        Assert.NotNull(first);
        Assert.Equal(first!.Id, second!.Id);
    }

    // === T3 (F2 regression): two non-order conversations in one tenant must not collide ===
    // Before P2 the unique index was on OrderId alone — every shop conversation carries
    // OrderId = Guid.Empty, so the second one violated the index.
    [Fact(DisplayName = "T3: EnsureConversation_TwoShopSubjectsInSameTenant_NoCollision")]
    public async Task EnsureConversation_TwoShopSubjectsInSameTenant_NoCollision()
    {
        var shopA = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, Guid.NewGuid(), CustomerId, ShopTenantId);
        var shopB = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, Guid.NewGuid(), CustomerId, ShopTenantId);

        Assert.NotNull(shopA);
        Assert.NotNull(shopB);
        Assert.NotEqual(shopA!.Id, shopB!.Id);
    }

    // === T4: participants are registered and authorize send/receive ===
    [Fact(DisplayName = "T4: EnsureConversation_RegistersParticipants_IsParticipant")]
    public async Task EnsureConversation_RegistersParticipants()
    {
        var conversation = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);

        Assert.True(await _messaging.IsParticipantAsync(conversation!.Id, CustomerId));
        Assert.True(await _messaging.IsParticipantAsync(conversation.Id, ShopTenantId));
        Assert.False(await _messaging.IsParticipantAsync(conversation.Id, StrangerId));
    }

    // === T5: a non-participant cannot send ===
    [Fact(DisplayName = "T5: SendMessage_NonParticipant_Throws")]
    public async Task SendMessage_NonParticipant_Throws()
    {
        var conversation = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _messaging.SendMessageAsync(conversation!.Id, StrangerId, "hello?"));
    }

    // === T6: history is bounded and returned oldest-first ===
    [Fact(DisplayName = "T6: GetHistory_IsBoundedAndAscending")]
    public async Task GetHistory_IsBoundedAndAscending()
    {
        var conversation = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);

        for (var i = 1; i <= 5; i++)
            await _messaging.SendMessageAsync(conversation!.Id, CustomerId, $"msg {i}");

        var history = await _messaging.GetHistoryAsync(conversation!.Id, take: 3);

        Assert.Equal(3, history.Count);
        Assert.Equal(new[] { "msg 3", "msg 4", "msg 5" }, history.Select(m => m.Content));
        Assert.True(history[0].SentAt <= history[^1].SentAt);
    }

    // === T7: generic location ping round-trip ===
    [Fact(DisplayName = "T7: RecordPing_ShopSubject_GetLatestAndHistory")]
    public async Task RecordPing_ShopSubject_GetLatestAndHistory()
    {
        await _location.RecordPingAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, 10.80, 106.70);
        await _location.RecordPingAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, 10.81, 106.71);

        var latest = await _location.GetLatestAsync(RealtimeSubjectType.Shop, ShopTenantId);
        var history = await _location.GetHistoryAsync(RealtimeSubjectType.Shop, ShopTenantId);

        Assert.NotNull(latest);
        Assert.Equal(10.81, latest!.Latitude);
        Assert.Equal(CustomerId, latest.TrackerId);
        Assert.Equal(Guid.Empty, latest.DeliveryTaskId); // generic subject has no DeliveryTask
        Assert.Equal(2, history.Count);
    }

    // === T8: delivery pings keep the legacy DeliveryTaskId column populated ===
    [Fact(DisplayName = "T8: RecordPing_DeliverySubject_KeepsLegacyDeliveryTaskId")]
    public async Task RecordPing_DeliverySubject_KeepsLegacyDeliveryTaskId()
    {
        var taskId = Guid.NewGuid();

        await _location.RecordPingAsync(Tenant, RealtimeSubjectType.Delivery, taskId, ShipperId, 10.82, 106.72);

        var latest = await _location.GetLatestAsync(RealtimeSubjectType.Delivery, taskId);
        Assert.NotNull(latest);
        Assert.Equal(taskId, latest!.DeliveryTaskId);
        Assert.Equal(taskId, latest.SubjectId);
        Assert.Equal(RealtimeSubjectType.Delivery.ToString(), latest.SubjectType);

        // Legacy query path (DeliveryWorkflowService.GetTrackingHistoryAsync) still matches.
        var legacy = await _context.DeliveryTrackings
            .IgnoreQueryFilters()
            .Where(t => t.DeliveryTaskId == taskId)
            .ToListAsync();
        Assert.Single(legacy);
    }

    // === T9: legacy Conversation ctor keeps SubjectId == OrderId (SC7 no-regression) ===
    [Fact(DisplayName = "T9: LegacyConversationCtor_BackfillsOrderSubject")]
    public void LegacyConversationCtor_BackfillsOrderSubject()
    {
        var orderId = Guid.NewGuid();

        var conversation = new Conversation(Tenant, orderId, ShipperId, CustomerId);

        Assert.Equal(RealtimeSubjectType.Order.ToString(), conversation.SubjectType);
        Assert.Equal(orderId, conversation.SubjectId);
        Assert.Equal(orderId, conversation.OrderId);
    }

    // === T10: order authorizer — shipper, owner, guest device allowed; stranger denied ===
    [Fact(DisplayName = "T10: OrderAuthorizer_AllowsShipperOwnerGuest_DeniesStranger")]
    public async Task OrderAuthorizer_AllowsShipperOwnerGuest_DeniesStranger()
    {
        var customer = new Customer(Tenant, "Test Customer", "0901234567");
        SetProp(customer, "Id", CustomerId);
        _context.Customers.Add(customer);

        var orderId = Guid.NewGuid();
        var order = new Order(Tenant, null, 0);
        SetProp(order, "Id", orderId);
        SetProp(order, "OrderId", new OrderId(orderId));
        SetProp(order, "OrderType", "DELIVERY");
        SetProp(order, "CustomerId", CustomerId);
        _context.Orders.Add(order);

        var task = new DeliveryTask(Tenant, orderId, ShipperId, 10.8, 106.7);
        _context.DeliveryTasks.Add(task);

        // Guest order (no CustomerId) linked by device id — P1 D6 identity model.
        var guestOrderId = Guid.NewGuid();
        var guestOrder = new Order(Tenant, null, 0);
        SetProp(guestOrder, "Id", guestOrderId);
        SetProp(guestOrder, "OrderId", new OrderId(guestOrderId));
        SetProp(guestOrder, "OrderType", "DELIVERY");
        SetProp(guestOrder, "CustomerDeviceId", GuestDeviceId.ToString());
        _context.Orders.Add(guestOrder);

        await _context.SaveChangesAsync();

        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, ShipperId));
        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, CustomerId));
        Assert.False(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, StrangerId));
        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, guestOrderId, GuestDeviceId));
        Assert.False(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, guestOrderId, StrangerId));
    }

    // === T10b (comms matrix card #1, 2026-12-29): staff của tenant sở hữu đơn được vào
    // comms (chat + tracking + location/latest — cùng 1 authorizer qua tenant-aware overload) ===
    [Fact(DisplayName = "T10b: OrderAuthorizer_StaffSameTenant_Allowed")]
    public async Task OrderAuthorizer_StaffSameTenant_Allowed()
    {
        var orderId = Guid.NewGuid();
        var order = new Order(Tenant, null, 0);
        SetProp(order, "Id", orderId);
        SetProp(order, "OrderId", new OrderId(orderId));
        SetProp(order, "OrderType", "DELIVERY");
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();

        // Staff user — KHÔNG phải shipper/buyer/participant: chỉ tenant JWT khớp mới được vào.
        var staffUserId = Guid.NewGuid();
        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, staffUserId, TenantGuid));
    }

    // === T10c: staff tenant khác → deny (negative trước positive — default-deny giữ nguyên) ===
    [Fact(DisplayName = "T10c: OrderAuthorizer_StaffOtherTenant_Denied")]
    public async Task OrderAuthorizer_StaffOtherTenant_Denied()
    {
        var orderId = Guid.NewGuid();
        var order = new Order(Tenant, null, 0);
        SetProp(order, "Id", orderId);
        SetProp(order, "OrderId", new OrderId(orderId));
        SetProp(order, "OrderType", "DELIVERY");
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();

        var staffUserId = Guid.NewGuid();
        Assert.False(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, staffUserId, OtherTenantGuid));
        // userId-only path cũng deny — staff không có quan hệ nào khác với đơn.
        Assert.False(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, staffUserId));
    }

    // === T10d: tenantId null/empty → fall through về userId logic (customer/guest path y nguyên) ===
    [Fact(DisplayName = "T10d: OrderAuthorizer_NullOrEmptyTenant_FallsBackToUserIdLogic")]
    public async Task OrderAuthorizer_NullOrEmptyTenant_FallsBackToUserIdLogic()
    {
        var customer = new Customer(Tenant, "Test Customer", "0901234567");
        SetProp(customer, "Id", CustomerId);
        _context.Customers.Add(customer);

        var orderId = Guid.NewGuid();
        var order = new Order(Tenant, null, 0);
        SetProp(order, "Id", orderId);
        SetProp(order, "OrderId", new OrderId(orderId));
        SetProp(order, "OrderType", "DELIVERY");
        SetProp(order, "CustomerId", CustomerId);
        _context.Orders.Add(order);

        var task = new DeliveryTask(Tenant, orderId, ShipperId, 10.8, 106.7);
        _context.DeliveryTasks.Add(task);
        await _context.SaveChangesAsync();

        // tenantId=null/empty không mở thêm quyền cho stranger.
        Assert.False(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, StrangerId, (Guid?)null));
        Assert.False(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, StrangerId, Guid.Empty));

        // Các path userId cũ vẫn hoạt động khi overload tenant-aware được gọi.
        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, ShipperId, (Guid?)null));
        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, CustomerId, Guid.Empty));
    }

    // === T10e: staff trên đơn đã có conversation → send → participant row RoleCode='Shop'
    // (EnsureOrderParticipantsAsync path — RealtimeController gọi EnsureParticipantAsync với
    // identity.RoleCode, staff tự resolve = 'Shop'). ===
    [Fact(DisplayName = "T10e: OrderComms_StaffParticipant_RegisteredAsShop")]
    public async Task OrderComms_StaffParticipant_RegisteredAsShop()
    {
        var customer = new Customer(Tenant, "Test Customer", "0901234567");
        SetProp(customer, "Id", CustomerId);
        _context.Customers.Add(customer);

        var orderId = Guid.NewGuid();
        var order = new Order(Tenant, null, 0);
        SetProp(order, "Id", orderId);
        SetProp(order, "OrderId", new OrderId(orderId));
        SetProp(order, "OrderType", "DELIVERY");
        SetProp(order, "CustomerId", CustomerId);
        _context.Orders.Add(order);

        var conversation = new Conversation(Tenant, orderId, ShipperId, CustomerId);
        _context.Conversations.Add(conversation);
        await _context.SaveChangesAsync();

        var staffUserId = Guid.NewGuid();
        await _messaging.EnsureParticipantAsync(conversation, staffUserId, RealtimeParticipantRole.Shop, CancellationToken.None);

        var row = await _context.ConversationParticipants
            .IgnoreQueryFilters()
            .SingleAsync(p => p.ConversationId == conversation.Id && p.ParticipantId == staffUserId);
        Assert.Equal(RealtimeParticipantRole.Shop, row.RoleCode);
        Assert.True(row.IsActive);

        // Participant row cũng tự grant access qua userId path (dự phòng ngoài tenant branch).
        Assert.True(await _authorizer.CanAccessAsync(RealtimeSubjectType.Order, orderId, staffUserId, TenantGuid));
    }

    // === T11: multi-tenancy — same subject id in another tenant is a different conversation ===
    [Fact(DisplayName = "T11: EnsureConversation_IsTenantScoped")]
    public async Task EnsureConversation_IsTenantScoped()
    {
        var subjectId = Guid.NewGuid();

        var a = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, subjectId, CustomerId, ShopTenantId);
        var b = await _messaging.EnsureConversationAsync(new TenantId(OtherTenantGuid), RealtimeSubjectType.Shop, subjectId, CustomerId, ShopTenantId);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a!.Id, b!.Id);
    }

    // === T12 (2026-11-13): one conversation PER CUSTOMER for a Shop subject ===
    // Before this change a shop had exactly ONE thread shared by every customer/guest —
    // a second account on the same shop saw the previous account's chat. CustomerId now
    // holds the initiator id, so each customer gets their own isolated thread.
    [Fact(DisplayName = "T12: EnsureConversation_ShopSubject_PerCustomerIsolation")]
    public async Task EnsureConversation_ShopSubject_PerCustomerIsolation()
    {
        var customerB = Guid.NewGuid();

        var a = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        var b = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, customerB, ShopTenantId);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a!.Id, b!.Id);

        // Idempotent per customer — same initiator reuses their own thread.
        var a2 = await _messaging.EnsureConversationAsync(Tenant, RealtimeSubjectType.Shop, ShopTenantId, CustomerId, ShopTenantId);
        Assert.Equal(a.Id, a2!.Id);

        // Scoped lookup resolves each customer's own thread.
        var foundA = await _messaging.GetConversationAsync(RealtimeSubjectType.Shop, ShopTenantId, CustomerId);
        var foundB = await _messaging.GetConversationAsync(RealtimeSubjectType.Shop, ShopTenantId, customerB);
        Assert.Equal(a.Id, foundA!.Id);
        Assert.Equal(b.Id, foundB!.Id);
    }

    private static void SetProp<T>(T obj, string propName, object value)
    {
        typeof(T).GetProperty(propName)?.SetValue(obj, value);
    }
}
