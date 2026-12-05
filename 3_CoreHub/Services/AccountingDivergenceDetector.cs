using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T5 implementation. Detection key: a Paid order is divergent when
/// central accounting contains ZERO entries whose reference starts with "{orderId}-"
/// (covers {orderId}-PMT-{paymentId}, {orderId}-COGS and legacy variants).
///
/// Scope boundary: partial-write gaps (some entries exist, some missing) are NOT
/// detected here — amount/count-level divergence belongs to T6 reconcile.
///
/// transactionId recovery: Order.VietQR_TransactionId persists the original key for
/// every ConfirmPayment call, so requeued intents reuse the SAME SourceEventId —
/// RecordOrderPaymentAsync then idempotently reuses any partially-written payment.
/// Legacy orders without a stored key fall back to "recovery-{orderId}".
/// </summary>
public sealed class AccountingDivergenceDetector : IAccountingDivergenceDetector
{
    public const string AlertEventType = "AccountingDivergenceAlert";

    private readonly IVanAnDbContext _dbContext;
    private readonly IOutboxRepository _outboxRepository;
    private readonly IAccountingEntryRepository _accountingEntryRepository;
    private readonly IAccountingDbContext? _accountingDbContext;
    private readonly ILogger<AccountingDivergenceDetector> _logger;
    private readonly int _lookbackDays;
    private readonly int _batchSize;

    public AccountingDivergenceDetector(
        IVanAnDbContext dbContext,
        IOutboxRepository outboxRepository,
        IAccountingEntryRepository accountingEntryRepository,
        ILogger<AccountingDivergenceDetector> logger,
        IConfiguration configuration,
        IAccountingDbContext? accountingDbContext = null)
    {
        _dbContext = dbContext;
        _outboxRepository = outboxRepository;
        _accountingEntryRepository = accountingEntryRepository;
        _logger = logger;
        _accountingDbContext = accountingDbContext;
        _lookbackDays = configuration.GetValue<int>("AccountingDivergence:LookbackDays", 7);
        _batchSize = configuration.GetValue<int>("AccountingDivergence:BatchSize", 100);
    }

    public async Task<AccountingDivergenceReport> DetectAndRequeueAsync(CancellationToken cancellationToken = default)
    {
        var report = new AccountingDivergenceReport();
        DateTime cutoff = DateTime.UtcNow.AddDays(-_lookbackDays);

        // Cross-tenant scan: the cell hosts many tenants in one SQLite business DB.
        // Same IgnoreQueryFilters precedent as OutboxRepository.GetPendingEventsAsync.
        List<Order> paidOrders = await _dbContext.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => o.PaymentStatus == "Paid" && o.OrderDate >= cutoff)
            .OrderBy(o => o.OrderDate)
            .Take(_batchSize)
            .ToListAsync(cancellationToken);

        report.ScannedCount = paidOrders.Count;
        if (paidOrders.Count == 0)
        {
            return report;
        }

        foreach (Order order in paidOrders)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool entriesExist;
            try
            {
                entriesExist = await _accountingEntryRepository.ExistsByReferenceAsync(
                    order.TenantId, order.Id.ToString(), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Central accounting unreachable: divergence cannot be confirmed.
                // Defer the whole cycle without writing anything — during WAN-down the
                // original failure path already wrote intents for new payments, and
                // re-scanning after heal is cheap. This avoids outbox spam.
                report.AccountingUnreachable = true;
                report.DeferredCount = report.ScannedCount - report.HealthyCount - report.AlreadyHealingCount - report.RequeuedCount;
                _logger.LogWarning(ex,
                    "AccountingDivergenceDetector: central accounting unreachable — cycle deferred without writes");
                return report;
            }

            if (entriesExist)
            {
                report.HealthyCount++;
                continue;
            }

            TenantId tenantId = order.TenantId;
            Guid tenantGuid = tenantId.Value;

            bool intentPending = await _dbContext.OutboxMessages
                .IgnoreQueryFilters()
                .AnyAsync(m => m.EventType == AccountingPostingIntentWorker.EventType
                    && m.CorrelationId == order.Id
                    && m.Status == OutboxMessageStatus.Pending, cancellationToken);

            if (intentPending)
            {
                report.AlreadyHealingCount++;
                continue;
            }

            // transactionId fallback order (approved T5 design):
            // 1. persisted Order.VietQR_TransactionId — the original idempotency key;
            // 2. existing payment row's SourceEventId (e.g. C2 backfill synthetic rows) —
            //    reusing it keeps RecordOrderPaymentAsync idempotent instead of duplicating
            //    the payment under a fresh recovery key;
            // 3. deterministic "recovery-{orderId}" when no payment can exist.
            // Safe to query central payments here: this branch is only reached after the
            // entries probe succeeded, i.e. accounting is reachable.
            string transactionId;
            if (!string.IsNullOrWhiteSpace(order.VietQR_TransactionId))
            {
                transactionId = order.VietQR_TransactionId!;
            }
            else if (_accountingDbContext != null)
            {
                string? existingSourceEventId = await _accountingDbContext.OrderPayments
                    .IgnoreQueryFilters()
                    .Where(p => p.OrderId == order.Id)
                    .OrderBy(p => p.PaidAt)
                    .Select(p => p.SourceEventId)
                    .FirstOrDefaultAsync(cancellationToken);
                transactionId = existingSourceEventId ?? $"recovery-{order.Id}";
            }
            else
            {
                transactionId = $"recovery-{order.Id}";
            }

            var intentPayload = new
            {
                orderId = order.Id,
                tenantId = tenantGuid,
                transactionId,
                paymentMethod = order.PaymentMethod,
                totalAmount = order.TotalAmount,
                subTotal = order.SubTotal,
                discountAmount = order.DiscountAmount,
                totalVatAmount = order.TotalVatAmount,
                depositPaidAmount = order.DepositPaidAmount,
                orderDate = order.OrderDate,
                schemaVersion = 1,
                status = "Pending",
                reason = "AccountingDivergenceDetected",
                occurredAt = DateTime.UtcNow
            };

            var intentEvent = new OutboxEvent(
                tenantId,
                new ElectronicInvoiceId(Guid.Empty),
                AccountingPostingIntentWorker.EventType,
                JsonSerializer.Serialize(intentPayload),
                correlationId: order.Id);
            await _outboxRepository.EnqueueAsync(intentEvent, cancellationToken);

            var alertPayload = new
            {
                orderId = order.Id,
                tenantId = tenantGuid,
                transactionId,
                reason = "Paid order has zero accounting entries",
                detectedAt = DateTime.UtcNow
            };
            var alertEvent = new OutboxEvent(
                tenantId,
                new ElectronicInvoiceId(Guid.Empty),
                AlertEventType,
                JsonSerializer.Serialize(alertPayload),
                correlationId: order.Id);
            await _outboxRepository.EnqueueAsync(alertEvent, cancellationToken);

            await _dbContext.SaveChangesAsync(cancellationToken);

            report.RequeuedCount++;
            report.Divergences.Add(new AccountingDivergenceItem
            {
                OrderId = order.Id,
                TenantId = tenantGuid,
                Reason = "Paid order has zero accounting entries — intent requeued"
            });

            _logger.LogWarning(
                "AccountingDivergenceAlert: order {OrderId} tenant {TenantId} is Paid but has zero accounting entries — requeued posting intent",
                order.Id, tenantGuid);
        }

        return report;
    }
}
