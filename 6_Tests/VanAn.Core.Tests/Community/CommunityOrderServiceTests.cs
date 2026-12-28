using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

using Microsoft.Extensions.DependencyInjection;
namespace VanAn.Core.Tests.Community;

/// <summary>
/// CC-S1-T1/T2 (Sprint 1): CommunityOrderService unit tests — Haversine, nearby orders, accept.
/// 10 test cases per detailed plan Section 3. Uses SQLite in-memory (kept open per test).
/// </summary>
public class CommunityOrderServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly CommunityOrderService _service;
    private readonly FakeWalletService _walletService = new();
    private static readonly Guid ShipperId = Guid.NewGuid();
    private static readonly Guid Tenant1Id = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Tenant2Id = Guid.Parse("00000000-0000-0000-0000-000000000002");

    public CommunityOrderServiceTests()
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
        _service = new CommunityOrderService(_context, _walletService, NullLogger<CommunityOrderService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private static Order CreateDeliveryOrder(
        Guid id, Guid tenantId, string status, decimal total = 100000,
        string? deliveryAddress = "123 Test St")
    {
        var order = new Order(new TenantId(tenantId), null, 0);
        SetProp(order, "Id", id);
        SetProp(order, "OrderId", new OrderId(id));
        SetProp(order, "OrderType", "DELIVERY");
        SetProp(order, "Status", new OrderStatusId(status));
        SetProp(order, "TotalAmount", total);
        SetProp(order, "DeliveryAddress", deliveryAddress);
        return order;
    }

    private static Order CreateDineInOrder(Guid id, Guid tenantId, string status)
    {
        var order = new Order(new TenantId(tenantId), null, 0);
        SetProp(order, "Id", id);
        SetProp(order, "OrderId", new OrderId(id));
        SetProp(order, "OrderType", "DINEIN");
        SetProp(order, "Status", new OrderStatusId(status));
        SetProp(order, "TotalAmount", 50000m);
        return order;
    }

    private static void SetProp<T>(T obj, string propName, object value)
    {
        typeof(T).GetProperty(propName)?.SetValue(obj, value);
    }

    private async Task SeedTenantAsync(Guid id, string name, double lat, double lng)
    {
        var tenant = Tenant.CreateCompany(new TenantId(id), name,
            TenantSettings.Empty().WithCoordinates(lat, lng));
        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();
    }

    private async Task SeedOrderAsync(Order order)
    {
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();
    }

    private async Task SeedDeliveryTaskAsync(DeliveryTask task)
    {
        _context.DeliveryTasks.Add(task);
        await _context.SaveChangesAsync();
    }

    private async Task SeedSystemSettingAsync(string key, string value)
    {
        _context.SystemSettings.Add(new SystemSetting(new TenantId(Guid.Empty), key, value));
        await _context.SaveChangesAsync();
    }

    // === Haversine tests ===

    [Fact(DisplayName = "T1: Haversine_SamePoint_ReturnsZero")]
    public async Task Haversine_SamePoint_ReturnsZero()
    {
        var lat = 10.8;
        var lng = 106.7;
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));

        var result = await _service.GetNearbyOrdersAsync(lat, lng, 100, ShipperId);

        Assert.Single(result);
        Assert.Equal(0, result[0].DistanceKm);
    }

    [Fact(DisplayName = "T2: Haversine_KnownDistance_ReturnsCorrect (HCM→HN ~1080km)")]
    public async Task Haversine_KnownDistance_ReturnsCorrect()
    {
        // HCM: 10.7769, 106.7009 — HN: 21.0285, 105.8542 → ~1080km
        var hcmLat = 10.7769;
        var hcmLng = 106.7009;
        var hnLat = 21.0285;
        var hnLng = 105.8542;

        await SeedTenantAsync(Tenant1Id, "HN Shop", hnLat, hnLng);
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready"));

        var result = await _service.GetNearbyOrdersAsync(hcmLat, hcmLng, 2000, ShipperId);

        Assert.Single(result);
        // Allow tolerance — Haversine HCM→HN is ~1080km
        Assert.InRange(result[0].DistanceKm, 1000, 1200);
    }

    // === GetNearbyOrders filter tests ===

    [Fact(DisplayName = "T3: GetNearbyOrders_FiltersByRadius")]
    public async Task GetNearbyOrders_FiltersByRadius()
    {
        var shipperLat = 10.8;
        var shipperLng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Near Shop", 10.801, 106.701);
        await SeedTenantAsync(Tenant2Id, "Far Shop", 11.0, 107.0);
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready"));
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant2Id, "ready"));

        var result = await _service.GetNearbyOrdersAsync(shipperLat, shipperLng, 5, ShipperId);

        Assert.Single(result);
        Assert.Equal("Near Shop", result[0].ShopName);
    }

    [Fact(DisplayName = "T4: GetNearbyOrders_OnlyDeliveryType")]
    public async Task GetNearbyOrders_OnlyDeliveryType()
    {
        var lat = 10.8;
        var lng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready"));
        await SeedOrderAsync(CreateDineInOrder(Guid.NewGuid(), Tenant1Id, "ready")); // excluded

        var result = await _service.GetNearbyOrdersAsync(lat, lng, 100, ShipperId);

        Assert.Single(result);
    }

    [Fact(DisplayName = "T5: GetNearbyOrders_OnlyConfirmedOrReady")]
    public async Task GetNearbyOrders_OnlyConfirmedOrReady()
    {
        var lat = 10.8;
        var lng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "confirmed"));
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready"));
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "preparing")); // excluded
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "completed"));  // excluded

        var result = await _service.GetNearbyOrdersAsync(lat, lng, 100, ShipperId);

        Assert.Equal(2, result.Count);
        Assert.All(result, r => Assert.Contains(r.Status, new[] { "confirmed", "ready" }));
    }

    [Fact(DisplayName = "T6: GetNearbyOrders_ExcludesAssigned")]
    public async Task GetNearbyOrders_ExcludesAssigned()
    {
        var lat = 10.8;
        var lng = 106.7;
        var assignedOrderId = Guid.NewGuid();
        var freeOrderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(assignedOrderId, Tenant1Id, "ready"));
        await SeedOrderAsync(CreateDeliveryOrder(freeOrderId, Tenant1Id, "ready"));
        await SeedDeliveryTaskAsync(new DeliveryTask(new TenantId(Tenant1Id), assignedOrderId, Guid.NewGuid(), lat, lng));

        var result = await _service.GetNearbyOrdersAsync(lat, lng, 100, ShipperId);

        Assert.Single(result);
        Assert.Equal(freeOrderId, result[0].OrderId);
    }

    [Fact(DisplayName = "T7: GetNearbyOrders_SortsByDistance")]
    public async Task GetNearbyOrders_SortsByDistance()
    {
        var shipperLat = 10.8;
        var shipperLng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Near Shop", 10.81, 106.71);
        await SeedTenantAsync(Tenant2Id, "Far Shop", 10.85, 106.75);
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready"));
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant2Id, "ready"));

        var result = await _service.GetNearbyOrdersAsync(shipperLat, shipperLng, 100, ShipperId);

        Assert.Equal(2, result.Count);
        Assert.True(result[0].DistanceKm <= result[1].DistanceKm);
        Assert.Equal("Near Shop", result[0].ShopName);
    }

    // === 2026-09-20: distance to DELIVERY POINT (fallback shop) + unlimited radius ===

    [Fact(DisplayName = "T11: GetNearbyOrders_DistanceToDeliveryPoint_NotShop")]
    public async Task GetNearbyOrders_DistanceToDeliveryPoint_NotShop()
    {
        // Shop ở Q1 (10.7526, 106.7396) — điểm giao ở Q11 (10.966, 106.594), cách shop ~28km.
        // Shipper đứng NGAY điểm giao → đơn PHẢI hiện dù cách shop 28km > radius 5.
        var shipperLat = 10.966007;
        var shipperLng = 106.5945591;
        await SeedTenantAsync(Tenant1Id, "Shop Q1", 10.7526, 106.7396);

        var orderId = Guid.NewGuid();
        var order = CreateDeliveryOrder(orderId, Tenant1Id, "confirmed");
        SetProp(order, "DeliveryLat", 10.966007);
        SetProp(order, "DeliveryLng", 106.5945591);
        await SeedOrderAsync(order);

        var result = await _service.GetNearbyOrdersAsync(shipperLat, shipperLng, 5, ShipperId);

        Assert.Single(result);
        Assert.Equal(orderId, result[0].OrderId);
        Assert.InRange(result[0].DistanceKm, 0, 1); // shipper đứng tại điểm giao
    }

    [Fact(DisplayName = "T12: GetNearbyOrders_DeliveryPointFar_Excluded (kể cả shop gần)")]
    public async Task GetNearbyOrders_DeliveryPointFar_Excluded()
    {
        // Shop ngay cạnh shipper, nhưng điểm giao cách 100km → đơn KHÔNG hiện (khoảng cách theo điểm giao).
        var shipperLat = 10.8;
        var shipperLng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Near Shop", 10.801, 106.701);

        var order = CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready");
        SetProp(order, "DeliveryLat", 21.0285); // Hà Nội
        SetProp(order, "DeliveryLng", 105.8542);
        await SeedOrderAsync(order);

        var result = await _service.GetNearbyOrdersAsync(shipperLat, shipperLng, 5, ShipperId);

        Assert.Empty(result);
    }

    [Fact(DisplayName = "T13: GetNearbyOrders_RadiusZero_Unlimited")]
    public async Task GetNearbyOrders_RadiusZero_Unlimited()
    {
        // radiusKm = 0 ("Không giới hạn") → đơn cách 2000km vẫn hiện.
        var shipperLat = 10.7769;
        var shipperLng = 106.7009;
        await SeedTenantAsync(Tenant1Id, "HN Shop", 21.0285, 105.8542);
        await SeedOrderAsync(CreateDeliveryOrder(Guid.NewGuid(), Tenant1Id, "ready"));

        var result = await _service.GetNearbyOrdersAsync(shipperLat, shipperLng, 0, ShipperId);

        Assert.Single(result);
    }

    // === AcceptOrder tests ===

    [Fact(DisplayName = "T8: AcceptOrder_CreatesDeliveryTask")]
    public async Task AcceptOrder_CreatesDeliveryTask()
    {
        var orderId = Guid.NewGuid();
        var lat = 10.8;
        var lng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
        Assert.Equal(orderId, result!.OrderId);
        Assert.Equal(ShipperId, result.ShipperId);
        Assert.Equal(DeliveryTaskStatus.Assigned, result.Status);

        // Verify order updated in DB
        var updatedOrder = await _context.Orders.IgnoreQueryFilters().FirstAsync(o => o.Id == orderId);
        Assert.Equal(ShipperId, updatedOrder.ShipperId);
        Assert.Equal("delivering", updatedOrder.Status.Value);
    }

    [Fact(DisplayName = "T9: AcceptOrder_AlreadyAssigned_ReturnsNull")]
    public async Task AcceptOrder_AlreadyAssigned_ReturnsNull()
    {
        var orderId = Guid.NewGuid();
        var lat = 10.8;
        var lng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedDeliveryTaskAsync(new DeliveryTask(new TenantId(Tenant1Id), orderId, Guid.NewGuid(), lat, lng));

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.Null(result); // 409 Conflict
    }

    [Fact(DisplayName = "T10: AcceptOrder_InvalidStatus_ReturnsNull")]
    public async Task AcceptOrder_InvalidStatus_ReturnsNull()
    {
        var orderId = Guid.NewGuid();
        var lat = 10.8;
        var lng = 106.7;
        await SeedTenantAsync(Tenant1Id, "Shop A", lat, lng);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "completed")); // not accept-able

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.Null(result);
    }

    // === CC-RC-1 (G1): COD outstanding cap tests ===

    private void SetPendingRemittances(params decimal[] amounts)
    {
        _walletService.Pending = amounts
            .Select(a => new PendingRemittanceDto { OrderId = Guid.NewGuid(), Amount = a, CollectedAt = DateTime.UtcNow })
            .ToList();
    }

    [Fact(DisplayName = "RC1: AcceptOrder_CodOrder_OutstandingOverCap_Throws")]
    public async Task AcceptOrder_CodOrder_OutstandingOverCap_Throws()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        // PaymentStatus mặc định "Pending" = đơn COD (shipper sẽ thu hộ tại cửa)
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedSystemSettingAsync("Community_MaxCodOutstanding", "100000");
        SetPendingRemittances(150_000m); // outstanding 150k >= cap 100k

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.AcceptOrderAsync(orderId, ShipperId));

        Assert.Contains("COD chưa nộp", ex.Message);
        Assert.Contains("150,000", ex.Message);
        // Không tạo DeliveryTask
        Assert.Empty(await _context.DeliveryTasks.IgnoreQueryFilters().Where(t => t.OrderId == orderId).ToListAsync());
    }

    [Fact(DisplayName = "RC2: AcceptOrder_CodOrder_UnderCap_Succeeds")]
    public async Task AcceptOrder_CodOrder_UnderCap_Succeeds()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedSystemSettingAsync("Community_MaxCodOutstanding", "100000");
        SetPendingRemittances(50_000m); // outstanding 50k < cap 100k

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
        Assert.Equal(orderId, result!.OrderId);
    }

    [Fact(DisplayName = "RC3: AcceptOrder_PrepaidOrder_NotBlocked_EvenWhenOverCap")]
    public async Task AcceptOrder_PrepaidOrder_NotBlocked_EvenWhenOverCap()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        var order = CreateDeliveryOrder(orderId, Tenant1Id, "ready");
        SetProp(order, "PaymentStatus", "Paid"); // prepaid (VIETQR/EXTERNAL) — shipper không ôm tiền
        SetProp(order, "PaymentMethod", "VIETQR");
        await SeedOrderAsync(order);
        await SeedSystemSettingAsync("Community_MaxCodOutstanding", "1");
        SetPendingRemittances(9_999_999m); // outstanding cực lớn — vẫn phải pass

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
    }

    [Fact(DisplayName = "RC4: AcceptOrder_CapDisabled_WhenSettingZero")]
    public async Task AcceptOrder_CapDisabled_WhenSettingZero()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedSystemSettingAsync("Community_MaxCodOutstanding", "0"); // 0 = gate tắt
        SetPendingRemittances(9_999_999m);

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
    }

    [Fact(DisplayName = "RC5: AcceptOrder_DefaultCap3Tr_WhenSettingMissing")]
    public async Task AcceptOrder_DefaultCap3Tr_WhenSettingMissing()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        // Không seed setting → default 3_000_000
        SetPendingRemittances(3_500_000m); // outstanding 3.5tr >= default cap

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.AcceptOrderAsync(orderId, ShipperId));

        Assert.Contains("COD chưa nộp", ex.Message);
    }

    // === CC-RC-3 (G3): shipper bond gate tests ===

    [Fact(DisplayName = "RC6: AcceptOrder_RequireBond_NoBond_Throws")]
    public async Task AcceptOrder_RequireBond_NoBond_Throws()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedSystemSettingAsync("Community_RequireShipperBond", "true");
        _walletService.BondBalance = 0m; // chưa ký quỹ

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.AcceptOrderAsync(orderId, ShipperId));

        Assert.Contains("ký quỹ COD", ex.Message);
        Assert.Empty(await _context.DeliveryTasks.IgnoreQueryFilters().Where(t => t.OrderId == orderId).ToListAsync());
    }

    [Fact(DisplayName = "RC7: AcceptOrder_RequireBond_InsufficientBond_Throws")]
    public async Task AcceptOrder_RequireBond_InsufficientBond_Throws()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedSystemSettingAsync("Community_RequireShipperBond", "true");
        await SeedSystemSettingAsync("Community_ShipperBondAmount", "2000000");
        _walletService.BondBalance = 500_000m; // < 2tr required

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.AcceptOrderAsync(orderId, ShipperId));

        Assert.Contains("ký quỹ COD", ex.Message);
    }

    [Fact(DisplayName = "RC8: AcceptOrder_RequireBond_SufficientBond_Succeeds")]
    public async Task AcceptOrder_RequireBond_SufficientBond_Succeeds()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        await SeedSystemSettingAsync("Community_RequireShipperBond", "true");
        _walletService.BondBalance = 1_000_000m; // >= default 1tr

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
    }

    [Fact(DisplayName = "RC9: AcceptOrder_BondOff_NoBond_Succeeds")]
    public async Task AcceptOrder_BondOff_NoBond_Succeeds()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        await SeedOrderAsync(CreateDeliveryOrder(orderId, Tenant1Id, "ready"));
        // Không seed RequireShipperBond → default OFF (rollout-safe)
        _walletService.BondBalance = 0m;

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
    }

    [Fact(DisplayName = "RC10: AcceptOrder_PrepaidOrder_BondGateSkipped")]
    public async Task AcceptOrder_PrepaidOrder_BondGateSkipped()
    {
        var orderId = Guid.NewGuid();
        await SeedTenantAsync(Tenant1Id, "Shop A", 10.8, 106.7);
        var order = CreateDeliveryOrder(orderId, Tenant1Id, "ready");
        SetProp(order, "PaymentStatus", "Paid"); // prepaid — shipper không ôm tiền → không cần bond
        await SeedOrderAsync(order);
        await SeedSystemSettingAsync("Community_RequireShipperBond", "true");
        _walletService.BondBalance = 0m;

        var result = await _service.AcceptOrderAsync(orderId, ShipperId);

        Assert.NotNull(result);
    }

    // ── Fake IWalletService — chỉ GetPendingRemittancesAsync hoạt động ──
    private sealed class FakeWalletService : IWalletService
    {
        public List<PendingRemittanceDto> Pending { get; set; } = new();
        public Task<List<PendingRemittanceDto>> GetPendingRemittancesAsync(Guid shipperId) => Task.FromResult(Pending);

        // CC-RC (G3): bond gate — settable balance cho test RequireShipperBond.
        public decimal BondBalance { get; set; }
        public Task<decimal> GetBondBalanceAsync(Guid ownerId) => Task.FromResult(BondBalance);
        public Task<WalletTransaction> DepositBondAsync(Guid ownerId, decimal amount, string? reference, Guid adminId) => throw new NotImplementedException();
        public Task<WalletTransaction> ForfeitBondAsync(Guid ownerId, Guid orderId, decimal amount) => throw new NotImplementedException();

        public Task<WalletTransaction> CreateTransactionAsync(Guid ownerId, WalletTransactionType type, decimal amount, string description,
            Guid? relatedOrderId = null, Guid? relatedTransactionId = null, TenantId? tenantIdOverride = null) => throw new NotImplementedException();
        public Task<decimal> GetBalanceAsync(Guid ownerId) => throw new NotImplementedException();
        public Task<WalletSummaryDto> GetWalletAsync(Guid ownerId) => throw new NotImplementedException();
        public Task<WalletTransaction> ConfirmCodAsync(Guid shipperId, Guid orderId, decimal amount) => throw new NotImplementedException();
        public Task<WalletTransaction> ConfirmAdvanceAsync(Guid shipperId, Guid orderId, decimal amount) => throw new NotImplementedException();
        public Task<WalletTransaction> ConfirmAdvanceReceivedAsync(Guid shopOwnerId, Guid advanceTransactionId) => throw new NotImplementedException();
        public Task<List<PendingAdvanceDto>> GetPendingAdvancesAsync(Guid shopOwnerId) => throw new NotImplementedException();
        public Task<WalletTransaction> ReverseTransactionAsync(Guid ownerId, Guid originalTransactionId) => throw new NotImplementedException();
        public Task<WalletTransaction> ConfirmExternalPaymentAsync(Guid orderId, decimal amount, string paymentRef) => throw new NotImplementedException();
        public Task<WalletTransaction> SpendCommunityFundAsync(decimal amount, string reason, Guid approvedBy) => throw new NotImplementedException();
        public Task<WalletTransaction> RemitCodAsync(Guid shipperId, Guid orderId) => throw new NotImplementedException();
        public Task<VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalRequest> RequestWithdrawalAsync(Guid ownerId, decimal amount) => throw new NotImplementedException();
        public Task<List<WithdrawalRequestDto>> GetWithdrawalsAsync(Guid ownerId) => throw new NotImplementedException();
        public Task CancelWithdrawalAsync(Guid ownerId, Guid requestId) => throw new NotImplementedException();
        public Task<WithdrawalRequestListResult> GetWithdrawalRequestsAsync(VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalStatus? status, int page, int pageSize) => throw new NotImplementedException();
        public Task ApproveWithdrawalAsync(Guid requestId, Guid adminId) => throw new NotImplementedException();
        public Task RejectWithdrawalAsync(Guid requestId, Guid adminId, string reason) => throw new NotImplementedException();
        public Task<VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalRequest> MarkWithdrawalPaidAsync(Guid requestId, Guid adminId, string bankReference) => throw new NotImplementedException();
    }
}
