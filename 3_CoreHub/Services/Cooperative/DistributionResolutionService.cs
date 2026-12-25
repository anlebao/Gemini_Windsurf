using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>Implementation — xem <see cref="IDistributionResolutionService"/> cho contract.</summary>
    public class DistributionResolutionService(
        VanAnDbContext dbContext,
        ILogger<DistributionResolutionService> logger,
        // UC-POR-04 (CE-2.3): notify members khi NQ phân phối được duyệt — optional
        // (test seed không bắt buộc; DI inject khi chạy thật). Notify non-fatal.
        INotificationCenterService? notificationCenter = null) : IDistributionResolutionService
    {
        // Ngưỡng luật mặc định (dùng khi config không có/cho checks bắt buộc của luật).
        private const decimal LegalQuorumMinPct = 0.50m;    // Đ59.7 Đại hội lần 1 ≥50% TV chính thức
        private const decimal LegalApprovalMinPct = 0.50m;  // Đ61.3 phải >50% phiếu

        public async Task<DistributionResolutionDto> CreateDraftAsync(
            Guid htxTenantId, string period, decimal totalDistributable,
            decimal fundAllocationPct, decimal otherFundPct,
            decimal patronagePoolPct, decimal capitalPoolPct,
            string? resolutionRef, DateTime effectiveDate,
            decimal? quorumPct, decimal? approvalPct, string? minutesRef,
            Guid enteredByUserId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var isHtx = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(p => p.TenantId == htxVo, ct);
            if (!isHtx)
                throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");
            ArgumentException.ThrowIfNullOrWhiteSpace(period);
            var normalizedPeriod = period.Trim();

            // Idempotent per (HTX, Period): còn Draft → trả draft hiện có (không duplicate).
            var existingDraft = await dbContext.DistributionResolutions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.TenantId == htxVo && r.Period == normalizedPeriod
                    && r.Status == DistributionResolutionStatus.Draft)
                .OrderByDescending(r => r.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (existingDraft is not null)
            {
                logger.LogInformation(
                    "DistributionResolution draft {Id} for {Period} already exists — idempotent return",
                    existingDraft.Id, normalizedPeriod);
                return ToDto(existingDraft);
            }

            var resolution = DistributionResolution.CreateDraft(
                htxVo, normalizedPeriod, totalDistributable, fundAllocationPct, otherFundPct,
                patronagePoolPct, capitalPoolPct, resolutionRef, effectiveDate,
                quorumPct, approvalPct, minutesRef, enteredByUserId);

            dbContext.DistributionResolutions.Add(resolution);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "DistributionResolution {Id} draft created: HTX {HtxId} period {Period} total {Total} by {UserId}",
                resolution.Id, htxTenantId, normalizedPeriod, totalDistributable, enteredByUserId);
            return ToDto(resolution);
        }

        public async Task DeleteDraftAsync(Guid resolutionId, Guid deletedByUserId, CancellationToken ct = default)
        {
            var r = await dbContext.DistributionResolutions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == resolutionId, ct)
                ?? throw new KeyNotFoundException($"Resolution {resolutionId} not found.");
            if (r.Status != DistributionResolutionStatus.Draft)
                throw new InvalidOperationException(
                    $"Chỉ xóa được nghị quyết NHÁP — resolution {resolutionId} đã {r.Status} (Approved/Rejected bất biến theo CE-3).");
            dbContext.DistributionResolutions.Remove(r);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "DistributionResolution draft {Id} (HTX {Htx}, kỳ {Period}) deleted by {UserId}",
                resolutionId, r.TenantId.Value, r.Period, deletedByUserId);
        }

        public async Task<ResolutionValidationResult> ValidateAsync(Guid resolutionId, CancellationToken ct = default)
        {
            var r = await dbContext.DistributionResolutions
                .IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == resolutionId, ct)
                ?? throw new KeyNotFoundException($"Resolution {resolutionId} not found.");

            var config = await GetConfigAsync(r.TenantId.Value, r.EffectiveDate, ct);
            var warnings = new List<string>();

            // Đ86.3a: pool patronage ≥ PatronagePoolMinPct (mặc định 51% sàn luật).
            var patronagePoolOk = r.PatronagePoolPct >= config.PatronagePoolMinPct;
            if (!patronagePoolOk)
                warnings.Add($"Đ86.3a: pool patronage {r.PatronagePoolPct:P0} < ngưỡng {config.PatronagePoolMinPct:P0} phần nội bộ còn lại (Điều lệ/luật sàn 51%).");

            // Đ59.7 quorum + Đ61.3 phiếu — chỉ warn khi field được nhập (không nhập = thiếu evidence, warn riêng).
            var quorumOk = r.QuorumPct is null || r.QuorumPct >= LegalQuorumMinPct;
            if (r.QuorumPct is not null && r.QuorumPct < LegalQuorumMinPct)
                warnings.Add($"Đ59.7: quorum {r.QuorumPct:P0} < 50% thành viên chính thức — nghị quyết có thể vô hiệu.");
            var approvalOk = r.ApprovalPct is null || r.ApprovalPct > LegalApprovalMinPct;
            if (r.ApprovalPct is not null && r.ApprovalPct <= LegalApprovalMinPct)
                warnings.Add($"Đ61.3: tỷ lệ tán thành {r.ApprovalPct:P0} không >50% phiếu tham dự — nghị quyết chưa đủ điều kiện thông qua.");

            // Pools phải cộng = 100% phần còn lại.
            var poolsSumOk = Math.Abs(r.PatronagePoolPct + r.CapitalPoolPct - 1m) < 0.0001m;
            if (!poolsSumOk)
                warnings.Add($"PatronagePoolPct + CapitalPoolPct = {(r.PatronagePoolPct + r.CapitalPoolPct):P0} ≠ 100% phần còn lại.");

            // Điều lệ: trích quỹ từ nguồn ngoại tối thiểu FundMinPctExternal — fund+other phải ≥ sàn
            // (áp dụng khi resolution phân phối nguồn ngoại; warn-not-block).
            var fundTotal = r.FundAllocationPct + r.OtherFundPct;
            if (fundTotal < config.FundMinPctExternal)
                // QC #222.3: sàn này là sàn trích quỹ nguồn NGOẠI (FundMinPctExternal) — resolution
                // không ghi composition nội/ngoại nên không phân biệt được; cảnh báo phải nói rõ
                // ngữ cảnh áp dụng để operator tự đánh giá (warn-not-block vốn đã đúng thiết kế).
                warnings.Add($"Đ84/Điều lệ: trích quỹ {fundTotal:P0} < sàn {config.FundMinPctExternal:P0}. " +
                    "Lưu ý: sàn này áp cho thặng dư từ giao dịch NGOẠI — nếu kỳ này phân phối thuần thặng dư nội bộ, " +
                    "operator đánh giá theo Điều lệ HTX; validation không tự phân biệt nguồn thặng dư.");

            // Đ61.6 + evidence: thiếu ref → warn.
            if (r.ResolutionRef is null)
                warnings.Add("Thiếu số nghị quyết Đại hội (ResolutionRef) — evidence bắt buộc cho hồ sơ.");
            if (r.MinutesRef is null)
                warnings.Add("Đ61.6: thiếu tham chiếu biên bản kiểm phiếu (MinutesRef) — biên bản phải lưu trữ.");
            if (r.QuorumPct is null)
                warnings.Add("Chưa nhập QuorumPct — nên có để chứng minh quorum Đ59.7.");
            if (r.ApprovalPct is null)
                warnings.Add("Chưa nhập ApprovalPct — nên có để chứng minh tỷ lệ phiếu Đ61.3.");

            return new ResolutionValidationResult(patronagePoolOk, quorumOk, approvalOk, poolsSumOk, warnings);
        }

        public async Task<ResolutionMutationResult> ApproveAsync(Guid resolutionId, Guid approvedByUserId, CancellationToken ct = default)
        {
            var r = await dbContext.DistributionResolutions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == resolutionId, ct)
                ?? throw new KeyNotFoundException($"Resolution {resolutionId} not found.");

            // Q2: unique Approved per (HTX, Period) — đã có Approved khác cùng kỳ = block.
            var approvedOverlap = await dbContext.DistributionResolutions
                .IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(x => x.TenantId == r.TenantId && x.Period == r.Period
                    && x.Id != r.Id && x.Status == DistributionResolutionStatus.Approved, ct);
            if (approvedOverlap)
                throw new InvalidOperationException(
                    $"Period '{r.Period}' already has an approved resolution — sửa = draft mới sau khi thu hồi (không cho 2 approved cùng kỳ).");

            var warnings = new List<string>();
            // Q3: maker=checker → warn (HTX nhỏ 1 người làm); roster ≥2 thì khuyến nghị tách vai.
            if (r.EnteredByUserId == approvedByUserId)
                warnings.Add("maker=checker: người nhập và người duyệt cùng một user (EnteredBy=ApprovedBy) — nên tách vai khi có thể (kiểm soát nội bộ).");

            var validation = await ValidateAsync(resolutionId, ct);
            warnings.AddRange(validation.Warnings);

            r.Approve(approvedByUserId);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "DistributionResolution {Id} approved by {UserId} (warnings: {WarnCount})",
                resolutionId, approvedByUserId, warnings.Count);

            // UC-POR-04: notify official members (có customer link) — "điểm đóng góp kỳ đã cập nhật".
            if (notificationCenter is not null)
            {
                try
                {
                    var customerIds = await dbContext.Members
                        .IgnoreQueryFilters().AsNoTracking()
                        .Where(m => m.TenantId == r.TenantId
                            && m.MembershipType == MembershipType.OfficialMember
                            && m.MemberCustomerId != null)
                        .Select(m => m.MemberCustomerId!.Value)
                        .ToListAsync(ct);
                    foreach (var customerId in customerIds)
                    {
                        await notificationCenter.CreateForCustomerAsync(
                            customerId,
                            NotificationCategory.System,
                            $"Nghị quyết phân phối {r.Period} đã được phê duyệt",
                            $"Điểm đóng góp và quyền lợi minh họa kỳ {r.Period} đã cập nhật trên trang Quyền lợi HTX.",
                            actionUrl: "/coop/statement",
                            referenceType: "DistributionResolution",
                            referenceId: r.Id,
                            ct: CancellationToken.None);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Notify members for resolution {Id} failed (non-fatal)", resolutionId);
                }
            }

            return new ResolutionMutationResult(ToDto(r), warnings);
        }

        public async Task<DistributionResolutionDto?> GetByPeriodAsync(
            Guid htxTenantId, string period, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var r = await dbContext.DistributionResolutions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.TenantId == htxVo && x.Period == period.Trim()
                    && x.Status == DistributionResolutionStatus.Approved)
                .OrderByDescending(x => x.ApprovedAt)
                .FirstOrDefaultAsync(ct);
            return r is null ? null : ToDto(r);
        }

        public async Task<IReadOnlyList<DistributionResolutionDto>> ListAsync(Guid htxTenantId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var rows = await dbContext.DistributionResolutions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.TenantId == htxVo)
                .OrderByDescending(x => x.Period)
                .ThenByDescending(x => x.CreatedAt)
                .ToListAsync(ct);
            return rows.Select(ToDto).ToList();
        }

        // ── Config versioned per Điều lệ ──

        public async Task<CoopDistributionConfigDto> GetConfigAsync(
            Guid htxTenantId, DateTime? asOf = null, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var cutoff = asOf ?? DateTime.UtcNow;
            var cfg = await dbContext.HtxDistributionConfigs
                .IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TenantId == htxVo && c.EffectiveFrom <= cutoff)
                .OrderByDescending(c => c.EffectiveFrom)
                .FirstOrDefaultAsync(ct);

            if (cfg is null)
                // Defaults (Đ86.3a 0.51 · Đ84 0.05 · BOM 70/30) — chưa tùy biến Điều lệ.
                return new CoopDistributionConfigDto(0.51m, 0.05m, 0.7m, 0.3m, null, IsCustom: false);

            return new CoopDistributionConfigDto(
                cfg.PatronagePoolMinPct, cfg.FundMinPctExternal,
                cfg.UsageWeight, cfg.LaborWeight, cfg.EffectiveFrom, IsCustom: true);
        }

        public async Task<CoopDistributionConfigDto> SaveConfigAsync(
            Guid htxTenantId, decimal patronagePoolMinPct, decimal fundMinPctExternal,
            decimal usageWeight, decimal laborWeight, DateTime effectiveFrom,
            Guid enteredByUserId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var isHtx = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(p => p.TenantId == htxVo, ct);
            if (!isHtx)
                throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");

            var cfg = HtxDistributionConfig.Create(
                htxVo, patronagePoolMinPct, fundMinPctExternal,
                usageWeight, laborWeight, effectiveFrom, enteredByUserId);
            dbContext.HtxDistributionConfigs.Add(cfg);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "HtxDistributionConfig saved for HTX {HtxId} effective {Effective} by {UserId}",
                htxTenantId, effectiveFrom, enteredByUserId);
            return new CoopDistributionConfigDto(
                cfg.PatronagePoolMinPct, cfg.FundMinPctExternal,
                cfg.UsageWeight, cfg.LaborWeight, cfg.EffectiveFrom, IsCustom: true);
        }

        private static DistributionResolutionDto ToDto(DistributionResolution r) => new(
            r.Id, r.Period, r.TotalDistributable,
            r.FundAllocationPct, r.OtherFundPct, r.PatronagePoolPct, r.CapitalPoolPct,
            r.ResolutionRef, r.EffectiveDate, r.QuorumPct, r.ApprovalPct, r.MinutesRef,
            r.Status.ToString(), r.EnteredByUserId, r.ApprovedByUserId, r.ApprovedAt, r.CreatedAt);
    }
}
