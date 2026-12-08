using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    public sealed record RevenueEntryDto(
        Guid Id, string Period, string Source, decimal Amount,
        string? SourceRef, string? Description, DateTime CreatedAt);

    public sealed record CostEntryDto(
        Guid Id, string Period, string Category, decimal Amount,
        string? SourceRef, string? Description, DateTime CreatedAt);

    public sealed record SourceTotalDto(string Key, decimal Total);

    public sealed record RevenueCostReportDto(
        IReadOnlyList<RevenueEntryDto> Revenues,
        IReadOnlyList<CostEntryDto> Costs,
        IReadOnlyList<SourceTotalDto> RevenueBySource,
        IReadOnlyList<SourceTotalDto> CostByCategory,
        decimal TotalRevenue, decimal TotalCost, decimal Net);

    public interface ICoopRevenueCostService
    {
        /// <summary>Ghi doanh thu HTX giữ lại (UC-ECO-02). Idempotent per (tenant, source, sourceRef).</summary>
        Task<Guid> RecordRevenueAsync(Guid htxTenantId, string period, CoopRevenueSource source,
            decimal amount, string? sourceRef, string? description, Guid recordedByUserId, CancellationToken ct = default);

        /// <summary>Ghi chi phí phân bổ (UC-ECO-03). Idempotent per (tenant, category, sourceRef).</summary>
        Task<Guid> RecordCostAsync(Guid htxTenantId, string period, CoopCostCategory category,
            decimal amount, string? sourceRef, string? description, Guid recordedByUserId, CancellationToken ct = default);

        /// <summary>
        /// Import commission ledger (Earned/Paid, FinalizedAt trong kỳ) → revenue entries
        /// Commission — hoa hồng HTX thu trên doanh số thành viên = doanh thu dịch vụ giữ lại
        /// (UC-ECO-02). Idempotent theo "CLE:{id}".
        /// </summary>
        Task<int> CollectCommissionsAsync(Guid htxTenantId, string period,
            DateTime periodFrom, DateTime periodTo, Guid recordedByUserId, CancellationToken ct = default);

        Task<RevenueCostReportDto> GetReportAsync(Guid htxTenantId, string period, CancellationToken ct = default);
    }

    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): sổ doanh thu giữ lại + chi phí HTX.
    /// Append-only; SourceRef là idempotency key. Chỉ HTX tenant (HtxProfile tồn tại).
    /// </summary>
    public class CoopRevenueCostService(
        VanAnDbContext dbContext,
        ILogger<CoopRevenueCostService> logger) : ICoopRevenueCostService
    {
        public async Task<Guid> RecordRevenueAsync(Guid htxTenantId, string period, CoopRevenueSource source,
            decimal amount, string? sourceRef, string? description, Guid recordedByUserId, CancellationToken ct = default)
        {
            await RequireHtxAsync(htxTenantId, ct);
            var htxVo = new TenantId(htxTenantId);
            var normalizedRef = string.IsNullOrWhiteSpace(sourceRef) ? null : sourceRef.Trim();

            if (normalizedRef is not null)
            {
                var existing = await dbContext.CoopRevenueEntries
                    .IgnoreQueryFilters().AsNoTracking()
                    .Where(e => e.TenantId == htxVo && e.Source == source && e.SourceRef == normalizedRef)
                    .Select(e => e.Id)
                    .FirstOrDefaultAsync(ct);
                if (existing != Guid.Empty) return existing; // idempotent
            }

            var entry = CoopRevenueEntry.Record(htxVo, period, source, amount, normalizedRef, description, recordedByUserId);
            dbContext.CoopRevenueEntries.Add(entry);
            await dbContext.SaveChangesAsync(ct);
            return entry.Id;
        }

        public async Task<Guid> RecordCostAsync(Guid htxTenantId, string period, CoopCostCategory category,
            decimal amount, string? sourceRef, string? description, Guid recordedByUserId, CancellationToken ct = default)
        {
            await RequireHtxAsync(htxTenantId, ct);
            var htxVo = new TenantId(htxTenantId);
            var normalizedRef = string.IsNullOrWhiteSpace(sourceRef) ? null : sourceRef.Trim();

            if (normalizedRef is not null)
            {
                var existing = await dbContext.CoopCostEntries
                    .IgnoreQueryFilters().AsNoTracking()
                    .Where(e => e.TenantId == htxVo && e.Category == category && e.SourceRef == normalizedRef)
                    .Select(e => e.Id)
                    .FirstOrDefaultAsync(ct);
                if (existing != Guid.Empty) return existing;
            }

            var entry = CoopCostEntry.Record(htxVo, period, category, amount, normalizedRef, description, recordedByUserId);
            dbContext.CoopCostEntries.Add(entry);
            await dbContext.SaveChangesAsync(ct);
            return entry.Id;
        }

        public async Task<int> CollectCommissionsAsync(Guid htxTenantId, string period,
            DateTime periodFrom, DateTime periodTo, Guid recordedByUserId, CancellationToken ct = default)
        {
            await RequireHtxAsync(htxTenantId, ct);
            var htxVo = new TenantId(htxTenantId);

            var commissions = await dbContext.CommissionLedgerEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == htxVo
                    && (e.State == CommissionLedgerState.Earned || e.State == CommissionLedgerState.Paid)
                    && e.FinalizedAt >= periodFrom && e.FinalizedAt < periodTo)
                .Select(e => new { e.Id, e.GrossCommissionAmount })
                .ToListAsync(ct);

            var existingRefs = await dbContext.CoopRevenueEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == htxVo && e.Source == CoopRevenueSource.Commission && e.SourceRef != null)
                .Select(e => e.SourceRef!)
                .ToListAsync(ct);
            var seen = existingRefs.ToHashSet();

            var imported = 0;
            foreach (var c in commissions)
            {
                var sourceRef = $"CLE:{c.Id}";
                if (seen.Contains(sourceRef)) continue;
                dbContext.CoopRevenueEntries.Add(CoopRevenueEntry.Record(htxVo, period,
                    CoopRevenueSource.Commission, c.GrossCommissionAmount,
                    sourceRef, $"Hoa hồng thu trên doanh số (commission {c.Id})", recordedByUserId));
                imported++;
            }
            if (imported > 0)
            {
                await dbContext.SaveChangesAsync(ct);
                logger.LogInformation("Collected {Count} commission revenue entries for HTX {HtxId} period {Period}",
                    imported, htxTenantId, period);
            }
            return imported;
        }

        public async Task<RevenueCostReportDto> GetReportAsync(Guid htxTenantId, string period, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);

            var revenues = await dbContext.CoopRevenueEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == htxVo && e.Period == period)
                .OrderBy(e => e.CreatedAt)
                .ToListAsync(ct);
            var costs = await dbContext.CoopCostEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == htxVo && e.Period == period)
                .OrderBy(e => e.CreatedAt)
                .ToListAsync(ct);

            var revenueDtos = revenues.Select(e => new RevenueEntryDto(
                e.Id, e.Period, e.Source.ToString(), e.Amount, e.SourceRef, e.Description, e.CreatedAt)).ToList();
            var costDtos = costs.Select(e => new CostEntryDto(
                e.Id, e.Period, e.Category.ToString(), e.Amount, e.SourceRef, e.Description, e.CreatedAt)).ToList();

            var revenueBySource = revenues.GroupBy(e => e.Source)
                .Select(g => new SourceTotalDto(g.Key.ToString(), g.Sum(e => e.Amount))).ToList();
            var costByCategory = costs.GroupBy(e => e.Category)
                .Select(g => new SourceTotalDto(g.Key.ToString(), g.Sum(e => e.Amount))).ToList();

            var totalRevenue = revenues.Sum(e => e.Amount);
            var totalCost = costs.Sum(e => e.Amount);
            return new RevenueCostReportDto(revenueDtos, costDtos, revenueBySource, costByCategory,
                totalRevenue, totalCost, totalRevenue - totalCost);
        }

        private async Task RequireHtxAsync(Guid htxTenantId, CancellationToken ct)
        {
            var htxVo = new TenantId(htxTenantId);
            var isHtx = await dbContext.HtxProfiles.IgnoreQueryFilters()
                .AnyAsync(p => p.TenantId == htxVo, ct);
            if (!isHtx)
                throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");
        }
    }
}
