using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// PA-10 — reconcile map receipt↔voucher sau heal:
/// CellReceipt rows arrive unlinked; RelinkAsync joins them to the central
/// AccountingEntry written for the same order (Reference = "{orderId}-PMT-…"),
/// GetReportAsync reports linked/pending per cell.
/// </summary>
public class CellReceiptReconcileServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000AA");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _rootSp;
    private readonly TestTenantProvider _tenantProvider = new();

    public CellReceiptReconcileServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();

        var efServiceProvider = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        var services = new ServiceCollection();
        services.AddSingleton<ITenantProvider>(_tenantProvider);
        services.AddDbContext<VanAnDbContext>(opt =>
            opt.UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection));
        services.AddDbContext<AccountingDbContext>(opt =>
            opt.UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<VanAnDbContext>());
        services.AddScoped<IAccountingDbContext>(sp => sp.GetRequiredService<AccountingDbContext>());
        _rootSp = services.BuildServiceProvider();

        using var scope = _rootSp.CreateScope();
        scope.ServiceProvider.GetRequiredService<VanAnDbContext>().Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<AccountingDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _rootSp.Dispose();
        _connection.Dispose();
    }

    private (IVanAnDbContext vanAn, IAccountingDbContext acct) Dbs()
    {
        var scope = _rootSp.CreateScope();
        return (scope.ServiceProvider.GetRequiredService<IVanAnDbContext>(),
                scope.ServiceProvider.GetRequiredService<IAccountingDbContext>());
    }

    private CellReceiptReconcileService CreateService()
    {
        var (vanAn, acct) = Dbs();
        return new CellReceiptReconcileService(vanAn, acct, NullLogger<CellReceiptReconcileService>.Instance);
    }

    private async Task<CellReceipt> SeedReceiptAsync(IVanAnDbContext db, Guid orderId, string number = "RC-cell-a-000001")
    {
        var receipt = new CellReceipt
        {
            Id = Guid.NewGuid(), TenantId = TenantA, OrderId = orderId,
            CellCode = "cell-a", LocalReceiptNumber = number,
            IssuedAt = DateTime.UtcNow, ReceivedAt = DateTime.UtcNow
        };
        db.CellReceipts.Add(receipt);
        await db.SaveChangesAsync();
        return receipt;
    }

    private async Task<AccountingEntry> SeedEntryAsync(IAccountingDbContext acct, Guid orderId, string? voucher = null)
    {
        var entry = AccountingEntry.CreateRevenue(
            new TenantId(TenantA), new AccountingPeriod(2026, 12), new Money(100_000m),
            "Doanh thu cell", reference: $"{orderId}-PMT-{Guid.NewGuid():N}",
            voucherNumber: voucher);
        acct.AccountingEntries.Add(entry);
        await acct.SaveChangesAsync();
        return entry;
    }

    [Fact(DisplayName = "PA-10: RelinkAsync link receipt → entry theo orderId reference prefix + ghi VoucherNumber")]
    public async Task Relink_LinksReceiptToEntry()
    {
        var (vanAn, acct) = Dbs();
        _tenantProvider.SetTenant(TenantA);
        var orderId = Guid.NewGuid();
        var receipt = await SeedReceiptAsync(vanAn, orderId);
        var entry = await SeedEntryAsync(acct, orderId, voucher: "PT-2026-00009");

        var linked = await CreateService().RelinkAsync("cell-a");

        linked.Should().Be(1);
        // AsNoTracking: seed context còn track instance cũ — cần đọc fresh từ DB.
        var reloaded = await vanAn.CellReceipts.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(r => r.Id == receipt.Id);
        reloaded.AccountingEntryId.Should().Be(entry.Id);
        reloaded.VoucherNumber.Should().Be("PT-2026-00009");
        reloaded.LinkedAt.Should().NotBeNull();
    }

    [Fact(DisplayName = "PA-10: entry chưa tồn tại → receipt stays pending; relink lần sau (post-heal) sẽ bắt")]
    public async Task Relink_NoEntryYet_StaysPending()
    {
        var (vanAn, _) = Dbs();
        _tenantProvider.SetTenant(TenantA);
        var receipt = await SeedReceiptAsync(vanAn, Guid.NewGuid());

        var linked = await CreateService().RelinkAsync("cell-a");

        linked.Should().Be(0);
        var reloaded = await vanAn.CellReceipts.IgnoreQueryFilters().FirstAsync(r => r.Id == receipt.Id);
        reloaded.AccountingEntryId.Should().BeNull();
    }

    [Fact(DisplayName = "PA-10: GetReportAsync → tổng + linked + pending theo cell, chỉ cell đó")]
    public async Task Report_CountsPerCell()
    {
        var (vanAn, acct) = Dbs();
        _tenantProvider.SetTenant(TenantA);
        var linkedOrder = Guid.NewGuid();
        await SeedReceiptAsync(vanAn, linkedOrder, "RC-cell-a-000001");
        await SeedReceiptAsync(vanAn, Guid.NewGuid(), "RC-cell-a-000002");
        var other = new CellReceipt
        {
            Id = Guid.NewGuid(), TenantId = TenantA, OrderId = Guid.NewGuid(),
            CellCode = "cell-b", LocalReceiptNumber = "RC-cell-b-000001",
            IssuedAt = DateTime.UtcNow, ReceivedAt = DateTime.UtcNow
        };
        vanAn.CellReceipts.Add(other);
        await vanAn.SaveChangesAsync();
        await SeedEntryAsync(acct, linkedOrder);

        var report = await CreateService().GetReportAsync("cell-a");

        report.CellCode.Should().Be("cell-a");
        report.TotalReceipts.Should().Be(2);
        report.LinkedCount.Should().Be(0);
        report.PendingCount.Should().Be(2);

        // Sau relink → 1 linked 1 pending.
        await CreateService().RelinkAsync("cell-a");
        var report2 = await CreateService().GetReportAsync("cell-a");
        report2.LinkedCount.Should().Be(1);
        report2.PendingCount.Should().Be(1);
        report2.Rows.Should().HaveCount(2);
    }
}
