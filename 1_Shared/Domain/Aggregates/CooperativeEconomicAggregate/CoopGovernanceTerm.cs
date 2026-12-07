using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Nhiệm kỳ quản trị HTX.
    /// Luật HTX 2023 Đ60–Đ62 (Đại hội bầu HĐQT/BKS theo nhiệm kỳ — Điều lệ quy định độ dài).
    /// - ResolutionRef = biên bản/nghị quyết Đại hội bầu nhiệm kỳ (evidence — Đ61.6).
    /// - EndDate nullable (nhiệm kỳ mở khi Điều lệ chưa chốt) — CHECK EndDate &gt; StartDate.
    /// - Close() khi nhiệm kỳ kết thúc — positions của term kết thúc ở service layer.
    /// </summary>
    public class CoopGovernanceTerm : BaseEntity
    {
        public string Name { get; private set; } = string.Empty;

        public DateTime StartDate { get; private set; }

        public DateTime? EndDate { get; private set; }

        /// <summary>Tham chiếu nghị quyết/biên bản Đại hội thành lập nhiệm kỳ.</summary>
        public string? ResolutionRef { get; private set; }

        public DateTime? ClosedAt { get; private set; }

        public bool IsClosed => ClosedAt is not null;

        // EF Core requires parameterless constructor
        private CoopGovernanceTerm() { }

        /// <summary>Tạo nhiệm kỳ mới. Guard: name bắt buộc, EndDate (nếu có) phải &gt; StartDate.</summary>
        public static CoopGovernanceTerm Create(
            TenantId htxTenantId,
            string name,
            DateTime startDate,
            DateTime? endDate = null,
            string? resolutionRef = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (startDate == default)
                throw new ArgumentException("StartDate is required.", nameof(startDate));
            if (endDate is not null && endDate.Value <= startDate)
                throw new ArgumentException("EndDate must be after StartDate.", nameof(endDate));

            var term = new CoopGovernanceTerm
            {
                Name = name.Trim(),
                StartDate = startDate,
                EndDate = endDate,
                ResolutionRef = string.IsNullOrWhiteSpace(resolutionRef) ? null : resolutionRef.Trim()
            };
            term.SetTenantId(htxTenantId);
            return term;
        }

        /// <summary>Đóng nhiệm kỳ (kết thúc — Đại hội nhiệm kỳ mới đã bầu).</summary>
        public void Close(string? resolutionRef = null)
        {
            if (IsClosed) return;
            ClosedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(resolutionRef))
                ResolutionRef = resolutionRef.Trim();
            UpdateAudit();
        }
    }
}
