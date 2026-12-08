using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): Sổ chi phí phân bổ HTX (UC-ECO-03).
    /// Append-only. Chi phí trực tiếp (payment fee, xử lý giao dịch) + chi phí chung phân bổ
    /// + phí SaaS/LBA theo hợp đồng. SourceRef = idempotency key khi import (vd "CLE:{id}").
    /// </summary>
    public class CoopCostEntry : BaseEntity
    {
        /// <summary>Kỳ kế toán tự do ("2026-Q4") — theo kỳ quyết toán của HTX.</summary>
        public string Period { get; private set; } = string.Empty;

        public CoopCostCategory Category { get; private set; }

        /// <summary>Số tiền chi phí (VNĐ) — bắt buộc dương.</summary>
        public decimal Amount { get; private set; }

        /// <summary>Tham chiếu nguồn — idempotency key, nullable.</summary>
        public string? SourceRef { get; private set; }

        public string? Description { get; private set; }

        public Guid RecordedByUserId { get; private set; }

        // EF Core requires parameterless constructor
        private CoopCostEntry() { }

        public static CoopCostEntry Record(
            TenantId htxTenantId,
            string period,
            CoopCostCategory category,
            decimal amount,
            string? sourceRef,
            string? description,
            Guid recordedByUserId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(period);
            if (amount <= 0)
                throw new ArgumentException("Cost amount must be > 0.", nameof(amount));
            if (recordedByUserId == Guid.Empty)
                throw new ArgumentException("RecordedByUserId cannot be empty.", nameof(recordedByUserId));

            var entry = new CoopCostEntry
            {
                Period = period.Trim(),
                Category = category,
                Amount = amount,
                SourceRef = string.IsNullOrWhiteSpace(sourceRef) ? null : sourceRef.Trim(),
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                RecordedByUserId = recordedByUserId
            };
            entry.SetTenantId(htxTenantId);
            return entry;
        }
    }
}
