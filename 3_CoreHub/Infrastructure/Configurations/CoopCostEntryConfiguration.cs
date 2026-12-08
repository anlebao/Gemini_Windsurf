using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): EF config cho CoopCostEntry —
    /// sổ chi phí phân bổ HTX (UC-ECO-03), append-only. PG-only.
    /// </summary>
    public class CoopCostEntryConfiguration : IEntityTypeConfiguration<CoopCostEntry>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopCostEntry> builder)
        {
            builder.ToTable("CoopCostEntries",
                t => t.HasCheckConstraint("CK_CoopCostEntries_Amount", "\"Amount\" > 0"));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.Period).IsRequired().HasMaxLength(50);
            _ = builder.Property(e => e.Category).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Amount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.SourceRef).HasMaxLength(200);
            _ = builder.Property(e => e.Description).HasMaxLength(500);
            _ = builder.Property(e => e.RecordedByUserId).IsRequired();

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.TenantId, e.Period }).HasDatabaseName("IX_CoopCostEntries_TenantPeriod");
            _ = builder.HasIndex(e => new { e.TenantId, e.Category, e.SourceRef })
                .HasDatabaseName("UX_CoopCostEntries_TenantCategoryRef")
                .IsUnique();
        }
    }
}
