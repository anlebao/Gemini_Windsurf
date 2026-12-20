using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;
// QUAN TRỌNG: trỏ đúng TenantAggregate.Tenant (bảng "Tenants") — precedent TenantPriorityConfigConfiguration
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR2E (VanAn Priority VIP profile): EF Core configuration cho TenantVIPProfile.
    /// Map TRÊN CẢ HAI contexts — ShopERP SQLite (canonical, loyalty Silo) + VanAnDbContext PG
    /// (SharedSchemaParityTests giữ 2 bên đồng nhất). IEntityConfiguration marker →
    /// ShopERPDbContext assembly-scan cũng nhặt được.
    /// Unique (TenantId, CustomerId) — 1 profile per (tenant, customer).
    /// </summary>
    public class TenantVIPProfileConfiguration : IEntityTypeConfiguration<TenantVIPProfile>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<TenantVIPProfile> builder)
        {
            builder.ToTable("TenantVIPProfiles");

            _ = builder.HasKey(e => e.Id);

            // Single-Identity: business key VO không map cột.
            _ = builder.Ignore(e => e.TenantVIPProfileId);

            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.CurrentRank).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.RankComputedAt).IsRequired();
            _ = builder.Property(e => e.RankConfigVersion);
            _ = builder.Property(e => e.BenefitOverridesJson).HasMaxLength(4096);
            _ = builder.Property(e => e.LastMissionEventAt);

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.TenantId, e.CustomerId }).IsUnique();

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
