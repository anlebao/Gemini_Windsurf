using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): EF config cho
    /// CoopDistributionRun + CoopDistributionDetail (UC-ECO-06). PG-only.
    /// Details cascade theo run (owned children); FK Tenant/Resolution/Member Restrict.
    /// </summary>
    public class CoopDistributionRunConfiguration : IEntityTypeConfiguration<CoopDistributionRun>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopDistributionRun> builder)
        {
            builder.ToTable("CoopDistributionRuns",
                t => t.HasCheckConstraint("CK_CoopDistributionRuns_Amounts",
                    "\"TotalDistributable\" >= 0 AND \"FundTrich\" >= 0 AND \"OtherTrich\" >= 0 AND " +
                    "\"PatronagePool\" >= 0 AND \"CapitalPool\" >= 0 AND \"Undistributed\" >= 0"));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.Period).IsRequired().HasMaxLength(50);
            _ = builder.Property(e => e.ResolutionId).IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Version).IsRequired();
            _ = builder.Property(e => e.TotalDistributable).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.FundTrich).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.OtherTrich).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.Remainder).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.PatronagePool).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.CapitalPool).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.Undistributed).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.FormulaSnapshotJson).HasColumnType("text");
            _ = builder.Property(e => e.WarningsJson).HasColumnType("text");
            _ = builder.Property(e => e.ComputedByUserId).IsRequired();
            _ = builder.Property(e => e.ComputedAt).IsRequired();

            // CE-3.2: approval + voucher + paid
            _ = builder.Property(e => e.ApprovedByUserId);
            _ = builder.Property(e => e.ApprovedAt);
            _ = builder.Property(e => e.PaidByUserId);
            _ = builder.Property(e => e.PaidAt);
            _ = builder.Property(e => e.PayoutVoucherNumber).HasMaxLength(50);
            _ = builder.Property(e => e.PayoutJournalEntryId);

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<DistributionResolution>()
                .WithMany()
                .HasForeignKey(e => e.ResolutionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasMany(e => e.Details)
                .WithOne()
                .HasForeignKey(d => d.RunId)
                .OnDelete(DeleteBehavior.Cascade);

            _ = builder.HasIndex(e => new { e.TenantId, e.Period }).HasDatabaseName("IX_CoopDistributionRuns_TenantPeriod");
        }
    }

    public class CoopDistributionDetailConfiguration : IEntityTypeConfiguration<CoopDistributionDetail>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopDistributionDetail> builder)
        {
            builder.ToTable("CoopDistributionDetails",
                t => t.HasCheckConstraint("CK_CoopDistributionDetails_Amounts",
                    "\"PatronageAmount\" >= 0 AND \"CapitalAmount\" >= 0 AND " +
                    "(\"PatronageAmount\" + \"CapitalAmount\") > 0"));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.RunId).IsRequired();
            _ = builder.Property(e => e.MemberId).IsRequired();
            _ = builder.Property(e => e.MemberNumber).HasMaxLength(50);
            _ = builder.Property(e => e.WeightedShare).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.CapitalShare).HasPrecision(9, 6).IsRequired();
            _ = builder.Property(e => e.PatronageAmount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.CapitalAmount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.TotalAmount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.WithheldAmount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.NetAmount).HasPrecision(18, 2).IsRequired();

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => e.RunId).HasDatabaseName("IX_CoopDistributionDetails_RunId");
            _ = builder.HasIndex(e => new { e.TenantId, e.MemberId }).HasDatabaseName("IX_CoopDistributionDetails_TenantMember");
        }
    }
}
