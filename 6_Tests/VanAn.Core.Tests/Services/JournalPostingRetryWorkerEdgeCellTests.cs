using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Journal;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// Edge-Cell S1/T2 + D-5 deterministic coverage (compressed-time, no Docker):
/// periodic requeue must heal transiently-failed entries after WAN recovery, while
/// entries reaching the poison ceiling (20 attempts) stay terminally Failed with
/// exactly one structured poison alert — never premature, never repeated.
/// </summary>
public class JournalPostingRetryWorkerEdgeCellTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("d3700010-0000-0000-0000-000000000010"));

    [Fact]
    public async Task CompressedTime_FailedEntryBelowCap_HealsToPosted()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        AccountingEntry entry = await SeedRevenueEntryAsync(scope);
        await SeedStatusAsync(scope, entry, attempts: 5);
        await BackdateAsync(scope, entry.Id, hours: 2);

        await RunBatchOnceAsync(scope, useRealBridge: true);

        EntryPostingStatusEntity status = await LoadStatusAsync(scope, entry.Id);
        Assert.Equal(EntryPostingStatuses.Posted, status.Status);

        bool journalExists = await scope.AccountingContext.JournalEntries
            .IgnoreQueryFilters()
            .AnyAsync(j => j.ReferenceId == entry.Id && j.ReferenceType == ManualEntryJournalBridge.ManualEntryReferenceType);
        Assert.True(journalExists, "healed entry must have its journal entry written idempotently");
    }

    [Fact]
    public async Task EntryAtPoisonCap_IsNotSelectedForRetry()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        AccountingEntry retryable = await SeedRevenueEntryAsync(scope);
        AccountingEntry poisoned = await SeedRevenueEntryAsync(scope);
        await SeedStatusAsync(scope, retryable, attempts: 19);
        await SeedStatusAsync(scope, poisoned, attempts: 20);
        await BackdateAsync(scope, retryable.Id, hours: 2);
        await BackdateAsync(scope, poisoned.Id, hours: 2);

        await RunBatchOnceAsync(scope, useRealBridge: true);

        EntryPostingStatusEntity retryableStatus = await LoadStatusAsync(scope, retryable.Id);
        EntryPostingStatusEntity poisonedStatus = await LoadStatusAsync(scope, poisoned.Id);

        Assert.Equal(EntryPostingStatuses.Posted, retryableStatus.Status);
        Assert.Equal(EntryPostingStatuses.Failed, poisonedStatus.Status);
        Assert.Equal(20, poisonedStatus.Attempts);
    }

    [Fact]
    public async Task PoisonAlert_FiresExactlyAtTerminalTransition_NeverPremature_NeverRepeated()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        AccountingEntry entry = await SeedRevenueEntryAsync(scope);
        await SeedStatusAsync(scope, entry, attempts: 18);
        await BackdateAsync(scope, entry.Id, hours: 2);

        // Bridge double honoring the real contract: failure path increments attempts
        // through UpsertPostingStatusAsync(Failed) and returns false.
        var bridge = new Mock<IManualEntryJournalBridge>();
        bridge.Setup(b => b.CreateForAccountingEntryAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()))
            .Returns<AccountingEntry, CancellationToken>(async (e, ct) =>
            {
                var repo = new HKDBookRepository(scope.AccountingContext, NullLogger<HKDBookRepository>.Instance);
                await repo.UpsertPostingStatusAsync(e.Id, e.TenantId, EntryPostingStatuses.Failed, "simulated persistent failure", incrementAttempts: true, ct);
                return false;
            });

        List<string> warnings = [];
        ILogger<JournalPostingRetryWorker> logger = new CapturingLogger<JournalPostingRetryWorker>(warnings);

        // Attempt 18 → 19: one retry remains — terminal alert must NOT fire yet (D-5: poison means >= 20).
        await RunBatchOnceAsync(scope, bridge.Object, logger);
        Assert.DoesNotContain(warnings, w => w.Contains("poison", StringComparison.OrdinalIgnoreCase));

        // Attempt 19 → 20: terminal transition — exactly one structured poison alert.
        await BackdateAsync(scope, entry.Id, hours: 2);
        await RunBatchOnceAsync(scope, bridge.Object, logger);
        string alert = Assert.Single(warnings, w => w.Contains("poison", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(entry.Id.ToString(), alert);

        // Already terminal: never selected again — alert must not repeat.
        warnings.Clear();
        await BackdateAsync(scope, entry.Id, hours: 2);
        await RunBatchOnceAsync(scope, bridge.Object, logger);
        Assert.Empty(warnings);

        EntryPostingStatusEntity status = await LoadStatusAsync(scope, entry.Id);
        Assert.Equal(EntryPostingStatuses.Failed, status.Status);
        Assert.Equal(20, status.Attempts);
    }

    // ── Helpers ─────────────────────────────────────────────────

    private static async Task<AccountingEntry> SeedRevenueEntryAsync(TestContextScope scope)
    {
        AccountingEntry entry = AccountingEntry.CreateRevenue(
            Tenant,
            AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            new Money(125_000m),
            "edge-cell T2 deterministic fixture",
            accountCode: "511",
            reference: $"edgecell-t2-{Guid.NewGuid():N}",
            postingPurpose: AccountingPostingPurposes.Revenue,
            sourceEventType: "ManualEntry",
            paymentMethod: "cash");
        scope.AccountingContext.AccountingEntries.Add(entry);
        await scope.AccountingContext.SaveChangesAsync();
        return entry;
    }

    private static async Task SeedStatusAsync(TestContextScope scope, AccountingEntry entry, int attempts)
    {
        var status = new EntryPostingStatusEntity(entry.Id, Tenant.Value, EntryPostingStatuses.Failed, "simulated WAN partition");
        for (int i = 1; i < attempts; i++)
        {
            status.Update(EntryPostingStatuses.Failed, "simulated retry exhaustion", incrementAttempts: true);
        }
        scope.AccountingContext.EntryPostingStatuses.Add(status);
        await scope.AccountingContext.SaveChangesAsync();
    }

    private static async Task BackdateAsync(TestContextScope scope, Guid entryId, int hours)
    {
        // UpdatedAt has a private setter — compressed-time simulation backdates it directly,
        // same approach as the toxiproxy T2 test but provider-neutral.
        EntryPostingStatusEntity status = await scope.AccountingContext.EntryPostingStatuses
            .IgnoreQueryFilters()
            .FirstAsync(s => s.EntryId == entryId);
        typeof(EntryPostingStatusEntity).GetProperty(nameof(EntryPostingStatusEntity.UpdatedAt))!
            .SetValue(status, DateTime.UtcNow.AddHours(-hours));
        await scope.AccountingContext.SaveChangesAsync();
    }

    private static async Task<EntryPostingStatusEntity> LoadStatusAsync(TestContextScope scope, Guid entryId)
    {
        return await scope.AccountingContext.EntryPostingStatuses
            .IgnoreQueryFilters()
            .FirstAsync(s => s.EntryId == entryId);
    }

    private static async Task RunBatchOnceAsync(TestContextScope scope, bool useRealBridge)
    {
        await RunBatchOnceAsync(scope, bridgeOverride: null, logger: null, useRealBridge);
    }

    private static async Task RunBatchOnceAsync(TestContextScope scope, IManualEntryJournalBridge bridge, ILogger<JournalPostingRetryWorker> logger)
    {
        await RunBatchOnceAsync(scope, bridge, logger, useRealBridge: false);
    }

    private static async Task RunBatchOnceAsync(
        TestContextScope scope,
        IManualEntryJournalBridge? bridgeOverride,
        ILogger<JournalPostingRetryWorker>? logger,
        bool useRealBridge)
    {
        ServiceCollection services = new();
        services.AddScoped<IHKDBookRepository>(_ =>
            new HKDBookRepository(scope.AccountingContext, NullLogger<HKDBookRepository>.Instance));
        services.AddScoped<IAccountingEntryRepository>(_ =>
            new AccountingEntryRepository(scope.AccountingContext, NullLogger<AccountingEntryRepository>.Instance));
        if (useRealBridge)
        {
            services.AddScoped<IManualEntryJournalBridge>(sp =>
                new ManualEntryJournalBridge(
                    sp.GetRequiredService<IHKDBookRepository>(),
                    NullLogger<ManualEntryJournalBridge>.Instance));
        }
        else
        {
            services.AddScoped<IManualEntryJournalBridge>(_ => bridgeOverride!);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        JournalPostingRetryWorker worker = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            logger ?? NullLogger<JournalPostingRetryWorker>.Instance);

        MethodInfo processBatch = typeof(JournalPostingRetryWorker).GetMethod(
            "ProcessBatchAsync",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("JournalPostingRetryWorker.ProcessBatchAsync not found");

        object? result = processBatch.Invoke(worker, [CancellationToken.None]);
        await ((Task)result!).WaitAsync(TimeSpan.FromSeconds(15));
    }

    private sealed class CapturingLogger<T>(List<string> sink) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                sink.Add(formatter(state, exception));
            }
        }
    }
}
