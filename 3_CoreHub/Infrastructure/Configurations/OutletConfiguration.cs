using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// EF Core configuration for Outlet (TRACK A T2 — spec §16.10 multi-province tax prerequisite).
    /// PG-only (Gateway VanAnDbContext) — ShopERP SQLite ignores this entity (control-plane data,
    /// không cần ở POS/kitchen). Tenant-scoped via BaseEntity. No business-key VO — single identity = Id.
    /// </summary>
    public class OutletConfiguration : IEntityTypeConfiguration<Outlet>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<Outlet> builder)
        {
            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.Name).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.ProvinceCode).IsRequired().HasMaxLength(10);
            _ = builder.Property(e => e.Address).HasMaxLength(500);
            _ = builder.Property(e => e.IsActive).IsRequired();

            _ = builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");

            // Tenant lookup: liệt kê outlets của 1 tenant (tax reporting, management UI tương lai)
            // TenantId conversion: global convention (TenantIdConverter — VanAnDbContext.ConfigureConventions).
            _ = builder.HasIndex(e => e.TenantId);
        }
    }
}
