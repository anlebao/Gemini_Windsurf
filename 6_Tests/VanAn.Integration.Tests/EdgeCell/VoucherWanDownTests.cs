using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using VanAn.Shared.DTOs;

namespace VanAn.Integration.Tests.EdgeCell;

public sealed class VoucherWanDownTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("e1ce0003-0000-0000-0000-000000000003"));

    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public async Task T3_VoucherNumberingOffline_IsNotAllocatedLocally_AndRequiresDurableGapFreeReconnectQueue()
    {
        await using EdgeCellBusinessDb businessDb = await EdgeCellAccountingWanFixture.CreateBusinessDbAsync(Tenant.Value);

        Mock<IAccountingEntryRepository> entryRepository = new();
        entryRepository
            .Setup(r => r.GetByTenantAndDateRangeAsync(
                It.IsAny<TenantId>(),
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AccountingEntry>());
        entryRepository
            .Setup(r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        Mock<IPeriodClosingService> periodClosingService = new();
        periodClosingService
            .Setup(s => s.GetPeriodStatusAsync(
                It.IsAny<AccountingPeriod>(),
                It.IsAny<TenantId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(PeriodClosingStatus.Open);

        Mock<IAuditTrailService> auditTrailService = new();
        auditTrailService
            .Setup(s => s.LogCreateAsync(
                It.IsAny<AuditableEntityType>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((AuditLog?)null);

        Mock<IVoucherNumberService> voucherNumberService = new();
        voucherNumberService
            .Setup(s => s.NextNumberAsync(
                It.IsAny<TenantId>(),
                VoucherNumberService.TypeReceipt,
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated voucher sequence unreachable during WAN partition"));

        // S1/T3 behavioral wiring: production hosts always compose the outbox + business context,
        // so the deferred-write path is what this test must exercise. Without them the service
        // falls back to the legacy numberless write and the compliance hole stays invisible.
        AccountingEntryService service = new(
            entryRepository.Object,
            auditTrailService.Object,
            periodClosingService.Object,
            NullLogger<AccountingEntryService>.Instance,
            voucherNumberService: voucherNumberService.Object,
            outboxRepository: businessDb.Outbox,
            businessDbContext: businessDb.Context);

        AccountingEntryDto result = await service.CreateRevenueEntryAsync(
            Tenant,
            AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            42_000m,
            "Edge-cell T3 voucher offline fixture",
            accountCode: "511",
            reference: null,
            paymentMethod: "cash");

        result.VoucherNumber.Should().BeNull(
            "the edge-cell constraint is absolute: voucher numbers must never be allocated locally/offline");

        entryRepository.Verify(
            r => r.AddAsync(It.IsAny<AccountingEntry>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "a numberless write is a permanent compliance hole (entries are immutable) — the write itself must be deferred");

        List<OutboxEvent> pendingEvents = await businessDb.Outbox.GetPendingEventsAsync();
        List<string> missing = [];

        if (!pendingEvents.Any(e => e.EventType == EdgeCellWanDownContracts.VoucherNumberingRequestedEvent))
        {
            missing.Add("durable local voucher-numbering queue intent");
        }

        if (EdgeCellWanDownContracts.FindCoreHubType(EdgeCellWanDownContracts.VoucherNumberingQueueProcessorContract) is null)
        {
            missing.Add($"'{EdgeCellWanDownContracts.VoucherNumberingQueueProcessorContract}' reconnect processor contract");
        }

        missing.Should().BeEmpty(
            "S1/T3 requires queued vouchers to be numbered only after reconnect, inside the same transaction that writes the central accounting entry, preserving a gap-free sequence");
    }
}
