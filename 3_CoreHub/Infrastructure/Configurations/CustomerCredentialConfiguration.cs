using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5A: CustomerCredential — current credential status row (PG-only, platform-level).</summary>
    public class CustomerCredentialConfiguration : IEntityTypeConfiguration<CustomerCredential>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CustomerCredential> builder)
        {
            _ = builder.ToTable("CustomerCredentials");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = CustomerCredentialId.Value; VO is never a DB column.
            _ = builder.Ignore(e => e.CustomerCredentialId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.IssuerId).IsRequired();
            _ = builder.Property(e => e.CredentialType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.IssuedAt).IsRequired();
            _ = builder.Property(e => e.ExpiresAt);
            _ = builder.Property(e => e.SourceMemberId);
            _ = builder.Property(e => e.MetadataJson).HasMaxLength(1000);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.CustomerId, e.CredentialType, e.Status })
                .HasDatabaseName("IX_CustomerCredentials_Customer_Type_Status");

            // At most 1 Active credential per (CustomerId, CredentialType, IssuerId).
            _ = builder.HasIndex(e => new { e.CustomerId, e.CredentialType, e.IssuerId })
                .IsUnique()
                .HasFilter("\"Status\" = 1")
                .HasDatabaseName("UX_CustomerCredentials_Active_CustomerTypeIssuer");
        }
    }
}
