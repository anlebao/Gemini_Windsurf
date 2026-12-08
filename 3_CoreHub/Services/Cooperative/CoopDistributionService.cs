using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    public sealed record DistributionDetailDto(
        Guid Id, Guid MemberId, string? MemberNumber,
        decimal WeightedShare, decimal CapitalShare,
        decimal PatronageAmount, decimal CapitalAmount, decimal TotalAmount);

    public sealed record DistributionRunDto(
        Guid Id, Guid ResolutionId, string Period, string Status, int Version,
        decimal TotalDistributable, decimal FundTrich, decimal OtherTrich, decimal Remainder,
        decimal PatronagePool, decimal CapitalPool, decimal Undistributed,
        IReadOnlyList<string> Warnings, DateTime ComputedAt, Guid ComputedByUserId,
        IReadOnlyList<DistributionDetailDto> Details);

    public interface ICoopDistributionService
    {
        /// <summary>
        /// UC-ECO-06: sinh phương án phân phối từ Approved resolution của kỳ.
        /// Trích quỹ trước → P → patronage pool theo WeightedShare (chỉ OfficialMember,
        /// Đ86.3a) + capital pool theo V_i/ΣV (Official + LinkedCapital).
        /// Idempotent: run sống cùng resolution → trả lại; khác resolution → cancel + version+1.
        /// Kết quả = PROPOSED, chưa chi tiền — approve/voucher/paid thuộc CE-3.2.
        /// </summary>
        Task<DistributionRunDto> GenerateProposalAsync(
            Guid htxTenantId, string period, DateTime periodFrom, DateTime periodTo,
            Guid computedByUserId, CancellationToken ct = default);

        Task<IReadOnlyList<DistributionRunDto>> ListRunsAsync(
            Guid htxTenantId, string? period, CancellationToken ct = default);

        Task<DistributionRunDto?> GetRunAsync(Guid runId, CancellationToken ct = default);

        /// <summary>Hủy run còn Proposed (hủy tay hoặc để generate lại → version+1).</summary>
        Task CancelRunAsync(Guid runId, CancellationToken ct = default);
    }

    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): distribution run generator.
    /// Toàn bộ số tiền snapshot vào run (không recompute sau) — audit truy ngược qua
    /// FormulaSnapshotJson. Rounding: detail amounts làm tròn VND, chênh lệch dồn vào
    /// share lớn nhất để giữ invariant Σ details + Undistributed = Remainder.
    /// </summary>
    public class CoopDistributionService(
        VanAnDbContext dbContext,
        IDistributionResolutionService resolutionService,
        IPatronageService patronageService,
        ICoopCapitalLedgerService capitalLedger,
        ILogger<CoopDistributionService> logger) : ICoopDistributionService
    {
        public async Task<DistributionRunDto> GenerateProposalAsync(
            Guid htxTenantId, string period, DateTime periodFrom, DateTime periodTo,
            Guid computedByUserId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            await RequireHtxAsync(htxTenantId, ct);

            var resolution = await resolutionService.GetByPeriodAsync(htxTenantId, period, ct)
                ?? throw new InvalidOperationException(
                    $"Không có nghị quyết phân phối Approved cho kỳ '{period}' — nhập + duyệt nghị quyết trước (CE-1.2).");

            // Idempotent: run sống (non-cancelled) cùng resolution → trả lại.
            var alive = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters()
                .Include(r => r.Details)
                .Where(r => r.TenantId == htxVo && r.Period == period
                    && r.Status != CoopDistributionRunStatus.Cancelled)
                .OrderByDescending(r => r.Version)
                .FirstOrDefaultAsync(ct);
            if (alive is not null)
            {
                if (alive.ResolutionId == resolution.Id)
                    return ToDto(alive);
                alive.Cancel(); // resolution thay đổi → supersede
            }

            var maxVersion = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters()
                .Where(r => r.TenantId == htxVo && r.Period == period)
                .Select(r => (int?)r.Version)
                .MaxAsync(ct) ?? 0; // empty → 0 → run đầu = version 1
            var version = maxVersion + 1;

            var config = await resolutionService.GetConfigAsync(htxTenantId, periodTo, ct);
            var warnings = new List<string>();

            var total = resolution.TotalDistributable;
            var fundTrich = Math.Round(total * resolution.FundAllocationPct, 0, MidpointRounding.AwayFromZero);
            var otherTrich = Math.Round(total * resolution.OtherFundPct, 0, MidpointRounding.AwayFromZero);
            var remainder = total - fundTrich - otherTrich;
            var patronagePool = Math.Round(remainder * resolution.PatronagePoolPct, 0, MidpointRounding.AwayFromZero);
            var capitalPool = Math.Round(remainder * resolution.CapitalPoolPct, 0, MidpointRounding.AwayFromZero);
            var undistributed = remainder - patronagePool - capitalPool;

            if (resolution.PatronagePoolPct < config.PatronagePoolMinPct)
                warnings.Add($"Patronage pool {resolution.PatronagePoolPct:P0} < sàn Điều lệ {config.PatronagePoolMinPct:P0} (Đ86.3a).");
            if (undistributed > 0)
                warnings.Add($"{undistributed:N0}đ của phần còn lại chưa được phân bổ (undistributed — pools cộng {resolution.PatronagePoolPct + resolution.CapitalPoolPct:P0}).");

            // ── Patronage pool: WeightedShare từ patronage report (chỉ OfficialMember) ──
            var patronage = await patronageService.ComputeAsync(htxTenantId, periodFrom, periodTo, ct);
            var weightedShares = patronage.Rows.Select(r => (r.MemberId, r.MemberNumber, Share: r.WeightedShare)).ToList();
            var patronageAmounts = SplitPool(patronagePool, weightedShares.Select(w => w.Share).ToList());
            if (weightedShares.Count == 0 && patronagePool > 0)
                warnings.Add($"Patronage pool {patronagePool:N0}đ không có thành viên đủ điều kiện nhận — tiền nằm lại HTX, không chi.");

            // ── Capital pool: V_i/ΣV — Official + LinkedCapital ──
            var capitalMembers = await dbContext.Members
                .IgnoreQueryFilters().AsNoTracking()
                .Where(m => m.TenantId == htxVo
                    && (m.MembershipType == MembershipType.OfficialMember
                        || m.MembershipType == MembershipType.LinkedCapitalMember))
                .Select(m => m.Id)
                .ToListAsync(ct);
            var capitalSet = capitalMembers.ToHashSet();
            var capitalRows = (await capitalLedger.SummarizeAsync(htxTenantId, periodTo, ct))
                .Where(s => capitalSet.Contains(s.MemberId) && s.TotalAmount > 0)
                .Select(s => (s.MemberId, s.MemberNumber, Share: s.TotalAmount))
                .ToList();
            var capitalAmounts = SplitPool(capitalPool, capitalRows.Select(c => c.Share).ToList());
            if (capitalRows.Count == 0 && capitalPool > 0)
                warnings.Add($"Capital pool {capitalPool:N0}đ không có thành viên góp vốn — tiền nằm lại HTX, không chi.");

            var run = CoopDistributionRun.Generate(
                htxVo, period, resolution.Id,
                JsonSerializer.Serialize(new
                {
                    resolution.Id,
                    resolution.Period,
                    periodFrom,
                    periodTo,
                    resolution.FundAllocationPct,
                    resolution.OtherFundPct,
                    resolution.PatronagePoolPct,
                    resolution.CapitalPoolPct,
                    config.UsageWeight,
                    config.LaborWeight,
                    config.PatronagePoolMinPct
                }),
                total, fundTrich, otherTrich, patronagePool, capitalPool, undistributed,
                JsonSerializer.Serialize(warnings), version, computedByUserId);

            // Merge per member: R_i (patronage) + K_i (capital)
            var byMember = new Dictionary<Guid, (string? Number, decimal Weighted, decimal CapitalShare, decimal Patronage, decimal Capital)>();
            for (var i = 0; i < weightedShares.Count; i++)
            {
                var w = weightedShares[i];
                if (patronageAmounts[i] <= 0) continue;
                byMember[w.MemberId] = (w.MemberNumber, w.Share, 0m, patronageAmounts[i], 0m);
            }
            var capitalTotal = capitalRows.Sum(c => c.Share);
            for (var i = 0; i < capitalRows.Count; i++)
            {
                var c = capitalRows[i];
                if (capitalAmounts[i] <= 0) continue;
                var normalizedShare = capitalTotal > 0 ? c.Share / capitalTotal : 0m;
                if (byMember.TryGetValue(c.MemberId, out var existing))
                    byMember[c.MemberId] = (existing.Number, existing.Weighted, normalizedShare, existing.Patronage, capitalAmounts[i]);
                else
                    byMember[c.MemberId] = (c.MemberNumber, 0m, normalizedShare, 0m, capitalAmounts[i]);
            }
            foreach (var kv in byMember)
            {
                run.AddDetail(kv.Key, kv.Value.Number, kv.Value.Weighted, kv.Value.CapitalShare,
                    kv.Value.Patronage, kv.Value.Capital);
            }

            dbContext.CoopDistributionRuns.Add(run);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "Distribution run {RunId} v{Version} generated for HTX {HtxId} period {Period}: " +
                "P={Remainder} patronage={Patronage} capital={Capital} details={Details} warnings={Warns}",
                run.Id, version, htxTenantId, period, remainder, patronagePool, capitalPool,
                run.Details.Count, warnings.Count);

            return ToDto(run);
        }

        public async Task<IReadOnlyList<DistributionRunDto>> ListRunsAsync(
            Guid htxTenantId, string? period, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var query = dbContext.CoopDistributionRuns
                .IgnoreQueryFilters().AsNoTracking()
                .Include(r => r.Details)
                .Where(r => r.TenantId == htxVo);
            if (!string.IsNullOrWhiteSpace(period))
                query = query.Where(r => r.Period == period);

            var runs = await query.OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
            return runs.Select(ToDto).ToList();
        }

        public async Task<DistributionRunDto?> GetRunAsync(Guid runId, CancellationToken ct = default)
        {
            var run = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters().AsNoTracking()
                .Include(r => r.Details)
                .FirstOrDefaultAsync(r => r.Id == runId, ct);
            return run is null ? null : ToDto(run);
        }

        public async Task CancelRunAsync(Guid runId, CancellationToken ct = default)
        {
            var run = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.Id == runId, ct)
                ?? throw new InvalidOperationException($"Distribution run {runId} not found.");
            run.Cancel();
            await dbContext.SaveChangesAsync(ct);
        }

        /// <summary>Chia pool theo shares (tự normalize) — làm tròn VND, lệch dồn share lớn nhất.</summary>
        private static List<decimal> SplitPool(decimal pool, List<decimal> shares)
        {
            var total = shares.Sum();
            if (total <= 0 || pool <= 0 || shares.Count == 0)
                return shares.Select(_ => 0m).ToList();
            var amounts = shares
                .Select(s => Math.Round(pool * s / total, 0, MidpointRounding.AwayFromZero))
                .ToList();
            var diff = Math.Round(pool, 0, MidpointRounding.AwayFromZero) - amounts.Sum();
            if (diff != 0)
            {
                var idx = amounts.IndexOf(amounts.Max());
                amounts[idx] += diff;
            }
            return amounts;
        }

        private static DistributionRunDto ToDto(CoopDistributionRun run)
        {
            var warnings = JsonSerializer.Deserialize<List<string>>(run.WarningsJson) ?? new List<string>();
            return new DistributionRunDto(
                run.Id, run.ResolutionId, run.Period, run.Status.ToString(), run.Version,
                run.TotalDistributable, run.FundTrich, run.OtherTrich, run.Remainder,
                run.PatronagePool, run.CapitalPool, run.Undistributed,
                warnings, run.ComputedAt, run.ComputedByUserId,
                run.Details.Select(d => new DistributionDetailDto(
                    d.Id, d.MemberId, d.MemberNumber, d.WeightedShare, d.CapitalShare,
                    d.PatronageAmount, d.CapitalAmount, d.TotalAmount)).ToList());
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
