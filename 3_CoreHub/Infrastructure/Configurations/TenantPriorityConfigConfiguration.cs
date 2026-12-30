using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;
// QUAN TRỌNG: trỏ đúng TenantAggregate.Tenant (bảng "Tenants") — precedent ConsentRecordConfiguration
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR2D (VanAn Priority service fee): EF Core configuration cho TenantPriorityConfig.
    /// Map TRÊN CẢ HAI contexts — ShopERP SQLite (canonical, owner writes) + VanAnDbContext PG
    /// (replica cho Gateway checkout resolve). IEntityConfiguration marker → ShopERPDbContext
    /// assembly-scan cũng nhặt được (SharedSchemaParityTests giữ 2 bên đồng nhất).
    /// Append-only versioned rows: index (TenantId, Version) + (TenantId, EffectiveFrom).
    /// </summary>
    public class TenantPriorityConfigConfiguration : IEntityTypeConfiguration<TenantPriorityConfig>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<TenantPriorityConfig> builder)
        {
            builder.ToTable("TenantPriorityConfigs");

            _ = builder.HasKey(e => e.Id);

            // Single-Identity: business key VO không map cột.
            _ = builder.Ignore(e => e.TenantPriorityConfigId);

            _ = builder.Property(e => e.ServiceFeeMode).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ServiceFeePercent).HasPrecision(9, 4);
            _ = builder.Property(e => e.ServiceFeeFixedVnd).HasPrecision(18, 2);
            _ = builder.Property(e => e.EffectiveFrom).IsRequired();
            _ = builder.Property(e => e.EffectiveTo);
            _ = builder.Property(e => e.Version).IsRequired();
            _ = builder.Property(e => e.Reason).HasMaxLength(500);
            _ = builder.Property(e => e.ChangedByUserId);

            // PR3A: kế-toán-trưởng checklist (blocking gate — nullable).
            _ = builder.Property(e => e.AccountantConfirmedAt);
            _ = builder.Property(e => e.AccountantConfirmedByName).HasMaxLength(200);
            _ = builder.Property(e => e.AccountantConfirmedByUserId);

            // PR4B (G-7): AI guidance assist opt-in — default OFF, per-version.
            _ = builder.Property(e => e.EnableAiGuidance).HasDefaultValue(false);
            _ = builder.Property(e => e.AiGuidanceChangedByUserId);

            // PR7A (SRS v2.3 §4.2): VIP silo opt-in + settlement % — per-version.
            _ = builder.Property(e => e.VipSiloEnabled).HasDefaultValue(false);
            _ = builder.Property(e => e.VipSiloSettlementPercent).HasPrecision(5, 2);

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            // Version chain: unique per tenant (append-only — conflict = race, retry-read winner).
            _ = builder.HasIndex(e => new { e.TenantId, e.Version }).IsUnique();
            _ = builder.HasIndex(e => new { e.TenantId, e.EffectiveFrom });

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
