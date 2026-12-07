using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;

namespace VanAn.CoreHub.Services
{
    /// <summary>PA-10: reconcile map cell receipt ↔ central accounting voucher.</summary>
    public interface ICellReceiptReconcileService
    {
        /// <summary>Backfill AccountingEntryId/VoucherNumber cho receipts của cell chưa link. Trả số row vừa link.</summary>
        Task<int> RelinkAsync(string? cellCode = null, CancellationToken cancellationToken = default);

        /// <summary>Report theo cell: tổng receipts + linked + pending + danh sách rows.</summary>
        Task<CellReceiptReconcileReport> GetReportAsync(string cellCode, CancellationToken cancellationToken = default);
    }

    public sealed record CellReceiptReconcileReport(
        string CellCode,
        int TotalReceipts,
        int LinkedCount,
        int PendingCount,
        IReadOnlyList<CellReceiptReconcileRow> Rows);

    public sealed record CellReceiptReconcileRow(
        string LocalReceiptNumber,
        Guid OrderId,
        DateTime IssuedAt,
        Guid? AccountingEntryId,
        string? VoucherNumber);

    /// <summary>
    /// PA-10 (FR-9): sau WAN heal, receipts cấp local trên cell đã sync lên central qua
    /// OrderPaymentStatusChanged ingest (CellReceipts rows, unlinked). Accounting entries
    /// của cùng order tới sau qua posting path — entry Reference = "{orderId}-PMT-…".
    /// RelinkAsync join receipt↔entry để map biên lai local ↔ voucher/bút toán chính thức.
    /// Idempotent: row đã link bỏ qua.
    /// </summary>
    public sealed class CellReceiptReconcileService(
        IVanAnDbContext vanAnDbContext,
        IAccountingDbContext accountingDbContext,
        ILogger<CellReceiptReconcileService> logger) : ICellReceiptReconcileService
    {
        private readonly IVanAnDbContext _vanAn = vanAnDbContext;
        private readonly IAccountingDbContext _acct = accountingDbContext;
        private readonly ILogger<CellReceiptReconcileService> _logger = logger;

        /// <inheritdoc />
        public async Task<int> RelinkAsync(string? cellCode = null, CancellationToken cancellationToken = default)
        {
            var query = _vanAn.CellReceipts
                .IgnoreQueryFilters()
                .Where(r => r.AccountingEntryId == null);
            if (!string.IsNullOrWhiteSpace(cellCode))
            {
                query = query.Where(r => r.CellCode == cellCode);
            }

            List<CellReceipt> pending = await query.ToListAsync(cancellationToken);
            if (pending.Count == 0)
            {
                return 0;
            }

            List<Guid> orderIds = pending.Select(r => r.OrderId).Distinct().ToList();
            List<Shared.Domain.TenantId> tenantIds = pending
                .Select(r => new Shared.Domain.TenantId(r.TenantId)).Distinct().ToList();
            var prefixSet = orderIds.Select(o => $"{o}-PMT-").ToList();

            // Entry reference = "{orderId}-PMT-{paymentId:N}" — prefix match by order.
            // Query scoped theo tenants của pending receipts; prefix match client-side
            // (provider-agnostic — EF không dịch được list.Any(StartsWith) trên mọi provider).
            List<Shared.Domain.AccountingEntry> candidates = await _acct.AccountingEntries
                .IgnoreQueryFilters()
                .Where(e => e.Reference != null && tenantIds.Contains(e.TenantId))
                .ToListAsync(cancellationToken);
            List<Shared.Domain.AccountingEntry> entries = candidates
                .Where(e => prefixSet.Any(p => e.Reference!.StartsWith(p, StringComparison.Ordinal)))
                .ToList();

            int linked = 0;
            foreach (CellReceipt receipt in pending)
            {
                string prefix = $"{receipt.OrderId}-PMT-";
                Shared.Domain.AccountingEntry? entry = entries
                    .Where(e => e.Reference != null && e.Reference.StartsWith(prefix))
                    .OrderBy(e => e.TransactionDate)
                    .FirstOrDefault();
                if (entry == null)
                {
                    continue;
                }

                receipt.AccountingEntryId = entry.Id;
                receipt.VoucherNumber = entry.VoucherNumber;
                receipt.LinkedAt = DateTime.UtcNow;
                linked++;
            }

            if (linked > 0)
            {
                _ = await _vanAn.SaveChangesAsync(cancellationToken);
                _logger.LogInformation("CellReceiptReconcileService: linked {Linked} receipts (cell {CellCode})", linked, cellCode ?? "*");
            }

            return linked;
        }

        /// <inheritdoc />
        public async Task<CellReceiptReconcileReport> GetReportAsync(string cellCode, CancellationToken cancellationToken = default)
        {
            List<CellReceipt> rows = await _vanAn.CellReceipts
                .IgnoreQueryFilters()
                .Where(r => r.CellCode == cellCode)
                .OrderBy(r => r.LocalReceiptNumber)
                .ToListAsync(cancellationToken);

            var mapped = rows.Select(r => new CellReceiptReconcileRow(
                r.LocalReceiptNumber, r.OrderId, r.IssuedAt, r.AccountingEntryId, r.VoucherNumber))
                .ToList();

            return new CellReceiptReconcileReport(
                cellCode,
                mapped.Count,
                mapped.Count(r => r.AccountingEntryId != null),
                mapped.Count(r => r.AccountingEntryId == null),
                mapped);
        }
    }
}
