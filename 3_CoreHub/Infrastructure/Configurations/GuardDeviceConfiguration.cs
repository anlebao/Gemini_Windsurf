using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Guard Offline-First (SRS_Guard_Offline_First_v1.0 §7.1): GuardDevice (PG-only).
    /// Single-Identity Pattern: Id (PK) = GuardDeviceId.Value, Ignore business key VO.
    /// </summary>
    public class GuardDeviceConfiguration : IEntityTypeConfiguration<GuardDevice>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<GuardDevice> builder)
        {
            _ = builder.HasKey(e => e.Id);

            _ = builder.Ignore(e => e.GuardDeviceId);

            _ = builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
            _ = builder.Property(e => e.KeyHash).HasMaxLength(64).IsRequired();
            _ = builder.Property(e => e.IsEnabled).IsRequired();
            _ = builder.Property(e => e.PairedAt).IsRequired();

            _ = builder.HasIndex(e => new { e.TenantId, e.Name }).IsUnique();

            _ = builder.Property(e => e.TenantId)
                .IsRequired()
                .HasConversion(id => id.Value, value => new TenantId(value));
        }
    }
}
