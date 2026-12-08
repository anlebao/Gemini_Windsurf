using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): Sổ doanh thu dịch vụ HTX (UC-ECO-02).
    /// Append-only — chỉ ghi phần doanh thu HTX GIỮ LẠI (phí nền tảng/hoa hồng/phí ship),
    /// KHÔNG ghi doanh số của shop thành viên. SourceRef là idempotency key khi import
    /// từ nguồn khác (vd "CLE:{id}") — service enforce unique per (tenant, source, ref).
    /// </summary>
    public class CoopRevenueEntry : BaseEntity
    {
        /// <summary>Kỳ kế toán tự do ("2026-Q4", "2026-12") — theo kỳ quyết toán của HTX.</summary>
        public string Period { get; private set; } = string.Empty;

        public CoopRevenueSource Source { get; private set; }

        /// <summary>Số tiền HTX giữ lại (VNĐ) — bắt buộc dương.</summary>
        public decimal Amount { get; private set; }

        /// <summary>Tham chiếu nguồn (invoice/ref ngoài) — idempotency key, nullable.</summary>
        public string? SourceRef { get; private set; }

        public string? Description { get; private set; }

        public Guid RecordedByUserId { get; private set; }

        // EF Core requires parameterless constructor
        private CoopRevenueEntry() { }

        public static CoopRevenueEntry Record(
            TenantId htxTenantId,
            string period,
            CoopRevenueSource source,
            decimal amount,
            string? sourceRef,
            string? description,
            Guid recordedByUserId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(period);
            if (amount <= 0)
                throw new ArgumentException("Revenue amount must be > 0.", nameof(amount));
            if (recordedByUserId == Guid.Empty)
                throw new ArgumentException("RecordedByUserId cannot be empty.", nameof(recordedByUserId));

            var entry = new CoopRevenueEntry
            {
                Period = period.Trim(),
                Source = source,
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
