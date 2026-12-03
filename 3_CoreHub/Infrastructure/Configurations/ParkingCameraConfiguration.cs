using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// A4 (SRS_Parking_Camera_Provider_v1.0 §9.1): ParkingCamera (PG-only).
    /// Single-Identity Pattern: Id (PK) = ParkingCameraId.Value, Ignore business key VO.
    /// Unique (TenantId, GateCode).
    /// </summary>
    public class ParkingCameraConfiguration : IEntityTypeConfiguration<ParkingCamera>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<ParkingCamera> builder)
        {
            _ = builder.HasKey(e => e.Id);

            _ = builder.Ignore(e => e.ParkingCameraId);

            _ = builder.Property(e => e.GateCode).HasMaxLength(32).IsRequired();
            _ = builder.Property(e => e.DisplayName).HasMaxLength(128).IsRequired();
            _ = builder.Property(e => e.ProviderId).HasMaxLength(32).IsRequired();
            _ = builder.Property(e => e.Transport).IsRequired();
            _ = builder.Property(e => e.Endpoint).HasMaxLength(512).IsRequired();
            _ = builder.Property(e => e.SnapshotUrlTemplate).HasMaxLength(512);
            _ = builder.Property(e => e.ChannelId);
            _ = builder.Property(e => e.UsernameCipher).HasMaxLength(512);
            _ = builder.Property(e => e.PasswordCipher).HasMaxLength(512);
            _ = builder.Property(e => e.IsEnabled).IsRequired();
            _ = builder.Property(e => e.LastHealthAt);
            _ = builder.Property(e => e.LastHealthOk);
            _ = builder.Property(e => e.LastErrorCode).HasMaxLength(64);
            _ = builder.Property(e => e.CapabilitiesJson).HasMaxLength(2048);
            // D1: default Parking — camera hiện có không đổi hành vi (không impact ngược)
            _ = builder.Property(e => e.Purpose)
                .HasConversion<string>()
                .HasMaxLength(16)
                .HasDefaultValue(CameraPurpose.Parking);

            _ = builder.HasIndex(e => new { e.TenantId, e.GateCode }).IsUnique();

            _ = builder.Property(e => e.TenantId)
                .IsRequired()
                .HasConversion(id => id.Value, value => new TenantId(value));
        }
    }
}
