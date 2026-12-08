using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-2.1 (2026-12-21): Phân loại giao dịch nội bộ/ngoại
    /// theo Luật HTX 2023 Đ4.1 — transaction-level cho patronage (đối trọng với
    /// Order.IsInternalToHtx ở account-level 511/512).
    /// APPEND-ONLY: reclassify = entry mới (SupersedesId), entry cũ MarkSuperseded —
    /// giữ history đầy đủ cho audit/reconcile.
    /// Invariant: Mixed yêu cầu InternalAmount + ExternalAmount == Amount;
    /// pure label yêu cầu toàn bộ Amount một phía (không split lệch).
    /// </summary>
    public class TransactionClassification : BaseEntity
    {
        /// <summary>Loại nguồn giao dịch (v1: Order).</summary>
        public ClassificationSourceType SourceType { get; private set; }

        /// <summary>Id của giao dịch nguồn (Order.Id...).</summary>
        public Guid SourceId { get; private set; }

        public TransactionLabel Label { get; private set; }

        /// <summary>Tổng giá trị giao dịch tại thời điểm classify (VNĐ).</summary>
        public decimal Amount { get; private set; }

        /// <summary>Phần nội bộ — = Amount nếu Internal, 0 nếu External, split nếu Mixed.</summary>
        public decimal InternalAmount { get; private set; }

        /// <summary>Phần ngoại — = Amount nếu External, 0 nếu Internal, split nếu Mixed.</summary>
        public decimal ExternalAmount { get; private set; }

        // ── Evidence (Đ4.1) ──
        /// <summary>CustomerId của buyer trên giao dịch nguồn (Order.CustomerId).</summary>
        public Guid? BuyerCustomerId { get; private set; }

        /// <summary>Member record khớp tại thời điểm T (null nếu buyer không phải member).</summary>
        public Guid? BuyerMemberId { get; private set; }

        /// <summary>
        /// Evidence thỏa thuận văn bản: "MA:{applicationId}" nếu có MembershipApplication
        /// approved; "MBR:{memberNumber}" khi kết nạp trực tiếp (hồ sơ giấy offline).
        /// </summary>
        public string? AgreementRef { get; private set; }

        /// <summary>Version quy tắc classify (config Điều lệ hiệu lực tại T) — VD "cee-2.1@20260601".</summary>
        public string RuleVersion { get; private set; } = string.Empty;

        /// <summary>Thời điểm chạy classify (UTC) — khác CreatedAt audit nếu backfill.</summary>
        public DateTime ClassifiedAt { get; private set; }

        // ── Append-only history ──
        /// <summary>Chỉ 1 entry latest per (TenantId, SourceType, SourceId).</summary>
        public bool IsLatest { get; private set; } = true;

        /// <summary>Id entry bị entry này thay thế (null = classification đầu tiên).</summary>
        public Guid? SupersedesId { get; private set; }

        public Guid ClassifiedByUserId { get; private set; }

        // EF Core requires parameterless constructor
        private TransactionClassification() { }

        /// <summary>
        /// Ghi nhãn giao dịch. Guards: amounts ≥ 0; Mixed phải split đủ = Amount;
        /// pure label phải đặt toàn bộ Amount một phía (Đ85.1 — không được nghi ngờ mà vẫn tách).
        /// </summary>
        public static TransactionClassification Create(
            TenantId htxTenantId,
            ClassificationSourceType sourceType,
            Guid sourceId,
            TransactionLabel label,
            decimal amount,
            decimal internalAmount,
            decimal externalAmount,
            Guid? buyerCustomerId,
            Guid? buyerMemberId,
            string? agreementRef,
            string ruleVersion,
            Guid classifiedByUserId,
            Guid? supersedesId = null)
        {
            if (sourceId == Guid.Empty)
                throw new ArgumentException("SourceId cannot be empty.", nameof(sourceId));
            if (amount < 0 || internalAmount < 0 || externalAmount < 0)
                throw new ArgumentException("Amounts cannot be negative.");
            ArgumentException.ThrowIfNullOrWhiteSpace(ruleVersion);
            if (classifiedByUserId == Guid.Empty)
                throw new ArgumentException("ClassifiedByUserId cannot be empty.", nameof(classifiedByUserId));

            var splitSum = internalAmount + externalAmount;
            if (label == TransactionLabel.Mixed)
            {
                if (Math.Abs(splitSum - amount) > 0.01m)
                    throw new ArgumentException(
                        $"Mixed split must equal Amount ({internalAmount}+{externalAmount}≠{amount}).", nameof(internalAmount));
            }
            else
            {
                // Pure label: toàn bộ Amount một phía, phía kia = 0.
                var expectedInternal = label == TransactionLabel.Internal ? amount : 0m;
                var expectedExternal = label == TransactionLabel.External ? amount : 0m;
                if (Math.Abs(internalAmount - expectedInternal) > 0.01m
                    || Math.Abs(externalAmount - expectedExternal) > 0.01m)
                    throw new ArgumentException(
                        $"Pure label {label} requires full Amount on one side (got internal={internalAmount}, external={externalAmount}, amount={amount}).");
            }

            var c = new TransactionClassification
            {
                SourceType = sourceType,
                SourceId = sourceId,
                Label = label,
                Amount = amount,
                InternalAmount = internalAmount,
                ExternalAmount = externalAmount,
                BuyerCustomerId = buyerCustomerId,
                BuyerMemberId = buyerMemberId,
                AgreementRef = string.IsNullOrWhiteSpace(agreementRef) ? null : agreementRef.Trim(),
                RuleVersion = ruleVersion.Trim(),
                ClassifiedAt = DateTime.UtcNow,
                IsLatest = true,
                SupersedesId = supersedesId,
                ClassifiedByUserId = classifiedByUserId
            };
            c.SetTenantId(htxTenantId);
            return c;
        }

        /// <summary>Đánh dấu entry này bị entry mới thay thế (service gọi khi reclassify).</summary>
        public void MarkSuperseded()
        {
            if (!IsLatest) return;
            IsLatest = false;
            UpdateAudit();
        }
    }
}
