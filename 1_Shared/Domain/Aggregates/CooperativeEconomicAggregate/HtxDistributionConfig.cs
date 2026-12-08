using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.2 (2026-12-08): Config tỷ lệ phân phối per-Điều-lệ.
    /// VERSIONED (EffectiveFrom) — mỗi thay đổi Điều lệ là 1 row mới, không update chỗ
    /// (audit trail: ĐH quyết thay đổi tỷ lệ qua Đ64.5).
    /// Defaults khi HTX chưa cấu hình (service trả IsCustom=false):
    ///   PatronagePoolMinPct=0.51 (Đ86.3a sàn luật) · FundMinPctExternal=0.05 (Đ84 sàn quỹ)
    ///   UsageWeight=0.7 / LaborWeight=0.3 (BOM default 70/30 trong patronage pool).
    /// </summary>
    public class HtxDistributionConfig : BaseEntity
    {
        /// <summary>Sàn % pool patronage trên phần nội bộ còn lại (Đ86.3a ≥0.51 — Điều lệ có thể cao hơn).</summary>
        public decimal PatronagePoolMinPct { get; private set; }

        /// <summary>Sàn % trích quỹ bắt buộc từ thu nhập nguồn ngoại (Đ84 — theo Điều lệ).</summary>
        public decimal FundMinPctExternal { get; private set; }

        /// <summary>Trọng số usage-share (mức độ sử dụng DV — Đ4.9) trong patronage pool.</summary>
        public decimal UsageWeight { get; private set; }

        /// <summary>Trọng số labor-share (góp sức lao động — Đ4.10) trong patronage pool.</summary>
        public decimal LaborWeight { get; private set; }

        /// <summary>Hiệu lực từ ngày — versioning key.</summary>
        public DateTime EffectiveFrom { get; private set; }

        public Guid EnteredByUserId { get; private set; }

        // EF Core requires parameterless constructor
        private HtxDistributionConfig() { }

        /// <summary>Tạo version config mới. Guard: pct ∈ [0,1], weights &gt; 0 và UsageWeight + LaborWeight = 1.</summary>
        public static HtxDistributionConfig Create(
            TenantId htxTenantId,
            decimal patronagePoolMinPct,
            decimal fundMinPctExternal,
            decimal usageWeight,
            decimal laborWeight,
            DateTime effectiveFrom,
            Guid enteredByUserId)
        {
            if (patronagePoolMinPct is < 0 or > 1)
                throw new ArgumentException("PatronagePoolMinPct must be in [0,1].", nameof(patronagePoolMinPct));
            if (fundMinPctExternal is < 0 or > 1)
                throw new ArgumentException("FundMinPctExternal must be in [0,1].", nameof(fundMinPctExternal));
            if (usageWeight <= 0 || laborWeight <= 0)
                throw new ArgumentException("Weights must be > 0.");
            if (Math.Abs(usageWeight + laborWeight - 1m) > 0.0001m)
                throw new ArgumentException("UsageWeight + LaborWeight must equal 1.");
            if (effectiveFrom == default)
                throw new ArgumentException("EffectiveFrom is required.", nameof(effectiveFrom));
            if (enteredByUserId == Guid.Empty)
                throw new ArgumentException("EnteredByUserId cannot be empty.", nameof(enteredByUserId));

            var config = new HtxDistributionConfig
            {
                PatronagePoolMinPct = patronagePoolMinPct,
                FundMinPctExternal = fundMinPctExternal,
                UsageWeight = usageWeight,
                LaborWeight = laborWeight,
                EffectiveFrom = effectiveFrom,
                EnteredByUserId = enteredByUserId
            };
            config.SetTenantId(htxTenantId);
            return config;
        }
    }
}
