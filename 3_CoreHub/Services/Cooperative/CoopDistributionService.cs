using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    public sealed record DistributionDetailDto(
        Guid Id, Guid MemberId, string? MemberNumber,
        decimal WeightedShare, decimal CapitalShare,
        decimal PatronageAmount, decimal CapitalAmount, decimal TotalAmount,
        decimal WithheldAmount, decimal NetAmount);

    public sealed record DistributionRunDto(
        Guid Id, Guid ResolutionId, string Period, string Status, int Version,
        decimal TotalDistributable, decimal FundTrich, decimal OtherTrich, decimal Remainder,
        decimal PatronagePool, decimal CapitalPool, decimal Undistributed,
        IReadOnlyList<string> Warnings, DateTime ComputedAt, Guid ComputedByUserId,
        Guid? ApprovedByUserId, DateTime? ApprovedAt,
        Guid? PaidByUserId, DateTime? PaidAt,
        string? PayoutVoucherNumber, Guid? PayoutJournalEntryId,
        IReadOnlyList<DistributionDetailDto> Details);

    /// <summary>Kết quả tạo phiếu chi phân phối (CE-3.2).</summary>
    public sealed record PayoutVoucherDto(Guid JournalEntryId, string? VoucherNumber, int LineCount);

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

        /// <summary>
        /// CE-3.2: checker duyệt proposal — maker≠checker (domain guard).
        /// Đồng thời snapshot TNCN withholding per detail (A1 config + rules).
        /// </summary>
        Task<DistributionRunDto> ApproveRunAsync(Guid runId, Guid approvedByUserId, CancellationToken ct = default);

        /// <summary>
        /// CE-3.2: tạo phiếu chi PC trên JournalEntry PG — chỉ Approved, idempotent.
        /// Nợ 421 = Σgross · Có 111 = Σnet · Có 3335 = Σwithheld (khi >0).
        /// </summary>
        Task<PayoutVoucherDto> CreatePayoutVoucherAsync(Guid runId, Guid createdByUserId, CancellationToken ct = default);

        /// <summary>CE-3.2: đánh dấu đã chi ngoài hệ thống — chỉ Approved + voucher đã tạo.</summary>
        Task<DistributionRunDto> MarkPaidAsync(Guid runId, Guid paidByUserId, CancellationToken ct = default);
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
        ILogger<CoopDistributionService> logger,
        ITncnWithholdingService? tncnWithholding = null,
        IVoucherNumberService? voucherNumbers = null,
        IHtxFundService? fundService = null) : ICoopDistributionService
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
                // CE-3.2: run đã cam kết tiền (Approved/Paid) — không được supersede.
                if (alive.Status is CoopDistributionRunStatus.Approved or CoopDistributionRunStatus.Paid)
                    throw new InvalidOperationException(
                        $"Run v{alive.Version} kỳ '{period}' đã {alive.Status} — không được sinh lại (đã cam kết chi trả). Hủy nghị quyết/xử lý thủ công.");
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

        // ══════════════ CE-3.2: approve → voucher → paid ══════════════

        public async Task<DistributionRunDto> ApproveRunAsync(
            Guid runId, Guid approvedByUserId, CancellationToken ct = default)
        {
            var run = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters()
                .Include(r => r.Details)
                .FirstOrDefaultAsync(r => r.Id == runId, ct)
                ?? throw new InvalidOperationException($"Distribution run {runId} not found.");

            run.Approve(approvedByUserId); // domain guard: Proposed + maker≠checker

            // Snapshot TNCN withholding per detail (A1 rules — TT 111/2013):
            // member → MemberCustomerId → ComputeAsync; member không customer →
            // coi như cá nhân không MST (khấu trừ nếu config bật + gross ≥ threshold).
            if (tncnWithholding is not null)
            {
                var htxTenantId = run.TenantId.Value;
                var memberIds = run.Details.Select(d => d.MemberId).Distinct().ToList();
                var memberCustomers = await dbContext.Members
                    .IgnoreQueryFilters().AsNoTracking()
                    .Where(m => memberIds.Contains(m.Id))
                    .Select(m => new { m.Id, m.MemberCustomerId })
                    .ToListAsync(ct);
                var customerByMember = memberCustomers.ToDictionary(x => x.Id, x => x.MemberCustomerId);

                TncnWithholdingConfig? config = null;
                foreach (var detail in run.Details)
                {
                    decimal withheld;
                    if (customerByMember.TryGetValue(detail.MemberId, out var custId) && custId is not null)
                    {
                        var comp = await tncnWithholding.ComputeAsync(
                            custId.Value, detail.TotalAmount, htxTenantId, ct);
                        withheld = comp.Withheld;
                    }
                    else
                    {
                        // Không có customer → cá nhân không MST — áp dụng theo config tenant
                        config ??= await tncnWithholding.GetConfigAsync(htxTenantId, ct);
                        withheld = config.Enabled && detail.TotalAmount >= config.Threshold
                            ? Math.Round(detail.TotalAmount * config.Rate, 0, MidpointRounding.AwayFromZero)
                            : 0m;
                    }
                    if (withheld > 0)
                        detail.ApplyWithholding(withheld);
                }
            }

            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "Distribution run {RunId} approved by {Approver} — {Details} details, withheld total={Withheld}",
                runId, approvedByUserId, run.Details.Count, run.Details.Sum(d => d.WithheldAmount));
            return ToDto(run);
        }

        public async Task<PayoutVoucherDto> CreatePayoutVoucherAsync(
            Guid runId, Guid createdByUserId, CancellationToken ct = default)
        {
            var run = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters()
                .Include(r => r.Details)
                .FirstOrDefaultAsync(r => r.Id == runId, ct)
                ?? throw new InvalidOperationException($"Distribution run {runId} not found.");

            // Idempotent — voucher đã gắn → trả lại
            if (run.PayoutJournalEntryId is not null)
                return new PayoutVoucherDto(run.PayoutJournalEntryId.Value, run.PayoutVoucherNumber, 0);

            if (run.Status != CoopDistributionRunStatus.Approved)
                throw new InvalidOperationException(
                    $"Chỉ tạo phiếu chi cho run đã duyệt (hiện {run.Status}) — approve trước.");

            var htxVo = run.TenantId;
            var gross = run.Details.Sum(d => d.TotalAmount);
            var net = run.Details.Sum(d => d.NetAmount);
            var withheld = run.Details.Sum(d => d.WithheldAmount);

            var je = new JournalEntry(
                htxVo,
                DateTime.UtcNow,
                $"Chi phân phối HTX kỳ {run.Period} — run v{run.Version} (NQ {run.ResolutionId})",
                "CoopDistributionPayout",
                run.Id,
                postingPurpose: AccountingPostingPurposes.Other);
            // Nợ 421 (LN phân phối) = Σ gross · Có 111 (tiền) = Σ net · Có 3335 (TNCN phải nộp) = Σ withheld
            je.AddLine("421", gross, 0m, $"Phân phối kỳ {run.Period} — {run.Details.Count} thành viên");
            je.AddLine("111", 0m, net, "Chi thực nhận cho thành viên (bank thủ công)");
            if (withheld > 0)
                je.AddLine("3335", 0m, withheld, "Thuế TNCN khấu trừ tại nguồn (TT 111/2013)");
            je.EnsureBalanced();

            string? voucherNumber = null;
            if (voucherNumbers is not null)
            {
                try
                {
                    voucherNumber = await voucherNumbers.NextNumberAsync(
                        htxVo, VoucherNumberService.TypePayment, DateTime.UtcNow.Year, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Voucher numbering failed (PC, tenant {TenantId}) — JE vẫn ghi sổ", htxVo.Value);
                }
            }

            dbContext.JournalEntries.Add(je);
            run.SetPayoutVoucher(je.Id, voucherNumber);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "Payout voucher {Voucher} JE {JeId} created for run {RunId}: gross={Gross} net={Net} withheld={Withheld}",
                voucherNumber, je.Id, runId, gross, net, withheld);
            return new PayoutVoucherDto(je.Id, voucherNumber, je.Lines.Count);
        }

        public async Task<DistributionRunDto> MarkPaidAsync(
            Guid runId, Guid paidByUserId, CancellationToken ct = default)
        {
            var run = await dbContext.CoopDistributionRuns
                .IgnoreQueryFilters()
                .Include(r => r.Details)
                .FirstOrDefaultAsync(r => r.Id == runId, ct)
                ?? throw new InvalidOperationException($"Distribution run {runId} not found.");
            run.MarkPaid(paidByUserId); // domain guard: Approved + voucher

            // QC #222.1 (2026-12-25): trích quỹ chung của run phải tự phản ánh vào sổ quỹ —
            // trước đây operator phải ghi TAY (guide 7.3 step 7), quên là sổ quỹ sai + member
            // statement thiếu quỹ. RecordEntryAsync idempotent per (fund, period, source, amount,
            // docRef) nên retry/re-entry an toàn. Cùng DbContext → 1 SaveChanges bên trong persist
            // cả run lẫn entry (nhất quán). Source InternalIncomeTrich: thặng dư phân phối gộp
            // cả nguồn nội/ngoại — phân tách nguồn cần composition trong resolution (future).
            if (run.FundTrich > 0 && fundService is not null)
            {
                var resolution = await resolutionService.GetByPeriodAsync(run.TenantId.Value, run.Period, ct);
                var docRef = resolution?.ResolutionRef ?? resolution?.Id.ToString() ?? run.PayoutVoucherNumber;
                await fundService.RecordEntryAsync(
                    run.TenantId.Value, run.Period,
                    FundEntrySource.InternalIncomeTrich, run.FundTrich,
                    $"Trích quỹ chung tự động theo nghị quyết phân phối kỳ {run.Period} (run v{run.Version}, phiếu chi {run.PayoutVoucherNumber})",
                    docRef, paidByUserId, ct);
                logger.LogInformation("Fund entry auto-posted for run {RunId}: {Amount} kỳ {Period} (docRef {DocRef})",
                    runId, run.FundTrich, run.Period, docRef);
            }

            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Distribution run {RunId} marked paid by {User} — voucher {Voucher}",
                runId, paidByUserId, run.PayoutVoucherNumber);
            return ToDto(run);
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
                run.ApprovedByUserId, run.ApprovedAt,
                run.PaidByUserId, run.PaidAt,
                run.PayoutVoucherNumber, run.PayoutJournalEntryId,
                run.Details.Select(d => new DistributionDetailDto(
                    d.Id, d.MemberId, d.MemberNumber, d.WeightedShare, d.CapitalShare,
                    d.PatronageAmount, d.CapitalAmount, d.TotalAmount,
                    d.WithheldAmount, d.NetAmount)).ToList());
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
