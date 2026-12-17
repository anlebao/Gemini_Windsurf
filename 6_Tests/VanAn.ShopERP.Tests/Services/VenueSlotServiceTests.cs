using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// VS2 (venue-slots) — VenueSlotService trên SQLite THẬT (precedent ComboServiceTests):
/// - T1: Code required/normalize/unique-per-tenant; IsDeleted cho phép reuse
/// - T2: Tier/SortOrder persist; Deactivate → ẩn picker nhưng board vẫn theo dõi đơn mở
/// - T3: GetStatusBoardAsync derive Trống/Đang dùng/Chưa TT/tổng/elapsed từ Orders
/// - T4: SlotCode không match registry → nhóm "Chưa gán slot" — không drop
/// - T5: tenant isolation — slot/đơn tenant A không lộ sang tenant B
/// </summary>
public class VenueSlotServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly TestTenantProvider _tenant;
    private readonly List<OutboxEvent> _outboxEvents = new();

    public VenueSlotServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        _tenant = new TestTenantProvider();
        var outboxMock = new Mock<IOutboxRepository>();
        outboxMock.Setup(x => x.EnqueueAsync(It.IsAny<OutboxEvent>(), It.IsAny<CancellationToken>()))
            .Callback<OutboxEvent, CancellationToken>((e, _) => _outboxEvents.Add(e))
            .Returns(Task.CompletedTask);
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(_tenant);
        services.AddSingleton(outboxMock.Object);
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVenueSlotService, VenueSlotService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose() { _sp.Dispose(); _connection.Dispose(); }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid Current = TenantA;
        public Guid TenantId => Current;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) => Current = tenantId;
    }

    private IVenueSlotService NewService(out ShopERPDbContext db)
    {
        var scope = _sp.CreateScope();
        db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return scope.ServiceProvider.GetRequiredService<IVenueSlotService>();
    }

    private async Task<Order> SeedOrderAsync(ShopERPDbContext db, Guid tenantGuid,
        string? slotCode, string status = "pending", bool paid = false, decimal amount = 0m)
    {
        var tenantId = new TenantId(tenantGuid);
        var order = Order.Create(Guid.NewGuid(), tenantId, Guid.NewGuid(), []);
        if (amount > 0)
        {
            order.Items.Add(OrderItem.Create(Guid.NewGuid(), tenantId, order.Id,
                Guid.NewGuid(), quantity: 1, unitPrice: amount, productName: "Test món", vatRate: 0m));
            order.CalculateTotals();
        }
        order.SetSlotCode(slotCode);
        order.UpdateOrderStatus(new OrderStatusId(status));
        if (paid) order.ConfirmPayment("TEST-TX", "CASH");
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    // ---------- T1: create + normalize + unique ----------

    [Fact]
    public async Task Create_NormalizesCode_AndDefaults()
    {
        var svc = NewService(out _);
        var slot = await svc.CreateAsync("  b1 ", "Bàn cửa sổ", VenueSlotTier.VIP, 2);

        Assert.Equal("B1", slot.Code);
        Assert.Equal("Bàn cửa sổ", slot.Label);
        Assert.Equal(VenueSlotTier.VIP, slot.Tier);
        Assert.Equal(2, slot.SortOrder);
        Assert.True(slot.IsActive);
        Assert.Equal(slot.VenueSlotId.Value, slot.Id); // Single-Identity
    }

    [Fact]
    public async Task Create_RejectsEmptyAndOverlongCode()
    {
        var svc = NewService(out _);
        await Assert.ThrowsAsync<ArgumentException>(() => svc.CreateAsync("   "));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.CreateAsync(new string('X', 17)));
    }

    [Fact]
    public async Task Create_DuplicateCodeSameTenant_Throws()
    {
        var svc = NewService(out _);
        await svc.CreateAsync("B1");
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateAsync("b1")); // case-insensitive
    }

    [Fact]
    public async Task Create_SameCodeOtherTenant_Allowed()
    {
        var svc = NewService(out _);
        await svc.CreateAsync("B1");
        _tenant.SetTenant(TenantB);
        var slot = await svc.CreateAsync("B1");
        Assert.Equal("B1", slot.Code);
    }

    // ---------- T2: update / deactivate ----------

    [Fact]
    public async Task Update_PersistsLabelTierSortOrder()
    {
        var svc = NewService(out _);
        var slot = await svc.CreateAsync("P1");
        await svc.UpdateAsync(slot.Id, "Phòng lớn", VenueSlotTier.VIP, 5);

        var reloaded = await svc.GetAsync(slot.Id);
        Assert.Equal("Phòng lớn", reloaded!.Label);
        Assert.Equal(VenueSlotTier.VIP, reloaded.Tier);
        Assert.Equal(5, reloaded.SortOrder);
    }

    [Fact]
    public async Task Deactivate_HidesFromPicker_ButBoardStillTracksOpenOrders()
    {
        var svc = NewService(out var db);
        var slot = await svc.CreateAsync("B1");
        await SeedOrderAsync(db, TenantA, "B1");
        await svc.SetActiveAsync(slot.Id, false);

        Assert.DoesNotContain((await svc.ListAsync()).Select(s => s.Code), c => c == "B1");
        Assert.Contains((await svc.ListAsync(includeInactive: true)).Select(s => s.Code), c => c == "B1");

        // Slot inactive → không nằm trong Slots board (picker semantics),
        // đơn mở của nó rơi vào nhóm "Chưa gán" — không bị mất khỏi board.
        var board = await svc.GetStatusBoardAsync();
        Assert.DoesNotContain(board.Slots.Select(s => s.Slot.Code), c => c == "B1");
        var unassigned = Assert.Single(board.Unassigned);
        Assert.Equal("B1", unassigned.SlotCode);
        Assert.Equal(1, unassigned.OpenOrderCount);
    }

    // ---------- T3: board derivation ----------

    [Fact]
    public async Task Board_EmptySlot_IsFree()
    {
        var svc = NewService(out _);
        await svc.CreateAsync("B1");
        var board = await svc.GetStatusBoardAsync();

        var dto = Assert.Single(board.Slots);
        Assert.False(dto.IsOccupied);
        Assert.Equal(0, dto.OpenOrderCount);
        Assert.False(dto.HasUnpaidOrder);
    }

    [Fact]
    public async Task Board_OpenUnpaidOrder_OccupiedAndUnpaid()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        var order = await SeedOrderAsync(db, TenantA, "B1", paid: false, amount: 50_000m);
        await SeedOrderAsync(db, TenantA, "B1", paid: true, amount: 30_000m); // đơn thứ 2 đã TT

        var board = await svc.GetStatusBoardAsync();
        var dto = Assert.Single(board.Slots);
        Assert.True(dto.IsOccupied);
        Assert.True(dto.HasUnpaidOrder);
        Assert.Equal(2, dto.OpenOrderCount);
        Assert.Equal(80_000m, dto.OpenOrderTotal);
        Assert.Equal(order.CreatedAt, dto.OldestOpenOrderAt);
    }

    [Fact]
    public async Task Board_AllPaid_OccupiedButNotUnpaid()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await SeedOrderAsync(db, TenantA, "B1", paid: true);

        var dto = Assert.Single((await svc.GetStatusBoardAsync()).Slots);
        Assert.True(dto.IsOccupied);
        Assert.False(dto.HasUnpaidOrder);
    }

    [Fact]
    public async Task Board_CompletedOrCancelledOrder_SlotFree()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await SeedOrderAsync(db, TenantA, "B1", status: "completed");
        await SeedOrderAsync(db, TenantA, "B1", status: "cancelled");

        var dto = Assert.Single((await svc.GetStatusBoardAsync()).Slots);
        Assert.False(dto.IsOccupied);
    }

    // ---------- T4: unassigned group ----------

    [Fact]
    public async Task Board_UnregisteredSlotCode_GoesToUnassigned()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await SeedOrderAsync(db, TenantA, "B1");       // registered
        await SeedOrderAsync(db, TenantA, "ZZ9");      // free-text, chưa đăng ký
        await SeedOrderAsync(db, TenantA, null);       // không slot → ignore

        var board = await svc.GetStatusBoardAsync();
        var unassigned = Assert.Single(board.Unassigned);
        Assert.Equal("ZZ9", unassigned.SlotCode);
        Assert.True(unassigned.HasUnpaidOrder);
    }

    // ---------- T5: tenant isolation ----------

    [Fact]
    public async Task TenantIsolation_SlotsAndOrders()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await SeedOrderAsync(db, TenantA, "B1");

        _tenant.SetTenant(TenantB);
        Assert.Empty(await svc.ListAsync());
        var boardB = await svc.GetStatusBoardAsync();
        Assert.Empty(boardB.Slots);
        Assert.Empty(boardB.Unassigned); // đơn tenant A không lộ sang B
    }

    // ---------- label map ----------

    [Fact]
    public async Task LabelMap_ReturnsLabelOrCodeFallback()
    {
        var svc = NewService(out _);
        await svc.CreateAsync("B1", "Bàn sân thượng");
        await svc.CreateAsync("B2"); // không label → fallback code

        var map = await svc.GetLabelMapAsync();
        Assert.Equal("Bàn sân thượng", map["B1"]);
        Assert.Equal("B2", map["B2"]);
    }

    // ---------- VS3: đổi bàn ----------

    [Fact]
    public async Task MoveOrder_OpenOrder_MovesSlot_AndEnqueuesOutbox()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await svc.CreateAsync("B3");
        var order = await SeedOrderAsync(db, TenantA, "B1");

        await svc.MoveOrderAsync(order.Id, " b3 ");

        db.ChangeTracker.Clear();
        var reloaded = await db.Orders.AsNoTracking().FirstAsync(o => o.Id == order.Id);
        Assert.Equal("B3", reloaded.SlotCode);

        var ev = Assert.Single(_outboxEvents);
        using var doc = JsonDocument.Parse(ev.EventData);
        Assert.Equal(order.Id, doc.RootElement.GetProperty("orderId").GetGuid());
        Assert.Equal("B3", doc.RootElement.GetProperty("slotCode").GetString());
        Assert.Equal("B1", doc.RootElement.GetProperty("fromSlotCode").GetString());

        // Board derive: B1 trống, B3 đang dùng
        var board = await svc.GetStatusBoardAsync();
        Assert.False(board.Slots.First(s => s.Slot.Code == "B1").IsOccupied);
        Assert.True(board.Slots.First(s => s.Slot.Code == "B3").IsOccupied);
    }

    [Fact]
    public async Task MoveOrder_CompletedOrder_Rejected()
    {
        var svc = NewService(out var db);
        var order = await SeedOrderAsync(db, TenantA, "B1", status: "completed");
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.MoveOrderAsync(order.Id, "B3"));
    }

    [Fact]
    public async Task MoveOrder_OtherTenantOrder_NotFound()
    {
        var svc = NewService(out var db);
        var order = await SeedOrderAsync(db, TenantB, "B1");
        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.MoveOrderAsync(order.Id, "B3"));
    }

    [Fact]
    public async Task MoveSlotOrders_BulkMove_OnlyOpenOrders()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await svc.CreateAsync("B3");
        await SeedOrderAsync(db, TenantA, "B1");
        await SeedOrderAsync(db, TenantA, "B1");
        var completed = await SeedOrderAsync(db, TenantA, "B1", status: "completed");

        var moved = await svc.MoveSlotOrdersAsync("B1", "B3");

        Assert.Equal(2, moved);
        Assert.Equal(2, _outboxEvents.Count); // 1 event per order
        db.ChangeTracker.Clear();
        var completedReloaded = await db.Orders.AsNoTracking().FirstAsync(o => o.Id == completed.Id);
        Assert.Equal("B1", completedReloaded.SlotCode); // đơn đã đóng giữ lịch sử
    }

    [Fact]
    public async Task MoveSlotOrders_UnregisteredTarget_Allowed_LandsInUnassigned()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await SeedOrderAsync(db, TenantA, "B1");

        var moved = await svc.MoveSlotOrdersAsync("B1", "ZZ9"); // code chưa đăng ký — free-form D1

        Assert.Equal(1, moved);
        var board = await svc.GetStatusBoardAsync();
        Assert.False(board.Slots.First(s => s.Slot.Code == "B1").IsOccupied);
        Assert.Equal("ZZ9", Assert.Single(board.Unassigned).SlotCode);
    }

    [Fact]
    public async Task MoveSlotOrders_NoTarget_Throws()
    {
        var svc = NewService(out _);
        await Assert.ThrowsAsync<ArgumentException>(() => svc.MoveSlotOrdersAsync("B1", "  "));
    }

    // ---------- VS4: auto-seed + pending-only ----------

    [Fact]
    public async Task Seed_CreatesNormalAndVip_WithCodesAndTiers()
    {
        var svc = NewService(out _);
        var created = await svc.SeedSlotsAsync(3, 2);

        Assert.Equal(5, created);
        var slots = await svc.ListAsync();
        Assert.Equal(new[] { "B1", "B2", "B3", "V1", "V2" }, slots.Select(s => s.Code));
        Assert.All(slots.Where(s => s.Code.StartsWith('V')), s => Assert.Equal(VenueSlotTier.VIP, s.Tier));
        Assert.All(slots.Where(s => s.Code.StartsWith('B')), s => Assert.Equal(VenueSlotTier.Normal, s.Tier));
        // VIP sort sau block thường
        Assert.True(slots.First(s => s.Code == "V1").SortOrder > slots.First(s => s.Code == "B3").SortOrder);
    }

    [Fact]
    public async Task Seed_SkipsExistingCodes_FillsOnlyMissing()
    {
        var svc = NewService(out _);
        await svc.CreateAsync("B1", "Đã có sẵn");
        await svc.CreateAsync("B3");
        await svc.SetActiveAsync((await svc.ListAsync()).First(s => s.Code == "B3").Id, false);

        var created = await svc.SeedSlotsAsync(4, 0);

        Assert.Equal(2, created); // chỉ B2 + B4 — B1/B3 (kể cả inactive) giữ nguyên
        var slots = await svc.ListAsync(includeInactive: true);
        Assert.Equal("Đã có sẵn", slots.First(s => s.Code == "B1").Label);
        Assert.False(slots.First(s => s.Code == "B3").IsActive);
        Assert.Equal(4, slots.Count(s => s.Code.StartsWith('B')));
    }

    [Fact]
    public async Task Seed_TenantIsolation()
    {
        var svc = NewService(out _);
        await svc.SeedSlotsAsync(2, 0);
        _tenant.SetTenant(TenantB);
        var created = await svc.SeedSlotsAsync(2, 0);

        Assert.Equal(2, created); // tenant B có B1/B2 riêng
        Assert.Equal(2, (await svc.ListAsync()).Count);
    }

    [Fact]
    public async Task Board_OnlyPendingOrders_MarkedReserved()
    {
        var svc = NewService(out var db);
        await svc.CreateAsync("B1");
        await svc.CreateAsync("B2");
        await SeedOrderAsync(db, TenantA, "B1", status: "pending");
        await SeedOrderAsync(db, TenantA, "B2", status: "confirmed");

        var board = await svc.GetStatusBoardAsync();
        Assert.True(board.Slots.First(s => s.Slot.Code == "B1").HasOnlyPendingOrders);
        Assert.False(board.Slots.First(s => s.Slot.Code == "B2").HasOnlyPendingOrders);
    }
}
