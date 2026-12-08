using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): 1 lần chạy phân phối (phương án).
    /// Sinh từ Approved <see cref="DistributionResolution"/> + patronage + capital ledger.
    /// Proposed = chỉ là proposal, CHƯA chi tiền — approve/voucher/paid thuộc CE-3.2.
    /// Re-run: generate lại sau cancel → Version+1, run cũ giữ lại cho audit.
    /// FormulaSnapshot/WarningsJson lưu JSON — truy ngược công thức tại thời điểm sinh.
    /// </summary>
    public class CoopDistributionRun : BaseEntity
    {
        /// <summary>Kỳ phân phối — khớp <see cref="DistributionResolution.Period"/>.</summary>
        public string Period { get; private set; } = string.Empty;

        /// <summary>Resolution nguồn (Approved) — input bất biến của run.</summary>
        public Guid ResolutionId { get; private set; }

        public CoopDistributionRunStatus Status { get; private set; }

        /// <summary>Version của run cho (tenant, period) — re-run tăng dần.</summary>
        public int Version { get; private set; }

        // ── Snapshot số liệu tại thời điểm sinh ──
        public decimal TotalDistributable { get; private set; }
        /// <summary>Trích quỹ chung = Total × FundAllocationPct.</summary>
        public decimal FundTrich { get; private set; }
        /// <summary>Trích quỹ khác = Total × OtherFundPct.</summary>
        public decimal OtherTrich { get; private set; }
        /// <summary>Phần còn lại sau trích quỹ: P = Total − Fund − Other.</summary>
        public decimal Remainder { get; private set; }
        /// <summary>Pool chia theo đóng góp = P × PatronagePoolPct.</summary>
        public decimal PatronagePool { get; private set; }
        /// <summary>Pool chia theo vốn = P × CapitalPoolPct.</summary>
        public decimal CapitalPool { get; private set; }
        /// <summary>Phần P không được phân bổ (khi PatronagePct + CapitalPct &lt; 1).</summary>
        public decimal Undistributed { get; private set; }

        /// <summary>JSON snapshot inputs: resolution pct, config weights, period range.</summary>
        public string FormulaSnapshotJson { get; private set; } = string.Empty;
        /// <summary>JSON array string — cảnh báo pháp lý/dữ liệu lúc generate.</summary>
        public string WarningsJson { get; private set; } = "[]";

        public Guid ComputedByUserId { get; private set; }
        public DateTime ComputedAt { get; private set; }

        // ── CE-3.2: approval + voucher + paid ──
        /// <summary>Checker duyệt — bắt buộc khác ComputedByUserId (maker≠checker, 4-eyes).</summary>
        public Guid? ApprovedByUserId { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public Guid? PaidByUserId { get; private set; }
        public DateTime? PaidAt { get; private set; }
        /// <summary>Số phiếu chi PC-YYYY-NNNNN (nullable trước khi tạo voucher).</summary>
        public string? PayoutVoucherNumber { get; private set; }
        /// <summary>JournalEntry.Id của phiếu chi phân phối trên PG.</summary>
        public Guid? PayoutJournalEntryId { get; private set; }

        private readonly List<CoopDistributionDetail> details = new();
        public IReadOnlyCollection<CoopDistributionDetail> Details => details.AsReadOnly();

        // EF Core requires parameterless constructor
        private CoopDistributionRun() { }

        /// <summary>
        /// Sinh run mới (status Proposed). Service tính sẵn pools + snapshot + warnings —
        /// entity chỉ guard cấu trúc (resolution/computedBy/period, amount ≥ 0, version ≥ 1).
        /// </summary>
        public static CoopDistributionRun Generate(
            TenantId htxTenantId,
            string period,
            Guid resolutionId,
            string formulaSnapshotJson,
            decimal totalDistributable,
            decimal fundTrich,
            decimal otherTrich,
            decimal patronagePool,
            decimal capitalPool,
            decimal undistributed,
            string warningsJson,
            int version,
            Guid computedByUserId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(period);
            if (resolutionId == Guid.Empty)
                throw new ArgumentException("ResolutionId cannot be empty.", nameof(resolutionId));
            if (computedByUserId == Guid.Empty)
                throw new ArgumentException("ComputedByUserId cannot be empty.", nameof(computedByUserId));
            if (version < 1)
                throw new ArgumentException("Version must be >= 1.", nameof(version));
            foreach (var (amount, name) in new (decimal, string)[]
            {
                (totalDistributable, nameof(totalDistributable)),
                (fundTrich, nameof(fundTrich)),
                (otherTrich, nameof(otherTrich)),
                (patronagePool, nameof(patronagePool)),
                (capitalPool, nameof(capitalPool)),
                (undistributed, nameof(undistributed)),
            })
            {
                if (amount < 0)
                    throw new ArgumentException($"{name} cannot be negative.", name);
            }

            var run = new CoopDistributionRun
            {
                Period = period.Trim(),
                ResolutionId = resolutionId,
                Status = CoopDistributionRunStatus.Proposed,
                Version = version,
                TotalDistributable = totalDistributable,
                FundTrich = fundTrich,
                OtherTrich = otherTrich,
                Remainder = totalDistributable - fundTrich - otherTrich,
                PatronagePool = patronagePool,
                CapitalPool = capitalPool,
                Undistributed = undistributed,
                FormulaSnapshotJson = string.IsNullOrWhiteSpace(formulaSnapshotJson) ? "{}" : formulaSnapshotJson,
                WarningsJson = string.IsNullOrWhiteSpace(warningsJson) ? "[]" : warningsJson,
                ComputedByUserId = computedByUserId,
                ComputedAt = DateTime.UtcNow
            };
            run.SetTenantId(htxTenantId);
            return run;
        }

        /// <summary>Thêm detail cho member — chỉ trong lúc Proposed, amount ≥ 0 và R+K &gt; 0.</summary>
        public CoopDistributionDetail AddDetail(
            Guid memberId, string? memberNumber,
            decimal weightedShare, decimal capitalShare,
            decimal patronageAmount, decimal capitalAmount)
        {
            if (Status != CoopDistributionRunStatus.Proposed)
                throw new InvalidOperationException($"Cannot add details to run in status {Status}.");
            var detail = new CoopDistributionDetail(
                TenantId, Id, memberId, memberNumber,
                weightedShare, capitalShare, patronageAmount, capitalAmount);
            details.Add(detail);
            return detail;
        }

        /// <summary>Hủy run (superseded hoặc hủy tay) — chỉ khi còn Proposed.</summary>
        public void Cancel()
        {
            if (Status != CoopDistributionRunStatus.Proposed)
                throw new InvalidOperationException($"Cannot cancel run in status {Status}.");
            Status = CoopDistributionRunStatus.Cancelled;
            UpdateAudit();
        }

        /// <summary>
        /// CE-3.2: checker duyệt proposal → Approved. Maker≠checker (4-eyes):
        /// người duyệt phải khác người sinh phương án.
        /// </summary>
        public void Approve(Guid approvedByUserId)
        {
            if (Status != CoopDistributionRunStatus.Proposed)
                throw new InvalidOperationException($"Cannot approve run in status {Status}.");
            if (approvedByUserId == Guid.Empty)
                throw new ArgumentException("ApprovedByUserId cannot be empty.", nameof(approvedByUserId));
            if (approvedByUserId == ComputedByUserId)
                throw new InvalidOperationException(
                    "Maker không được tự duyệt phương án của mình (maker≠checker — kiểm soát 4-eyes).");
            Status = CoopDistributionRunStatus.Approved;
            ApprovedByUserId = approvedByUserId;
            ApprovedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>CE-3.2: gắn phiếu chi (JournalEntry PG) vào run — chỉ khi Approved, một lần.</summary>
        public void SetPayoutVoucher(Guid journalEntryId, string? voucherNumber)
        {
            if (Status != CoopDistributionRunStatus.Approved)
                throw new InvalidOperationException($"Cannot set payout voucher on run in status {Status}.");
            if (journalEntryId == Guid.Empty)
                throw new ArgumentException("JournalEntryId cannot be empty.", nameof(journalEntryId));
            if (PayoutJournalEntryId is not null)
                throw new InvalidOperationException("Run already has a payout voucher.");
            PayoutJournalEntryId = journalEntryId;
            PayoutVoucherNumber = voucherNumber;
            UpdateAudit();
        }

        /// <summary>CE-3.2: đánh dấu đã chi (bank ngoài hệ thống) — chỉ Approved + voucher đã tạo.</summary>
        public void MarkPaid(Guid paidByUserId)
        {
            if (Status != CoopDistributionRunStatus.Approved)
                throw new InvalidOperationException($"Cannot mark paid run in status {Status}.");
            if (PayoutJournalEntryId is null)
                throw new InvalidOperationException("Chứng từ trước tiền sau — tạo phiếu chi trước khi đánh dấu đã chi.");
            if (paidByUserId == Guid.Empty)
                throw new ArgumentException("PaidByUserId cannot be empty.", nameof(paidByUserId));
            Status = CoopDistributionRunStatus.Paid;
            PaidByUserId = paidByUserId;
            PaidAt = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    /// <summary>1 dòng phân phối cho member trong 1 run — child của run, không sửa sau sinh.</summary>
    public class CoopDistributionDetail : BaseEntity
    {
        public Guid RunId { get; private set; }
        public Guid MemberId { get; private set; }
        /// <summary>Denormalized tại thời điểm generate (member number có thể đổi sau).</summary>
        public string? MemberNumber { get; private set; }
        /// <summary>Share patronage đã normalize (Σ = 1 trong pool).</summary>
        public decimal WeightedShare { get; private set; }
        /// <summary>Share vốn đã normalize (Σ = 1 trong pool).</summary>
        public decimal CapitalShare { get; private set; }
        /// <summary>R_i — phần chia theo đóng góp/sử dụng.</summary>
        public decimal PatronageAmount { get; private set; }
        /// <summary>K_i — phần chia theo vốn góp.</summary>
        public decimal CapitalAmount { get; private set; }
        public decimal TotalAmount { get; private set; }

        // ── CE-3.2: TNCN withholding snapshot khi approve ──
        /// <summary>Thuế TNCN khấu trừ tại nguồn (A1 rules) — 0 khi không áp.</summary>
        public decimal WithheldAmount { get; private set; }
        /// <summary>Thực chi cho member = TotalAmount − WithheldAmount.</summary>
        public decimal NetAmount { get; private set; }

        // EF Core requires parameterless constructor
        private CoopDistributionDetail() { }

        internal CoopDistributionDetail(
            TenantId htxTenantId, Guid runId, Guid memberId, string? memberNumber,
            decimal weightedShare, decimal capitalShare,
            decimal patronageAmount, decimal capitalAmount)
        {
            if (runId == Guid.Empty)
                throw new ArgumentException("RunId cannot be empty.", nameof(runId));
            if (memberId == Guid.Empty)
                throw new ArgumentException("MemberId cannot be empty.", nameof(memberId));
            if (patronageAmount < 0 || capitalAmount < 0)
                throw new ArgumentException("Detail amounts cannot be negative.");
            if (patronageAmount + capitalAmount <= 0)
                throw new ArgumentException("Detail must carry a positive amount.");

            SetTenantId(htxTenantId);
            RunId = runId;
            MemberId = memberId;
            MemberNumber = memberNumber;
            WeightedShare = weightedShare;
            CapitalShare = capitalShare;
            PatronageAmount = patronageAmount;
            CapitalAmount = capitalAmount;
            TotalAmount = patronageAmount + capitalAmount;
            WithheldAmount = 0m;
            NetAmount = TotalAmount;
        }

        /// <summary>
        /// CE-3.2: snapshot khấu trừ TNCN khi approve — Net = Total − withheld.
        /// Guard: 0 ≤ withheld &lt; Total (net phải còn dương).
        /// </summary>
        public void ApplyWithholding(decimal withheldAmount)
        {
            if (withheldAmount < 0)
                throw new ArgumentException("Withheld cannot be negative.", nameof(withheldAmount));
            if (withheldAmount >= TotalAmount)
                throw new ArgumentException("Withheld must be less than total — net must stay positive.", nameof(withheldAmount));
            WithheldAmount = withheldAmount;
            NetAmount = TotalAmount - withheldAmount;
            UpdateAudit();
        }
    }
}
