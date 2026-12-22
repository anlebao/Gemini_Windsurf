using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5B: PartnerNetworkTenant — tenant membership + trust policy per network (PG-only, platform-level).</summary>
    public class PartnerNetworkTenantConfiguration : IEntityTypeConfiguration<PartnerNetworkTenant>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<PartnerNetworkTenant> builder)
        {
            _ = builder.ToTable("PartnerNetworkTenants");
            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.NetworkId).IsRequired();
            _ = builder.Property(e => e.TenantIdValue).IsRequired();
            _ = builder.Property(e => e.Role).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired().IsConcurrencyToken();
            _ = builder.Property(e => e.TrustPlatformCredentials).IsRequired();
            _ = builder.Property(e => e.TrustHtxMemberCredentials).IsRequired();
            _ = builder.Property(e => e.TrustBusinessLicenseCredentials).IsRequired();
            _ = builder.Property(e => e.JoinedAt).IsRequired();
            _ = builder.Property(e => e.ApprovedByUserId);
            _ = builder.Property(e => e.ApprovedAt);
            _ = builder.Property(e => e.RemovedAt);
            _ = builder.Property(e => e.StatusReason).HasMaxLength(500);
            _ = builder.Property(e => e.Version).IsRequired().HasDefaultValue(1).IsConcurrencyToken();
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            // Unique filtered active/pending/suspended membership per (NetworkId, TenantIdValue).
            // Removed (4) rows are retained for history; rejoining creates a new PendingApproval row.
            _ = builder.HasIndex(e => new { e.NetworkId, e.TenantIdValue })
                .IsUnique()
                .HasFilter("\"Status\" IN (1, 2, 3)")
                .HasDatabaseName("UX_PartnerNetworkTenants_Active_Network_Tenant");

            _ = builder.HasIndex(e => new { e.TenantIdValue, e.Status })
                .HasDatabaseName("IX_PartnerNetworkTenants_Tenant_Status");
        }
    }
}
