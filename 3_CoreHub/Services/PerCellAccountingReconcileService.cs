using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T6: per-cell daily reconciliation report. Compares the cell's paid-order
/// count/sum against central accounting entries keyed by order reference. Mismatch is data,
/// not exception — the report is the contract.
/// NOTE: CellId on Tenant/ShopInstance is intentionally absent pending the Gate 5/D-6
/// cell-identity decision; the cell scope is carried as an explicit parameter meanwhile.
/// </summary>
public sealed record CellAccountingReconcileReport(
    string CellId,
    DateOnly Date,
    int OrderCount,
    decimal OrderSum,
    int MatchedEntryOrderCount,
    decimal RevenueEntrySum,
    bool Balanced,
    IReadOnlyList<Guid> DivergentOrderIds,
    DateTime GeneratedAt);

public interface IPerCellAccountingReconcileService
{
    /// <summary>
    /// Reconcile one cell's paid orders for a business date against central accounting entries.
    /// Balanced when every paid order has its entries and the revenue-entry sum equals the order sum.
    /// </summary>
    Task<CellAccountingReconcileReport> ReconcileCellAsync(
        string cellId, DateOnly date, CancellationToken cancellationToken = default);
}

public sealed class PerCellAccountingReconcileService(
    IVanAnDbContext businessDbContext,
    IAccountingEntryRepository entryRepository,
    ILogger<PerCellAccountingReconcileService> logger) : IPerCellAccountingReconcileService
{
    private readonly IVanAnDbContext _businessDbContext = businessDbContext;
    private readonly IAccountingEntryRepository _entryRepository = entryRepository;
    private readonly ILogger<PerCellAccountingReconcileService> _logger = logger;

    public async Task<CellAccountingReconcileReport> ReconcileCellAsync(
        string cellId, DateOnly date, CancellationToken cancellationToken = default)
    {
        DateTime dayStart = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime dayEnd = dayStart.AddDays(1);

        // The cell IS the local order store — every paid order in this DB belongs to the cell scope.
        List<Order> paidOrders = await _businessDbContext.Orders
            .IgnoreQueryFilters()
            .Where(o => o.PaymentStatus == "Paid" && o.CreatedAt >= dayStart && o.CreatedAt < dayEnd)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync(cancellationToken);

        decimal orderSum = paidOrders.Sum(o => o.TotalAmount);
        var divergentOrderIds = new List<Guid>();
        decimal revenueEntrySum = 0m;

        // One batch query per tenant instead of N+1 per order: entries are keyed by reference
        // '{orderId}-PMT-*' / '{orderId}-COGS', so grouping by the order-id prefix reconstructs
        // the per-order mapping. Revenue-side only for the sum — COGS mirrors cost and would double-count.
        var orderIds = paidOrders.Select(o => o.Id).ToHashSet();
        var matchedLookup = new Dictionary<Guid, decimal>();
        foreach (IGrouping<TenantId, Order> tenantGroup in paidOrders.GroupBy(o => o.TenantId))
        {
            IEnumerable<AccountingEntry> tenantEntries = await _entryRepository.GetByTenantAndTransactionDateRangeAsync(
                tenantGroup.Key, dayStart, dayEnd, cancellationToken);
            foreach (AccountingEntry entry in tenantEntries)
            {
                if (entry.Reference is null || entry.Reference.Length < 36)
                {
                    continue;
                }
                if (!Guid.TryParse(entry.Reference[..36], out Guid orderId) || !orderIds.Contains(orderId))
                {
                    continue;
                }
                if (entry.EntryType == AccountingEntryType.Revenue)
                {
                    matchedLookup[orderId] = matchedLookup.GetValueOrDefault(orderId) + entry.Amount;
                }
                else
                {
                    matchedLookup.TryAdd(orderId, 0m);
                }
            }
        }

        foreach (Order order in paidOrders)
        {
            if (!matchedLookup.ContainsKey(order.Id))
            {
                divergentOrderIds.Add(order.Id);
            }
        }
        int matchedOrders = paidOrders.Count - divergentOrderIds.Count;
        revenueEntrySum = matchedLookup.Values.Sum();

        bool balanced = divergentOrderIds.Count == 0 && revenueEntrySum == orderSum;

        var report = new CellAccountingReconcileReport(
            cellId,
            date,
            paidOrders.Count,
            orderSum,
            matchedOrders,
            revenueEntrySum,
            balanced,
            divergentOrderIds,
            DateTime.UtcNow);

        if (!balanced)
        {
            _logger.LogWarning(
                "PerCellAccountingReconcile: cell {CellId} date {Date} MISMATCH — orders {OrderCount}/{OrderSum} vs matched {MatchedCount}/{EntrySum}, divergent orders: {DivergentCount}",
                cellId, date, report.OrderCount, report.OrderSum, report.MatchedEntryOrderCount, report.RevenueEntrySum, divergentOrderIds.Count);
        }
        else
        {
            _logger.LogInformation(
                "PerCellAccountingReconcile: cell {CellId} date {Date} balanced — {OrderCount} orders, sum {OrderSum}",
                cellId, date, report.OrderCount, report.OrderSum);
        }

        return report;
    }
}
