using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): EF Core configuration for Cell entity.
    /// Platform-level routing entity — NOT tenant-scoped (TenantId = Guid.Empty sentinel).
    /// No multi-tenancy query filter applied (use IgnoreQueryFilters when querying).
    /// </summary>
    public class CellConfiguration : IEntityTypeConfiguration<Cell>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<Cell> builder)
        {
            builder.ToTable("Cells");

            builder.HasKey(e => e.Id);
            builder.Property(e => e.Id).ValueGeneratedOnAdd();

            // TenantId — inherited from BaseEntity, stored as Guid (platform sentinel = Guid.Empty).
            builder.Property("TenantId").IsRequired();

            builder.Property(e => e.Code)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(e => e.Type)
                .IsRequired()
                .HasMaxLength(20)
                .HasDefaultValue("edge");

            builder.Property(e => e.NatsLeafUrl)
                .HasMaxLength(500);

            builder.Property(e => e.ApiBaseUrl)
                .HasMaxLength(500);

            builder.Property(e => e.IngressRelayRoute)
                .HasMaxLength(500);

            builder.Property(e => e.SiteId)
                .HasMaxLength(100);

            builder.Property(e => e.Status)
                .IsRequired()
                .HasMaxLength(20)
                .HasDefaultValue("Provisioning");

            builder.Property(e => e.HealthStatus)
                .IsRequired()
                .HasMaxLength(20)
                .HasDefaultValue("Unknown");

            builder.Property(e => e.LastHealthCheck);

            // PA-2: zero-touch provisioning fields
            builder.Property(e => e.DeviceFingerprint).HasMaxLength(128);
            builder.Property(e => e.DeviceWgPubkey).HasMaxLength(128);
            builder.Property(e => e.ProvisionState).IsRequired().HasMaxLength(20).HasDefaultValue("Enrolled");
            builder.Property(e => e.ProvisionBundle); // JSON, cleared after claim
            builder.Property(e => e.Generation).HasDefaultValue(1);
            builder.Property(e => e.ImageVersion).HasMaxLength(64);
            builder.Property(e => e.AnnouncedAt);
            builder.Property(e => e.WgTunnelIp).HasMaxLength(32);

            // Unique index on Code — one fleet registry entry per cell code
            builder.HasIndex(e => e.Code).IsUnique();
            // Unique index on DeviceFingerprint — one pending device per box
            builder.HasIndex(e => e.DeviceFingerprint).IsUnique();

            // Audit fields from BaseEntity
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
            builder.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
            builder.Property(e => e.IsDeleted)
                .HasDefaultValue(false);
        }
    }
}
