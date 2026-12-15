using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR1A: SharingGrant operational grants — PG-only, platform-level. CustomerId and
    /// GrantTenantId are logical Guid references (NO database FKs to Customers/Tenants).
    /// Card option 1: unique tuple, reactivate same row after revocation.
    /// </summary>
    public class SharingGrantConfiguration : IEntityTypeConfiguration<SharingGrant>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<SharingGrant> builder)
        {
            _ = builder.ToTable("SharingGrants");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = SharingGrantId.Value; business key is never a DB column.
            _ = builder.Ignore(e => e.SharingGrantId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.GrantTenantId).IsRequired();
            _ = builder.Property(e => e.DataCategory).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.GrantedAt).IsRequired();
            _ = builder.Property(e => e.ExpiresAt);
            _ = builder.Property(e => e.RevokedAt);
            _ = builder.Property(e => e.Source).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.IdempotencyKey).HasMaxLength(100);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.CustomerId, e.GrantTenantId, e.DataCategory })
                .IsUnique()
                .HasDatabaseName("UX_SharingGrants_Customer_Tenant_Category");
            _ = builder.HasIndex(e => new { e.CustomerId, e.Status })
                .HasDatabaseName("IX_SharingGrants_Customer_Status");
            _ = builder.HasIndex(e => new { e.GrantTenantId, e.DataCategory, e.Status })
                .HasDatabaseName("IX_SharingGrants_Tenant_Category_Status");
        }
    }
}
