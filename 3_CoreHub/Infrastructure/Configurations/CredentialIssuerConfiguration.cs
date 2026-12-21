using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5A: CredentialIssuer — platform-level issuer trust registry (PG-only).</summary>
    public class CredentialIssuerConfiguration : IEntityTypeConfiguration<CredentialIssuer>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CredentialIssuer> builder)
        {
            _ = builder.ToTable("CredentialIssuers");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = CredentialIssuerId.Value; VO is never a DB column.
            _ = builder.Ignore(e => e.CredentialIssuerId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.IssuerType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.TrustLevel).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.TenantIdValue);
            _ = builder.Property(e => e.DisplayName).IsRequired().HasMaxLength(120);
            _ = builder.Property(e => e.LegalName).HasMaxLength(200);
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.CreatedByUserId).IsRequired();
            _ = builder.Property(e => e.ReviewedByUserId);
            _ = builder.Property(e => e.ReviewedAt);
            _ = builder.Property(e => e.ReviewNote).HasMaxLength(300);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.TenantIdValue, e.IssuerType, e.Status })
                .HasDatabaseName("IX_CredentialIssuers_Tenant_Type_Status");

            // At most 1 Active issuer per (IssuerType, TenantIdValue) for tenant-scoped issuers.
            _ = builder.HasIndex(e => new { e.IssuerType, e.TenantIdValue })
                .IsUnique()
                .HasFilter("\"Status\" = 2 AND \"TenantIdValue\" IS NOT NULL")
                .HasDatabaseName("UX_CredentialIssuers_Active_TenantType");

            // At most 1 Active Platform issuer (IssuerType = 1, Status = 2).
            _ = builder.HasIndex(e => e.IssuerType)
                .IsUnique()
                .HasFilter("\"Status\" = 2 AND \"IssuerType\" = 1")
                .HasDatabaseName("UX_CredentialIssuers_Active_Platform");
        }
    }
}
