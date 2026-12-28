using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;

namespace VanAn.Core.Tests.Community;

/// <summary>
/// COD risk control (G2): RemittanceSlaJob unit tests — overdue detection, FraudFlag
/// creation + CommunityRole suspension, remitted/cancelled/not-yet-due skips,
/// idempotency, runtime toggle. SQLite in-memory (kept open per test).
/// </summary>
public class RemittanceSlaJobTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly StubToggle _toggle = new(enabled: true);
    private readonly RemittanceSlaJob _job;
    private static readonly Guid ShipperId = Guid.NewGuid();
    private static readonly Guid Tenant1Id = Guid.Parse("00000000-0000-0000-0000-000000000001");

    public RemittanceSlaJobTests()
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

        // Job resolves IVanAnDbContext qua scoped DI — đăng ký singleton trỏ context test.
        var services = new ServiceCollection()
            .AddSingleton<IVanAnDbContext>(_context)
            .BuildServiceProvider();
        _job = new RemittanceSlaJob(services, NullLogger<RemittanceSlaJob>.Instance, _toggle);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private static void SetProp<T>(T obj, string propName, object value)
    {
        typeof(T).GetProperty(propName)?.SetValue(obj, value);
    }

    /// <summary>Đơn DELIVERY đã thu COD — CodCollectedAt set trực tiếp (test override timestamp).</summary>
    private static Order CreateCollectedCodOrder(Guid id, Guid tenantId, string status, DateTime codCollectedAt, decimal codAmount = 2_000_000m)
    {
        var order = new Order(new TenantId(tenantId), null, 0);
        SetProp(order, "Id", id);
        SetProp(order, "OrderId", new OrderId(id));
        SetProp(order, "OrderType", "DELIVERY");
        SetProp(order, "Status", new OrderStatusId(status));
        SetProp(order, "TotalAmount", codAmount);
        SetProp(order, "CodAmount", codAmount);
        SetProp(order, "CodCollectedAt", codCollectedAt);
        return order;
    }

    private async Task SeedOrderAsync(Order order)
    {
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();
    }

    private async Task SeedCodCollectionTxAsync(Guid orderId, Guid shipperId, decimal amount)
    {
        _context.WalletTransactions.Add(new WalletTransaction(
            new TenantId(Tenant1Id), shipperId, WalletTransactionType.CODCollection,
            amount, 0m, $"COD collection for order {orderId}", orderId));
        await _context.SaveChangesAsync();
    }

    private async Task SeedRemittanceTxAsync(Guid orderId, Guid shipperId, decimal amount)
    {
        _context.WalletTransactions.Add(new WalletTransaction(
            new TenantId(Tenant1Id), shipperId, WalletTransactionType.Remittance,
            -amount, 0m, $"COD remittance for order {orderId}", orderId));
        await _context.SaveChangesAsync();
    }

    private async Task SeedShipperRoleAsync(Guid shipperId)
    {
        _context.CommunityRoles.Add(new CommunityRole(
            new TenantId(Tenant1Id), shipperId, CommunityRoleType.Shipper, shipperId));
        await _context.SaveChangesAsync();
    }

    private async Task<List<FraudFlag>> GetFlagsAsync()
    {
        _context.ChangeTracker.Clear();
        return await _context.FraudFlags.IgnoreQueryFilters().AsNoTracking().ToListAsync();
    }

    private async Task<CommunityRole?> GetRoleAsync(Guid customerId)
    {
        _context.ChangeTracker.Clear();
        return await _context.CommunityRoles.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(r => r.CustomerId == customerId);
    }

    // === Tests ===

    [Fact(DisplayName = "SLA1: Overdue + un-remitted → FraudFlag + role deactivated")]
    public async Task OverdueUnremitted_CreatesFlag_AndSuspendsRole()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(1, result.OverdueOrders);
        Assert.Equal(1, result.FlagsCreated);
        Assert.Equal(1, result.ShippersSuspended);

        var flags = await GetFlagsAsync();
        var flag = Assert.Single(flags);
        Assert.Equal(FraudFlagType.RemittanceOverdue, flag.FlagType);
        Assert.Equal(FraudEntityType.Customer, flag.EntityType);
        Assert.Equal(ShipperId, flag.EntityId);
        Assert.Equal(ShipperId, flag.CustomerId);
        Assert.Contains(orderId.ToString(), flag.RiskFactors);

        var role = await GetRoleAsync(ShipperId);
        Assert.NotNull(role);
        Assert.False(role!.IsActive);
        Assert.NotNull(role.DeactivatedAt);
    }

    [Fact(DisplayName = "SLA2: Remitted order → skipped (no flag, role stays active)")]
    public async Task RemittedOrder_Skipped()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedRemittanceTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(0, result.OverdueOrders);
        Assert.Equal(0, result.FlagsCreated);
        Assert.Equal(0, result.ShippersSuspended);
        Assert.Empty(await GetFlagsAsync());
        Assert.True((await GetRoleAsync(ShipperId))!.IsActive);
    }

    [Fact(DisplayName = "SLA3: Not-yet-overdue (< 48h) → skipped")]
    public async Task NotYetOverdue_Skipped()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-1)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(0, result.OverdueOrders);
        Assert.Equal(0, result.FlagsCreated);
        Assert.Empty(await GetFlagsAsync());
        Assert.True((await GetRoleAsync(ShipperId))!.IsActive);
    }

    [Fact(DisplayName = "SLA4: Cancelled order → skipped")]
    public async Task CancelledOrder_Skipped()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "cancelled", DateTime.UtcNow.AddHours(-49)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(0, result.OverdueOrders);
        Assert.Equal(0, result.FlagsCreated);
        Assert.Empty(await GetFlagsAsync());
        Assert.True((await GetRoleAsync(ShipperId))!.IsActive);
    }

    [Fact(DisplayName = "SLA5: Idempotent — second run creates no duplicate flag")]
    public async Task SecondRun_NoDuplicateFlag()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var first = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);
        var second = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(1, first.FlagsCreated);
        Assert.Equal(0, second.FlagsCreated); // dedupe qua orderId trong RiskFactors
        Assert.Equal(0, second.ShippersSuspended); // role đã deactivated
        Assert.Single(await GetFlagsAsync());
    }

    [Fact(DisplayName = "SLA6: Reversed COD tx → skipped (shipper không còn giữ tiền)")]
    public async Task ReversedCodTx_Skipped()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));

        var codTx = new WalletTransaction(
            new TenantId(Tenant1Id), ShipperId, WalletTransactionType.CODCollection,
            2_000_000m, 0m, $"COD collection for order {orderId}", orderId);
        _context.WalletTransactions.Add(codTx);
        _context.WalletTransactions.Add(new WalletTransaction(
            new TenantId(Tenant1Id), ShipperId, WalletTransactionType.Reversal,
            -2_000_000m, 0m, "Reversal of wrong COD amount", orderId, codTx.Id));
        await _context.SaveChangesAsync();
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(0, result.FlagsCreated);
        Assert.Equal(0, result.ShippersSuspended);
        Assert.Empty(await GetFlagsAsync());
        Assert.True((await GetRoleAsync(ShipperId))!.IsActive);
    }

    [Fact(DisplayName = "SLA7: No CODCollection tx → fallback resolve shipper qua DeliveryTask")]
    public async Task MissingCodTx_FallsBackToDeliveryTask()
    {
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));
        // Không seed CODCollection tx — job fallback sang DeliveryTask.ShipperId
        _context.DeliveryTasks.Add(new DeliveryTask(new TenantId(Tenant1Id), orderId, ShipperId, 10.8, 106.7));
        await _context.SaveChangesAsync();
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(1, result.FlagsCreated);
        var flag = Assert.Single(await GetFlagsAsync());
        Assert.Equal(ShipperId, flag.EntityId);
    }

    [Fact(DisplayName = "SLA8: Toggle off → RunCycle no-op")]
    public async Task ToggleOff_RunCycle_NoOp()
    {
        _toggle.Enabled = false;
        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        await _job.RunCycleAsync(CancellationToken.None);

        Assert.Empty(await GetFlagsAsync());
        Assert.True((await GetRoleAsync(ShipperId))!.IsActive);
    }

    [Fact(DisplayName = "SLA9: Community_RemitSlaHours=0 → job disabled")]
    public async Task SlaSettingZero_DisablesJob()
    {
        _context.SystemSettings.Add(new SystemSetting(new TenantId(Guid.Empty), "Community_RemitSlaHours", "0"));
        await _context.SaveChangesAsync();

        var orderId = Guid.NewGuid();
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-49)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(0, result.OverdueOrders);
        Assert.Equal(0, result.FlagsCreated);
        Assert.Empty(await GetFlagsAsync());
        Assert.True((await GetRoleAsync(ShipperId))!.IsActive);
    }

    [Fact(DisplayName = "SLA10: Custom SLA hours — overdue theo setting, không phải 48h mặc định")]
    public async Task CustomSlaHours_Respected()
    {
        _context.SystemSettings.Add(new SystemSetting(new TenantId(Guid.Empty), "Community_RemitSlaHours", "24"));
        await _context.SaveChangesAsync();

        var orderId = Guid.NewGuid();
        // 30h trước — không quá 48h mặc định nhưng QUÁ 24h setting → overdue.
        await SeedOrderAsync(CreateCollectedCodOrder(orderId, Tenant1Id, "delivering", DateTime.UtcNow.AddHours(-30)));
        await SeedCodCollectionTxAsync(orderId, ShipperId, 2_000_000m);
        await SeedShipperRoleAsync(ShipperId);

        var result = await _job.ProcessOverdueRemittancesAsync(CancellationToken.None);

        Assert.Equal(1, result.OverdueOrders);
        Assert.Equal(1, result.FlagsCreated);
    }

    // ── Stub IBackgroundServiceToggleService ──
    private sealed class StubToggle : IBackgroundServiceToggleService
    {
        public bool Enabled;
        public StubToggle(bool enabled) => Enabled = enabled;
        public Task<bool> IsEnabledAsync(string serviceName, CancellationToken ct = default) => Task.FromResult(Enabled);
        public Task<IReadOnlyList<BackgroundServiceToggleDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<BackgroundServiceToggleDto>>([]);
        public Task SetEnabledAsync(string serviceName, bool enabled, Guid updatedBy, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
