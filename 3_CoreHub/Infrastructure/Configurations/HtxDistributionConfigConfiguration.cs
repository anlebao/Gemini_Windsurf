using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.2 (2026-12-08): EF config cho HtxDistributionConfig —
    /// config tỷ lệ phân phối versioned per Điều lệ. PG-only.
    /// </summary>
    public class HtxDistributionConfigConfiguration : IEntityTypeConfiguration<HtxDistributionConfig>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<HtxDistributionConfig> builder)
        {
            builder.ToTable("HtxDistributionConfigs");

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.PatronagePoolMinPct).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.FundMinPctExternal).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.UsageWeight).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.LaborWeight).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.EffectiveFrom).IsRequired();
            _ = builder.Property(e => e.EnteredByUserId).IsRequired();

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.TenantId, e.EffectiveFrom }).HasDatabaseName("IX_HtxDistributionConfigs_TenantEffective");
        }
    }
}
