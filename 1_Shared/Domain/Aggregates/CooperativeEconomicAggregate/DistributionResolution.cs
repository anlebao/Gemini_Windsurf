using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.2 (2026-12-08): Nghị quyết phân phối sau Đại hội.
    /// Đây là ĐẦU VÀO CON NGƯỜI duy nhất của chuỗi phân phối — software tính/ghi, Đại hội quyết.
    /// Luật HTX 2023: Đ59.7 quorum · Đ61.3 &gt;50% phiếu · Đ61.6 biên bản kiểm phiếu ·
    /// Đ86.2 quỹ khác · Đ86.3a pool patronage ≥51% (validate warn-not-block ở service).
    ///
    /// Invariant: Approved là input bất biến cho CE-3 — không mutator cho fields phân phối;
    /// sửa = draft mới + approve lại. Period là string tự do ("2026-Q4", "2026-12", "2026")
    /// do HTX đặt theo kỳ quyết toán của mình.
    /// </summary>
    public class DistributionResolution : BaseEntity
    {
        /// <summary>Kỳ phân phối (VD "2026-Q4") — unique Approved per (TenantId, Period) ở service.</summary>
        public string Period { get; private set; } = string.Empty;

        /// <summary>Tổng số dư phân phối (VNĐ) — do HTX nhập theo BCTC/quyết toán.</summary>
        public decimal TotalDistributable { get; private set; }

        /// <summary>% trích quỹ chung theo Điều lệ (Đ84/Đ86.1) — fraction [0,1].</summary>
        public decimal FundAllocationPct { get; private set; }

        /// <summary>% trích quỹ khác do Đại hội quyết (Đ86.2) — fraction [0,1], 0 nếu không có.</summary>
        public decimal OtherFundPct { get; private set; }

        /// <summary>% phần còn lại chia theo đóng góp/sử dụng (patronage) — fraction [0,1].</summary>
        public decimal PatronagePoolPct { get; private set; }

        /// <summary>% phần còn lại chia theo vốn góp — fraction [0,1].</summary>
        public decimal CapitalPoolPct { get; private set; }

        /// <summary>Số/ký hiệu nghị quyết Đại hội.</summary>
        public string? ResolutionRef { get; private set; }

        public DateTime EffectiveDate { get; private set; }

        // ── Evidence (Đ59.7/Đ61.3/Đ61.6 — optional nhưng warn khi thiếu/dưới ngưỡng) ──
        /// <summary>Tỷ lệ quorum phiên Đại hội (fraction) — Đ59.7 lần 1 ≥50%.</summary>
        public decimal? QuorumPct { get; private set; }

        /// <summary>Tỷ lệ phiếu tán thành (fraction) — Đ61.3 &gt;50% mới thông qua.</summary>
        public decimal? ApprovalPct { get; private set; }

        /// <summary>Tham chiếu biên bản kiểm phiếu (Đ61.6).</summary>
        public string? MinutesRef { get; private set; }

        // ── Lifecycle + audit ──
        public DistributionResolutionStatus Status { get; private set; } = DistributionResolutionStatus.Draft;
        public Guid EnteredByUserId { get; private set; }
        public Guid? ApprovedByUserId { get; private set; }
        public DateTime? ApprovedAt { get; private set; }

        // EF Core requires parameterless constructor
        private DistributionResolution() { }

        /// <summary>
        /// Tạo draft nghị quyết. Guard cấu trúc: period bắt buộc, mọi pct ∈ [0,1],
        /// TotalDistributable ≥ 0, EffectiveDate hợp lệ. Validate pháp lý (≥51%, quorum…)
        /// = warn-not-block ở service layer (ValidateAsync) — KHÔNG guard ở đây.
        /// </summary>
        public static DistributionResolution CreateDraft(
            TenantId htxTenantId,
            string period,
            decimal totalDistributable,
            decimal fundAllocationPct,
            decimal otherFundPct,
            decimal patronagePoolPct,
            decimal capitalPoolPct,
            string? resolutionRef,
            DateTime effectiveDate,
            decimal? quorumPct,
            decimal? approvalPct,
            string? minutesRef,
            Guid enteredByUserId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(period);
            if (totalDistributable < 0)
                throw new ArgumentException("TotalDistributable cannot be negative.", nameof(totalDistributable));
            if (effectiveDate == default)
                throw new ArgumentException("EffectiveDate is required.", nameof(effectiveDate));
            if (enteredByUserId == Guid.Empty)
                throw new ArgumentException("EnteredByUserId cannot be empty.", nameof(enteredByUserId));
            foreach (var (pct, name) in new (decimal, string)[]
            {
                (fundAllocationPct, nameof(fundAllocationPct)),
                (otherFundPct, nameof(otherFundPct)),
                (patronagePoolPct, nameof(patronagePoolPct)),
                (capitalPoolPct, nameof(capitalPoolPct)),
            })
            {
                if (pct < 0 || pct > 1)
                    throw new ArgumentException($"{name} must be a fraction in [0,1] (got {pct}).", name);
            }
            if (quorumPct is < 0 or > 1)
                throw new ArgumentException("QuorumPct must be a fraction in [0,1].", nameof(quorumPct));
            if (approvalPct is < 0 or > 1)
                throw new ArgumentException("ApprovalPct must be a fraction in [0,1].", nameof(approvalPct));

            var resolution = new DistributionResolution
            {
                Period = period.Trim(),
                TotalDistributable = totalDistributable,
                FundAllocationPct = fundAllocationPct,
                OtherFundPct = otherFundPct,
                PatronagePoolPct = patronagePoolPct,
                CapitalPoolPct = capitalPoolPct,
                ResolutionRef = string.IsNullOrWhiteSpace(resolutionRef) ? null : resolutionRef.Trim(),
                EffectiveDate = effectiveDate,
                QuorumPct = quorumPct,
                ApprovalPct = approvalPct,
                MinutesRef = string.IsNullOrWhiteSpace(minutesRef) ? null : minutesRef.Trim(),
                Status = DistributionResolutionStatus.Draft,
                EnteredByUserId = enteredByUserId
            };
            resolution.SetTenantId(htxTenantId);
            return resolution;
        }

        /// <summary>Draft → Approved. Service kiểm maker≠checker + unique-approved-per-period trước khi gọi.</summary>
        public void Approve(Guid approvedByUserId)
        {
            if (approvedByUserId == Guid.Empty)
                throw new ArgumentException("ApprovedByUserId cannot be empty.", nameof(approvedByUserId));
            if (Status != DistributionResolutionStatus.Draft)
                throw new InvalidOperationException($"Cannot approve resolution in status {Status}.");
            Status = DistributionResolutionStatus.Approved;
            ApprovedByUserId = approvedByUserId;
            ApprovedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>Approved → Applied (CE-3 đánh dấu khi đưa vào distribution run).</summary>
        public void MarkApplied()
        {
            if (Status != DistributionResolutionStatus.Approved)
                throw new InvalidOperationException($"Cannot mark applied from status {Status}.");
            Status = DistributionResolutionStatus.Applied;
            UpdateAudit();
        }
    }
}
