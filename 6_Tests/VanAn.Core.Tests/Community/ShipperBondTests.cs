using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;

namespace VanAn.Core.Tests.Community;

/// <summary>
/// CC-RC-3 (G3): ShipperBond unit tests — deposit earmark, forfeit→PlatformWallet,
/// idempotency, clamp-to-balance, release-via-reversal, AvailableBalance exclusion,
/// withdrawal block. SQLite in-memory (same harness as WalletServiceTests).
/// </summary>
public class ShipperBondTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly WalletService _service;
    private readonly StubTenantProvider _tenantProvider;
    private static readonly Guid TenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid ShipperId = Guid.NewGuid();
    private static readonly Guid AdminId = Guid.NewGuid();

    public ShipperBondTests()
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

        _tenantProvider = new StubTenantProvider(TenantId);
        _service = new WalletService(_context, _tenantProvider, NullLogger<WalletService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    // === B1: DepositBond — leg +BondHeld +Balance, Available KHÔNG tăng ===
    [Fact(DisplayName = "B1: DepositBond_EarmarksBalance")]
    public async Task DepositBond_EarmarksBalance()
    {
        await _service.CreateTransactionAsync(ShipperId, WalletTransactionType.Commission, 2_000_000m, "Earnings");

        var bondTx = await _service.DepositBondAsync(ShipperId, 1_000_000m, "VCB-12345", AdminId);

        Assert.Equal(WalletTransactionType.ShipperBond, bondTx.Type);
        Assert.Equal(1_000_000m, bondTx.Amount);

        var wallet = await _service.GetWalletAsync(ShipperId);
        Assert.Equal(3_000_000m, wallet.Balance);          // 2tr earnings + 1tr bond
        Assert.Equal(1_000_000m, wallet.BondHeld);
        Assert.Equal(2_000_000m, wallet.AvailableBalance); // bond không rút được
    }

    // === B2: DepositBond amount <= 0 → reject ===
    [Fact(DisplayName = "B2: DepositBond_NonPositive_Throws")]
    public async Task DepositBond_NonPositive_Throws()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.DepositBondAsync(ShipperId, 0m, null, AdminId));
    }

    // === B3: ForfeitBond — BondForfeit(-x) + Settlement(+x → PlatformWallet) ===
    [Fact(DisplayName = "B3: ForfeitBond_TwoLegs_ToPlatformWallet")]
    public async Task ForfeitBond_TwoLegs_ToPlatformWallet()
    {
        await _service.DepositBondAsync(ShipperId, 1_000_000m, null, AdminId);
        var orderId = Guid.NewGuid();

        var forfeitTx = await _service.ForfeitBondAsync(ShipperId, orderId, 600_000m);

        Assert.Equal(WalletTransactionType.BondForfeit, forfeitTx.Type);
        Assert.Equal(-600_000m, forfeitTx.Amount);
        Assert.Equal(orderId, forfeitTx.RelatedOrderId);

        // Leg Settlement vào PlatformWallet cùng transaction.
        var platformLeg = await _context.WalletTransactions
            .IgnoreQueryFilters()
            .Where(w => w.OwnerId == SystemWalletIds.PlatformWallet
                && w.Type == WalletTransactionType.Settlement
                && w.RelatedOrderId == orderId)
            .SingleAsync();
        Assert.Equal(600_000m, platformLeg.Amount);
        Assert.Equal(forfeitTx.Id, platformLeg.RelatedTransactionId);

        Assert.Equal(400_000m, await _service.GetBondBalanceAsync(ShipperId));
    }

    // === B4: ForfeitBond > bond balance → clamp về bond còn lại ===
    [Fact(DisplayName = "B4: ForfeitBond_ClampsToBondBalance")]
    public async Task ForfeitBond_ClampsToBondBalance()
    {
        await _service.DepositBondAsync(ShipperId, 500_000m, null, AdminId);

        var forfeitTx = await _service.ForfeitBondAsync(ShipperId, Guid.NewGuid(), 2_000_000m);

        Assert.Equal(-500_000m, forfeitTx.Amount); // clamp, không âm bond
        Assert.Equal(0m, await _service.GetBondBalanceAsync(ShipperId));
    }

    // === B5: ForfeitBond không có bond → throw (gọi từ job phải catch) ===
    [Fact(DisplayName = "B5: ForfeitBond_NoBond_Throws")]
    public async Task ForfeitBond_NoBond_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.ForfeitBondAsync(ShipperId, Guid.NewGuid(), 100_000m));
    }

    // === B6: ForfeitBond idempotent per (owner, orderId) ===
    [Fact(DisplayName = "B6: ForfeitBond_Duplicate_Throws")]
    public async Task ForfeitBond_Duplicate_Throws()
    {
        await _service.DepositBondAsync(ShipperId, 1_000_000m, null, AdminId);
        var orderId = Guid.NewGuid();

        await _service.ForfeitBondAsync(ShipperId, orderId, 400_000m);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.ForfeitBondAsync(ShipperId, orderId, 100_000m));

        Assert.Equal(600_000m, await _service.GetBondBalanceAsync(ShipperId));
    }

    // === B7: Release bond = reversal leg deposit → BondHeld về 0 ===
    [Fact(DisplayName = "B7: BondRelease_ViaReversal_ZeroesBondHeld")]
    public async Task BondRelease_ViaReversal_ZeroesBondHeld()
    {
        var bondTx = await _service.DepositBondAsync(ShipperId, 1_000_000m, null, AdminId);
        Assert.Equal(1_000_000m, await _service.GetBondBalanceAsync(ShipperId));

        var reversal = await _service.ReverseTransactionAsync(ShipperId, bondTx.Id);

        Assert.Equal(WalletTransactionType.Reversal, reversal.Type);
        Assert.Equal(-1_000_000m, reversal.Amount);
        Assert.Equal(0m, await _service.GetBondBalanceAsync(ShipperId));

        var wallet = await _service.GetWalletAsync(ShipperId);
        Assert.Equal(0m, wallet.Balance);
        Assert.Equal(0m, wallet.AvailableBalance);
    }

    // === B8: Bond money không rút được — withdrawal chỉ thấy phần không earmark ===
    [Fact(DisplayName = "B8: RequestWithdrawal_BondNotWithdrawable")]
    public async Task RequestWithdrawal_BondNotWithdrawable()
    {
        await _service.CreateTransactionAsync(ShipperId, WalletTransactionType.Commission, 2_000_000m, "Earnings");
        await _service.DepositBondAsync(ShipperId, 1_500_000m, null, AdminId);
        // Balance 3.5tr, bondHeld 1.5tr → available 2tr

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RequestWithdrawalAsync(ShipperId, 3_000_000m)); // > 2tr available

        var request = await _service.RequestWithdrawalAsync(ShipperId, 2_000_000m);
        Assert.Equal(VanAn.Shared.Domain.Aggregates.WalletAggregate.WithdrawalStatus.Pending, request.Status);
    }

    // === B9: GetBondBalance — owner chưa từng ký quỹ → 0 ===
    [Fact(DisplayName = "B9: GetBondBalance_Zero_ForNonBondOwner")]
    public async Task GetBondBalance_Zero_ForNonBondOwner()
    {
        await _service.CreateTransactionAsync(ShipperId, WalletTransactionType.Commission, 500_000m, "Earnings");
        Assert.Equal(0m, await _service.GetBondBalanceAsync(ShipperId));
    }

    private sealed class StubTenantProvider : ITenantProvider
    {
        public StubTenantProvider(Guid tenantId) => TenantId = tenantId;
        public Guid TenantId { get; private set; }
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }
}
