using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.2 (2026-12-08): EF config cho DistributionResolution —
    /// nghị quyết phân phối (Đ59.7/Đ61.3/Đ61.6/Đ86). PG-only.
    /// CHECK: pct fields trong [0,1] — mirror domain guard.
    /// </summary>
    public class DistributionResolutionConfiguration : IEntityTypeConfiguration<DistributionResolution>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<DistributionResolution> builder)
        {
            builder.ToTable("DistributionResolutions",
                t =>
                {
                    t.HasCheckConstraint("CK_DistributionResolutions_Pcts",
                        "\"FundAllocationPct\" >= 0 AND \"FundAllocationPct\" <= 1 AND " +
                        "\"OtherFundPct\" >= 0 AND \"OtherFundPct\" <= 1 AND " +
                        "\"PatronagePoolPct\" >= 0 AND \"PatronagePoolPct\" <= 1 AND " +
                        "\"CapitalPoolPct\" >= 0 AND \"CapitalPoolPct\" <= 1");
                    t.HasCheckConstraint("CK_DistributionResolutions_Total",
                        "\"TotalDistributable\" >= 0");
                });

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.Period).IsRequired().HasMaxLength(50);
            _ = builder.Property(e => e.TotalDistributable).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.FundAllocationPct).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.OtherFundPct).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.PatronagePoolPct).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.CapitalPoolPct).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.ResolutionRef).HasMaxLength(200);
            _ = builder.Property(e => e.EffectiveDate).IsRequired();
            _ = builder.Property(e => e.QuorumPct).HasPrecision(9, 6);
            _ = builder.Property(e => e.ApprovalPct).HasPrecision(9, 6);
            _ = builder.Property(e => e.MinutesRef).HasMaxLength(200);
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.EnteredByUserId).IsRequired();
            _ = builder.Property(e => e.ApprovedByUserId);
            _ = builder.Property(e => e.ApprovedAt);

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.TenantId, e.Period }).HasDatabaseName("IX_DistributionResolutions_TenantPeriod");
        }
    }
}
