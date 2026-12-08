using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): EF config cho CoopCapitalEntry —
    /// sổ vốn góp append-only (Luật HTX 2023 Đ74–Đ75). PG-only (Gateway source of truth).
    /// CHECK quoted column names (prod incident 2026-09-29 — xem MemberConfiguration).
    /// </summary>
    public class CoopCapitalEntryConfiguration : IEntityTypeConfiguration<CoopCapitalEntry>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopCapitalEntry> builder)
        {
            builder.ToTable("CoopCapitalEntries",
                t => t.HasCheckConstraint("CK_CoopCapitalEntries_Amount", "\"Amount\" <> 0"));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.MemberId).IsRequired();
            _ = builder.Property(e => e.Kind).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Amount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.AssetType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.EffectiveAt).IsRequired();
            _ = builder.Property(e => e.CertificateRef).HasMaxLength(100);
            _ = builder.Property(e => e.Note).HasMaxLength(1000);
            _ = builder.Property(e => e.RecordedByUserId).IsRequired();

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            // FKs (Data Integrity Contract — FK thật + Restrict)
            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<Member>()
                .WithMany()
                .HasForeignKey(e => e.MemberId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.TenantId, e.MemberId }).HasDatabaseName("IX_CoopCapitalEntries_TenantMember");
            _ = builder.HasIndex(e => new { e.TenantId, e.EffectiveAt }).HasDatabaseName("IX_CoopCapitalEntries_TenantEffective");
        }
    }
}
