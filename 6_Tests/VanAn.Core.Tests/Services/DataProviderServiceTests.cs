using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Data;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;
using CoreAccountingEntry = VanAn.Shared.Domain.AccountingEntry;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// T3-WAN: Integration tests for DataProviderService against real AccountingDbContext (SQLite).
///
/// Background: EF Core SQLite cannot translate decimal aggregates (NotSupportedException from
/// SqliteQueryableAggregateMethodTranslator — verified by probe 2026-12-02). The pre-fix
/// implementation swallowed this in catch-all handlers → GetAccountSum/GetAccountBalance/
/// GetPeriodTotal silently returned 0 on SQLite. The WAN fix must use provider-aware branching:
/// server-side SUM on PostgreSQL (production — no rows cross the WAN), client-side fallback
/// on SQLite (test-only). These tests pin correct RESULTS on SQLite so the refactor is safe.
/// </summary>
public class DataProviderServiceTests : IDisposable
{
    private readonly TestContextScope _scope;
    private readonly TenantId _tenantId = new(Guid.NewGuid());
    private readonly TenantId _otherTenantId = new(Guid.NewGuid());

    public DataProviderServiceTests()
    {
        _scope = VanAnDbContextTestFactory.Create();
    }

    public void Dispose() => _scope.Dispose();

    private DataProviderService CreateService()
    {
        AccountingEntryRepository repo = new(
            _scope.AccountingContext!,
            NullLogger<AccountingEntryRepository>.Instance);
        return new DataProviderService(
            _scope.AccountingContext!,
            repo,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<DataProviderService>.Instance);
    }

    private async Task SeedEntriesAsync()
    {
        AccountingDbContext db = _scope.AccountingContext!;
        AccountingPeriod period = AccountingPeriod.Create(2024, 1);

        // Revenue: 1000 + 2000 (retail sector) + 500 (service sector)
        db.AccountingEntries.Add(CoreAccountingEntry.CreateRevenue(
            _tenantId, period, new Money(1000m, "VND"), "rev1", industrySector: IndustrySector.Distribution));
        db.AccountingEntries.Add(CoreAccountingEntry.CreateRevenue(
            _tenantId, period, new Money(2000m, "VND"), "rev2", industrySector: IndustrySector.Distribution));
        db.AccountingEntries.Add(CoreAccountingEntry.CreateRevenue(
            _tenantId, period, new Money(500m, "VND"), "rev3-service", industrySector: IndustrySector.Service));

        // Expense: 400
        db.AccountingEntries.Add(CoreAccountingEntry.CreateExpense(
            _tenantId, period, new Money(400m, "VND"), "exp1"));

        // Other tenant noise — must be excluded
        db.AccountingEntries.Add(CoreAccountingEntry.CreateRevenue(
            _otherTenantId, period, new Money(99999m, "VND"), "other-tenant-rev"));

        // Other period noise — must be excluded
        db.AccountingEntries.Add(CoreAccountingEntry.CreateRevenue(
            _tenantId, AccountingPeriod.Create(2024, 2), new Money(88888m, "VND"), "other-period-rev"));

        await db.SaveChangesAsync();
    }

    private DataProviderContext Ctx() => DataProviderContext.Create(_tenantId, AccountingPeriod.Create(2024, 1));

    [Fact]
    public async Task GetAccountSum_Base_CreditSide_SumsRevenueOnly()
    {
        await SeedEntriesAsync();
        DataProviderService svc = CreateService();

        // Pattern "5*" → Revenue entries; side CREDIT → Revenue. Expect 1000+2000+500 = 3500.
        // RED pre-fix: server-side Sum throws on SQLite → swallowed → returns 0.
        decimal sum = svc.GetAccountSum(Ctx(), "5*", "CREDIT");

        Assert.Equal(3500m, sum);
    }

    [Fact]
    public async Task GetAccountSum_Base_DebitSide_SumsExpensesOnly()
    {
        await SeedEntriesAsync();
        DataProviderService svc = CreateService();

        decimal sum = svc.GetAccountSum(Ctx(), "6*", "DEBIT");

        Assert.Equal(400m, sum);
    }

    [Fact]
    public async Task GetAccountBalance_UnfilteredPattern_ComputesDebitMinusCredit()
    {
        await SeedEntriesAsync();
        DataProviderService svc = CreateService();

        // Pattern without '*' → no EntryType filter → all entries of the period.
        // Balance = Sum(expense ? +amount : -amount) = 400 - 3500 = -3100.
        decimal balance = svc.GetAccountBalance(Ctx(), "X");

        Assert.Equal(-3100m, balance);
    }

    [Fact]
    public async Task GetPeriodTotal_SumsAllEntriesInPeriod()
    {
        await SeedEntriesAsync();
        DataProviderService svc = CreateService();

        decimal total = svc.GetPeriodTotal(Ctx(), "X");

        Assert.Equal(3900m, total); // 3500 revenue + 400 expense
    }

    [Fact]
    public async Task GetAccountSum_Sector_FiltersByIndustrySector()
    {
        await SeedEntriesAsync();
        DataProviderService svc = CreateService();

        decimal retail = svc.GetAccountSum(Ctx(), "5*", "CREDIT", IndustrySector.Distribution);
        decimal service = svc.GetAccountSum(Ctx(), "5*", "CREDIT", IndustrySector.Service);

        Assert.Equal(3000m, retail);
        Assert.Equal(500m, service);
    }

    [Fact]
    public async Task GetPreAggregatedDataAsync_ReturnsCorrectRevenueAndExpenseTotals()
    {
        await SeedEntriesAsync();
        DataProviderService svc = CreateService();

        Dictionary<string, decimal> data = await svc.GetPreAggregatedDataAsync(Ctx());

        Assert.Equal(3500m, data["TotalRevenue_5"]);
        Assert.Equal(400m, data["TotalExpense_6"]);
    }
}
