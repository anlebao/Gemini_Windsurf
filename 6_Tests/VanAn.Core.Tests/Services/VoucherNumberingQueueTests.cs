using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Journal;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using Xunit;
using OutboxMessage = VanAn.CoreHub.Infrastructure.OutboxMessage;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// Edge-Cell S1/T3: voucher numbers are never allocated locally/offline; when numbering is
/// unreachable the manual entry write is deferred through a durable intent, and the reconnect
/// processor allocates the number inside the same transaction that writes the central entry —
/// gap-free, idempotent, immutable-compliant.
/// </summary>
public class VoucherNumberingQueueTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("d3700003-0000-0000-0000-000000000003"));

    // ── Part 1: deferral inside AccountingEntryService ─────────

    [Fact]
    public async Task NumberingUnreachable_WithOutbox_DefersWriteAndEnqueuesIntent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Mock<IAccountingEntryRepository> entries = EntriesMock();
        (AccountingEntryService service, Mock<IVoucherNumberService> numbering) = BuildService(scope, entries, includeOutbox: true);
        numbering.Setup(n => n.NextNumberAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated voucher sequence unreachable"));

        var result = await service.CreateRevenueEntryAsync(
            Tenant, AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            42_000m, "T3 deferred manual receipt", accountCode: "511", reference: null, paymentMethod: "cash");

        Assert.Null(result.VoucherNumber);
        entries.Verify(r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()), Times.Never);

        OutboxMessage intent = Assert.Single(GetIntents(scope));
        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        Assert.Equal("Revenue", payload.RootElement.GetProperty("entryType").GetString());
        Assert.Equal("PT", payload.RootElement.GetProperty("voucherType").GetString());
        Assert.Equal(42_000m, payload.RootElement.GetProperty("amount").GetDecimal());
        Assert.Equal("VoucherNumberingUnreachable", payload.RootElement.GetProperty("reason").GetString());
        Assert.NotEqual(Guid.Empty, payload.RootElement.GetProperty("correlationId").GetGuid());
    }

    [Fact]
    public async Task NumberingUnreachable_WithoutOutbox_LegacyNullVoucherWrite()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Mock<IAccountingEntryRepository> entries = EntriesMock();
        (AccountingEntryService service, Mock<IVoucherNumberService> numbering) = BuildService(scope, entries, includeOutbox: false);
        numbering.Setup(n => n.NextNumberAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated outage"));

        var result = await service.CreateRevenueEntryAsync(
            Tenant, AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            42_000m, "legacy fallback", accountCode: "511", reference: null, paymentMethod: "cash");

        Assert.Null(result.VoucherNumber);
        entries.Verify(r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(GetIntents(scope));
    }

    [Fact]
    public async Task NumberingHealthy_NormalWriteWithNumber_NoIntent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Mock<IAccountingEntryRepository> entries = EntriesMock();
        (AccountingEntryService service, Mock<IVoucherNumberService> numbering) = BuildService(scope, entries, includeOutbox: true);
        numbering.Setup(n => n.NextNumberAsync(It.IsAny<TenantId>(), "PT", It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("PT-2026-00077");

        var result = await service.CreateRevenueEntryAsync(
            Tenant, AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            42_000m, "healthy path", accountCode: "511", reference: null, paymentMethod: "cash");

        Assert.Equal("PT-2026-00077", result.VoucherNumber);
        entries.Verify(r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(GetIntents(scope));
    }

    [Fact]
    public async Task OrderDrivenEntry_NeverAllocates_NeverDefers()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Mock<IAccountingEntryRepository> entries = EntriesMock();
        (AccountingEntryService service, Mock<IVoucherNumberService> numbering) = BuildService(scope, entries, includeOutbox: true);

        await service.CreateRevenueEntryAsync(
            Tenant, AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            42_000m, "order-driven", accountCode: "511", reference: "order-ref-1", paymentMethod: "cash");

        numbering.Verify(n => n.NextNumberAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        entries.Verify(r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(GetIntents(scope));
    }

    // ── Part 2: reconnect processor ─────────────────────────────

    [Fact]
    public async Task Processor_ReconnectAllocatesAndWrites_InSequenceFormat()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Guid correlationId = Guid.NewGuid();
        OutboxEvent intent = BuildIntentPayload(correlationId, amount: 42_000m);

        VoucherNumberingQueueProcessor processor = BuildProcessor(scope);
        await processor.ProcessIntentAsync(intent);

        AccountingEntry entry = await scope.AccountingContext.AccountingEntries
            .IgnoreQueryFilters()
            .SingleAsync(e => e.CorrelationId == correlationId);
        Assert.Matches(@"^PT-\d{4}-00001$", entry.VoucherNumber);
        Assert.Equal(42_000m, entry.Amount);

        // JE bridge ran — manual receipt must reach the HKD book just like the synchronous path.
        bool jeExists = await scope.AccountingContext.JournalEntries
            .IgnoreQueryFilters()
            .AnyAsync(j => j.ReferenceId == entry.Id && j.ReferenceType == ManualEntryJournalBridge.ManualEntryReferenceType);
        Assert.True(jeExists);
    }

    [Fact]
    public async Task Processor_RunTwice_Idempotent_NoGapIntroduced()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Guid correlationId = Guid.NewGuid();
        OutboxEvent intent = BuildIntentPayload(correlationId, amount: 42_000m);
        VoucherNumberingQueueProcessor processor = BuildProcessor(scope);

        await processor.ProcessIntentAsync(intent);
        await processor.ProcessIntentAsync(intent);

        int entryCount = await scope.AccountingContext.AccountingEntries
            .IgnoreQueryFilters()
            .CountAsync(e => e.CorrelationId == correlationId);
        Assert.Equal(1, entryCount);

        VoucherSequenceEntity sequence = await scope.AccountingContext.VoucherSequences
            .IgnoreQueryFilters()
            .SingleAsync(s => s.TenantId == Tenant.Value && s.VoucherType == "PT");
        Assert.Equal(1, sequence.LastNumber);
    }

    [Fact]
    public async Task Processor_TwoIntents_SequentialGapFreeNumbers()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        VoucherNumberingQueueProcessor processor = BuildProcessor(scope);

        await processor.ProcessIntentAsync(BuildIntentPayload(Guid.NewGuid(), amount: 10_000m));
        await processor.ProcessIntentAsync(BuildIntentPayload(Guid.NewGuid(), amount: 20_000m));

        List<string> numbers = (await scope.AccountingContext.AccountingEntries
                .IgnoreQueryFilters()
                .ToListAsync())
            .OrderBy(e => e.Amount)
            .Select(e => e.VoucherNumber!)
            .ToList();
        Assert.Equal(2, numbers.Count);
        Assert.EndsWith("00001", numbers[0]);
        Assert.EndsWith("00002", numbers[1]);
    }

    [Fact]
    public async Task Processor_EntryAlreadyExists_NoOp()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Guid correlationId = Guid.NewGuid();

        // Pre-existing entry with same correlation — simulates crash after commit before intent marked.
        AccountingEntry existing = AccountingEntry.CreateRevenue(
            Tenant, AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month), new Money(42_000m),
            "already written", accountCode: "511", reference: null, correlationId: correlationId,
            postingPurpose: AccountingPostingPurposes.ManualReceipt, sourceEventType: "ManualEntry",
            voucherNumber: "PT-2026-00009", paymentMethod: "cash");
        scope.AccountingContext.AccountingEntries.Add(existing);
        await scope.AccountingContext.SaveChangesAsync();

        VoucherNumberingQueueProcessor processor = BuildProcessor(scope);
        await processor.ProcessIntentAsync(BuildIntentPayload(correlationId, amount: 42_000m));

        int count = await scope.AccountingContext.AccountingEntries.IgnoreQueryFilters().CountAsync();
        Assert.Equal(1, count);
    }

    // ── Helpers ─────────────────────────────────────────────────

    private static Mock<IAccountingEntryRepository> EntriesMock()
    {
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.GetByTenantAndDateRangeAsync(It.IsAny<TenantId>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AccountingEntry>());
        entries.Setup(r => r.GetByTenantAndTransactionDateRangeAsync(It.IsAny<TenantId>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AccountingEntry>());
        entries.Setup(r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return entries;
    }

    private static (AccountingEntryService, Mock<IVoucherNumberService>) BuildService(
        TestContextScope scope, Mock<IAccountingEntryRepository> entries, bool includeOutbox)
    {
        Mock<IPeriodClosingService> periodClosing = new();
        periodClosing.Setup(svc => svc.GetPeriodStatusAsync(It.IsAny<AccountingPeriod>(), It.IsAny<TenantId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PeriodClosingStatus.Open);

        Mock<IAuditTrailService> audit = new();
        audit.Setup(svc => svc.LogCreateAsync(It.IsAny<AuditableEntityType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AuditLog?)null);

        Mock<IVoucherNumberService> numbering = new();

        var service = new AccountingEntryService(
            entries.Object,
            audit.Object,
            periodClosing.Object,
            NullLogger<AccountingEntryService>.Instance,
            voucherNumberService: numbering.Object,
            outboxRepository: includeOutbox ? new OutboxRepository(scope.Context, NullLogger<OutboxRepository>.Instance) : null,
            businessDbContext: includeOutbox ? scope.Context : null);
        return (service, numbering);
    }

    private static VoucherNumberingQueueProcessor BuildProcessor(TestContextScope scope)
    {
        var hkdRepo = new HKDBookRepository(scope.AccountingContext, NullLogger<HKDBookRepository>.Instance);
        return new VoucherNumberingQueueProcessor(
            scope.AccountingContext,
            new AccountingEntryRepository(scope.AccountingContext, NullLogger<AccountingEntryRepository>.Instance),
            new ManualEntryJournalBridge(hkdRepo, NullLogger<ManualEntryJournalBridge>.Instance),
            NullLogger<VoucherNumberingQueueProcessor>.Instance);
    }

    private static OutboxEvent BuildIntentPayload(Guid correlationId, decimal amount)
    {
        var payload = new
        {
            schemaVersion = 1,
            status = "Pending",
            reason = "VoucherNumberingUnreachable",
            entryType = "Revenue",
            tenantId = Tenant.Value,
            amount,
            description = "T3 processor fixture",
            accountCode = "511",
            vendor = (string?)null,
            category = (string?)null,
            industrySector = (string?)null,
            transactionDate = (DateTime?)null,
            paymentMethod = "cash",
            cashAccountCode = (string?)null,
            voucherType = "PT",
            year = DateTime.UtcNow.Year,
            correlationId,
            occurredAt = DateTime.UtcNow
        };
        return new OutboxEvent(
            Tenant,
            new ElectronicInvoiceId(Guid.Empty),
            VoucherNumberingQueueProcessor.EventType,
            JsonSerializer.Serialize(payload),
            correlationId: correlationId);
    }

    private static List<OutboxMessage> GetIntents(TestContextScope scope)
    {
        return [.. scope.Context.OutboxMessages
            .IgnoreQueryFilters()
            .Where(m => m.EventType == VoucherNumberingQueueProcessor.EventType)];
    }
}
