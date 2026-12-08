using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-3.1 (2026-12-08): EF config cho CoopRevenueEntry —
    /// sổ doanh thu dịch vụ HTX giữ lại (UC-ECO-02), append-only. PG-only.
    /// </summary>
    public class CoopRevenueEntryConfiguration : IEntityTypeConfiguration<CoopRevenueEntry>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopRevenueEntry> builder)
        {
            builder.ToTable("CoopRevenueEntries",
                t => t.HasCheckConstraint("CK_CoopRevenueEntries_Amount", "\"Amount\" > 0"));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.Period).IsRequired().HasMaxLength(50);
            _ = builder.Property(e => e.Source).HasConversion<int>().IsRequired();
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

            _ = builder.HasIndex(e => new { e.TenantId, e.Period }).HasDatabaseName("IX_CoopRevenueEntries_TenantPeriod");
            // Idempotency key: unique per (tenant, source, ref) — nulls không va (PG cho phép nhiều NULL)
            _ = builder.HasIndex(e => new { e.TenantId, e.Source, e.SourceRef })
                .HasDatabaseName("UX_CoopRevenueEntries_TenantSourceRef")
                .IsUnique();
        }
    }
}
