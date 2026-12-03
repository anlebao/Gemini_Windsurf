using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Guard Offline-First (SRS_Guard_Offline_First_v1.0 §7.2): GuardToken (PG-only).
    /// Batch = nhóm token cùng BatchId. Single-Identity: Id = GuardTokenId.Value.
    /// </summary>
    public class GuardTokenConfiguration : IEntityTypeConfiguration<GuardToken>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<GuardToken> builder)
        {
            _ = builder.HasKey(e => e.Id);

            _ = builder.Ignore(e => e.GuardTokenId);

            _ = builder.Property(e => e.BatchId).IsRequired();
            _ = builder.Property(e => e.DeviceId).IsRequired();
            _ = builder.Property(e => e.TokenHash).HasMaxLength(64).IsRequired();
            _ = builder.Property(e => e.ShortCode).HasMaxLength(8).IsRequired();
            _ = builder.Property(e => e.ForDate).IsRequired();
            _ = builder.Property(e => e.ExpiresAt).IsRequired();

            _ = builder.Property(e => e.Status)
                .HasConversion<int>()
                .IsRequired();

            _ = builder.HasIndex(e => new { e.TenantId, e.TokenHash }).IsUnique();
            _ = builder.HasIndex(e => new { e.TenantId, e.ForDate, e.ShortCode }).IsUnique();
            _ = builder.HasIndex(e => new { e.TenantId, e.DeviceId, e.Status });

            _ = builder.Property(e => e.TenantId)
                .IsRequired()
                .HasConversion(id => id.Value, value => new TenantId(value));
        }
    }
}
