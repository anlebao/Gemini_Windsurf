using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Journal;
using VanAn.Shared.Domain;

namespace VanAn.Integration.Tests.EdgeCell;

[Collection(EdgeCellWanDownCollection.Name)]
public sealed class OrderPostingWanDownTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("e1ce0002-0000-0000-0000-000000000002"));

    private readonly EdgeCellAccountingWanFixture _fixture;

    public OrderPostingWanDownTests(EdgeCellAccountingWanFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public async Task T2_PartitionTwoHoursThenHeal_EventuallyPostsAllEntriesWithoutPermanentFailed()
    {
        await _fixture.SetAccountingReachableAsync(true);
        await using AccountingDbContext accountingDb = _fixture.CreateAccountingDbContext(Tenant.Value);

        AccountingEntry entry = AccountingEntry.CreateRevenue(
            Tenant,
            AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            new Money(125_000m),
            "Edge-cell T2 compressed-time partition fixture",
            accountCode: "511",
            reference: $"edgecell-t2-{Guid.NewGuid():N}",
            postingPurpose: AccountingPostingPurposes.Revenue,
            sourceEventType: "ManualEntry",
            paymentMethod: "cash");

        EntryPostingStatusEntity status = new(
            entry.Id,
            Tenant.Value,
            EntryPostingStatuses.Failed,
            "simulated WAN partition before heal");

        // Current production worker caps at MaxAttempts=5. Seed exactly that terminal state,
        // then backdate it by two hours instead of sleeping for two real hours.
        for (int i = 1; i < 5; i++)
        {
            status.Update(EntryPostingStatuses.Failed, "simulated retry exhaustion", incrementAttempts: true);
        }

        accountingDb.AccountingEntries.Add(entry);
        accountingDb.EntryPostingStatuses.Add(status);
        await accountingDb.SaveChangesAsync();

        DateTime compressedPartitionTime = DateTime.SpecifyKind(
            DateTime.UtcNow.AddHours(-2),
            DateTimeKind.Unspecified);
        await accountingDb.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "EntryPostingStatuses"
            SET "UpdatedAt" = {compressedPartitionTime}
            WHERE "EntryId" = {entry.Id}
            """);

        // Compressed-time partition/heal marker. The state above represents damage done
        // during the partition; this toggling verifies the harness can cut/restore the path.
        await _fixture.SetAccountingReachableAsync(false);
        await _fixture.SetAccountingReachableAsync(true);

        await using ServiceProvider provider = BuildRetryWorkerProvider(accountingDb);
        await RunCurrentRetryBatchOnceAsync(provider);

        List<EntryPostingStatusEntity> statuses = await accountingDb.EntryPostingStatuses
            .IgnoreQueryFilters()
            .Where(s => s.EntryId == entry.Id)
            .ToListAsync();

        statuses.Should().OnlyContain(s => s.Status == EntryPostingStatuses.Posted,
            "S1/T2 requires periodic requeue after WAN heal: entries must eventually become Posted and none may remain terminally Failed after a compressed two-hour outage");
    }

    private static ServiceProvider BuildRetryWorkerProvider(IAccountingDbContext accountingDb)
    {
        ServiceCollection services = new();
        services.AddScoped<IHKDBookRepository>(_ =>
            new HKDBookRepository(accountingDb, NullLogger<HKDBookRepository>.Instance));
        services.AddScoped<IAccountingEntryRepository>(_ =>
            new AccountingEntryRepository(accountingDb, NullLogger<AccountingEntryRepository>.Instance));
        services.AddScoped<IManualEntryJournalBridge>(sp =>
            new ManualEntryJournalBridge(
                sp.GetRequiredService<IHKDBookRepository>(),
                NullLogger<ManualEntryJournalBridge>.Instance));
        return services.BuildServiceProvider();
    }

    private static async Task RunCurrentRetryBatchOnceAsync(ServiceProvider provider)
    {
        JournalPostingRetryWorker worker = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<JournalPostingRetryWorker>.Instance);

        MethodInfo processBatch = typeof(JournalPostingRetryWorker).GetMethod(
            "ProcessBatchAsync",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("JournalPostingRetryWorker.ProcessBatchAsync not found");

        object? result = processBatch.Invoke(worker, [CancellationToken.None]);
        await ((Task)result!).WaitAsync(TimeSpan.FromSeconds(10));
    }
}
