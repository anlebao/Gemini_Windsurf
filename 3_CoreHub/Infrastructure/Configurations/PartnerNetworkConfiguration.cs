using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5B: PartnerNetwork — regional partner network config (PG-only, platform-level).</summary>
    public class PartnerNetworkConfiguration : IEntityTypeConfiguration<PartnerNetwork>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<PartnerNetwork> builder)
        {
            _ = builder.ToTable("PartnerNetworks");
            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.Code).IsRequired().HasMaxLength(64);
            _ = builder.Property(e => e.DisplayName).IsRequired().HasMaxLength(120);
            _ = builder.Property(e => e.RegionCode).IsRequired().HasMaxLength(32);
            _ = builder.Property(e => e.RegionName).IsRequired().HasMaxLength(120);
            _ = builder.Property(e => e.ManagingHtxTenantId);
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired().IsConcurrencyToken();
            _ = builder.Property(e => e.CreatedByUserId).IsRequired();
            _ = builder.Property(e => e.ReviewedByUserId);
            _ = builder.Property(e => e.ActivatedAt);
            _ = builder.Property(e => e.StatusReason).HasMaxLength(500);
            _ = builder.Property(e => e.Version).IsRequired().HasDefaultValue(1).IsConcurrencyToken();
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.Code)
                .IsUnique()
                .HasDatabaseName("UX_PartnerNetworks_Code");

            _ = builder.HasIndex(e => new { e.Status, e.RegionCode })
                .HasDatabaseName("IX_PartnerNetworks_Status_Region");
        }
    }
}
