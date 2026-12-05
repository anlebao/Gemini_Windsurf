using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Orchestration;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T4 production seam: ordered offline submission processor for invoice
/// obligations. While the cell is partitioned, invoice obligations accumulate locally with
/// <see cref="PendingInvoiceQueue.IssuedAt"/> preserving the legal obligation time (time of
/// sale). On reconnect the processor submits them in original obligation order —
/// <see cref="PendingInvoiceQueue.SubmittedAt"/> is only set when the provider posting
/// actually completes.
/// </summary>
public interface IInvoiceObligationQueueProcessor
{
    /// <summary>
    /// Submit pending obligations in IssuedAt order. Per-tenant head-of-line blocking:
    /// a failed obligation stops later obligations of the SAME tenant this cycle (their
    /// submission order would otherwise invert), never other tenants.
    /// Returns the number of obligations submitted this cycle.
    /// </summary>
    Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default);
}

public sealed class InvoiceObligationQueueProcessor(
    IAccountingDbContext accountingDbContext,
    IEInvoiceOrchestrator orchestrator,
    ILogger<InvoiceObligationQueueProcessor> logger) : IInvoiceObligationQueueProcessor
{
    private readonly IAccountingDbContext _accountingDbContext = accountingDbContext;
    private readonly IEInvoiceOrchestrator _orchestrator = orchestrator;
    private readonly ILogger<InvoiceObligationQueueProcessor> _logger = logger;

    public async Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        // Oldest obligation first — submission order must equal obligation order.
        List<PendingInvoiceQueue> pending = await _accountingDbContext.PendingInvoiceQueues
            .IgnoreQueryFilters()
            .Where(q => q.Status == PendingInvoiceStatus.PendingInvoice || q.Status == PendingInvoiceStatus.Failed)
            .OrderBy(q => q.IssuedAt)
            .ThenBy(q => q.QueueId)
            .Take(100)
            .ToListAsync(cancellationToken);

        var blockedTenants = new HashSet<Guid>();
        int submitted = 0;

        foreach (PendingInvoiceQueue obligation in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (blockedTenants.Contains(obligation.TenantId.Value))
            {
                continue;
            }

            try
            {
                await SubmitObligationAsync(obligation, cancellationToken);
                submitted++;
            }
            catch (Exception ex)
            {
                obligation.MarkAsFailed(ex.Message);
                obligation.ResetForRetry();
                blockedTenants.Add(obligation.TenantId.Value);
                _logger.LogWarning(ex,
                    "InvoiceObligationQueueProcessor: obligation {QueueId} tenant {TenantId} failed — later obligations of this tenant deferred this cycle",
                    obligation.QueueId, obligation.TenantId.Value);
            }

            await _accountingDbContext.SaveChangesAsync(cancellationToken);
        }

        return submitted;
    }

    private async Task SubmitObligationAsync(PendingInvoiceQueue obligation, CancellationToken cancellationToken)
    {
        ElectronicInvoiceId invoiceId;
        if (obligation.InvoiceId is null)
        {
            // Deterministic idempotency key — a retry after crash must never create a second invoice.
            var key = new InvoiceIdempotencyKey($"PIQ-{obligation.QueueId:N}");
            invoiceId = await _orchestrator.CreateInvoiceAsync(
                obligation.TenantId,
                obligation.OrderId,
                key,
                InvoiceType.HKD,
                obligation.TotalAmount - obligation.VatAmount,
                obligation.VatAmount,
                obligation.TotalAmount,
                customerName: string.Empty,
                customerTaxCode: string.Empty,
                customerAddress: string.Empty,
                cancellationToken);

            // Persist the resume point BEFORE submitting: crash between create and submit
            // must resume at submission, not recreate the invoice.
            obligation.LinkInvoice(invoiceId.Value);
            await _accountingDbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            invoiceId = new ElectronicInvoiceId(obligation.InvoiceId.Value);
        }

        await _orchestrator.SubmitInvoiceAsync(invoiceId, cancellationToken);
        obligation.MarkAsSubmitted();

        _logger.LogInformation(
            "InvoiceObligationQueueProcessor: obligation {QueueId} (issued {IssuedAt}) submitted at {SubmittedAt}",
            obligation.QueueId, obligation.IssuedAt, obligation.SubmittedAt);
    }
}
