using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    public class ParkingEdgeAgentConfiguration : IEntityTypeConfiguration<ParkingEdgeAgent>
    {
        public void Configure(EntityTypeBuilder<ParkingEdgeAgent> builder)
        {
            builder.ToTable("ParkingEdgeAgents");
            builder.HasKey(e => e.Id);
            builder.Ignore(e => e.ParkingEdgeAgentId);
            builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
            builder.Property(e => e.KeyHash).HasMaxLength(128).IsRequired();
            builder.Property(e => e.TenantId)
                .HasConversion(
                    v => v.Value.ToString(),
                    v => new TenantId(Guid.Parse(v)))
                .HasMaxLength(64)
                .IsRequired();
            builder.HasIndex(e => new { e.TenantId, e.Name }).IsUnique();
        }
    }
}
