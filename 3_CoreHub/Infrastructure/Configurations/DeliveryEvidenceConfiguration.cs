using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    public class DeliveryEvidenceConfiguration : IEntityTypeConfiguration<DeliveryEvidence>
    {
        public void Configure(EntityTypeBuilder<DeliveryEvidence> builder)
        {
            builder.ToTable("DeliveryEvidences");
            builder.HasKey(e => e.Id);
            builder.Ignore(e => e.DeliveryEvidenceId);
            builder.Property(e => e.Stage).HasConversion<string>().HasMaxLength(24).IsRequired();
            builder.Property(e => e.Source).HasConversion<string>().HasMaxLength(24).IsRequired();
            builder.Property(e => e.MediaKey).HasMaxLength(512).IsRequired();
            builder.Property(e => e.MediaType).HasMaxLength(64).IsRequired();
            builder.Property(e => e.TenantId)
                .HasConversion(
                    v => v.Value.ToString(),
                    v => new TenantId(Guid.Parse(v)))
                .HasMaxLength(64)
                .IsRequired();
            builder.HasIndex(e => new { e.TenantId, e.OrderId, e.Stage });
            // Dedupe retry: cùng order+stage+mediaKey chỉ 1 bản ghi
            builder.HasIndex(e => new { e.TenantId, e.OrderId, e.Stage, e.MediaKey }).IsUnique();
        }
    }
}
