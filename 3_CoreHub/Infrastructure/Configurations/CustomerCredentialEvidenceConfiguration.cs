using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5A: CustomerCredentialEvidence — link between credential and vault document (PG-only).</summary>
    public class CustomerCredentialEvidenceConfiguration : IEntityTypeConfiguration<CustomerCredentialEvidence>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CustomerCredentialEvidence> builder)
        {
            _ = builder.ToTable("CustomerCredentialEvidences");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY
            _ = builder.Ignore(e => e.CustomerCredentialEvidenceId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CredentialId).IsRequired();
            _ = builder.Property(e => e.VaultDocumentId).IsRequired();
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.CredentialId)
                .HasDatabaseName("IX_CustomerCredentialEvidences_CredentialId");
            _ = builder.HasIndex(e => e.VaultDocumentId)
                .HasDatabaseName("IX_CustomerCredentialEvidences_VaultDocumentId");
            _ = builder.HasIndex(e => new { e.CredentialId, e.VaultDocumentId })
                .IsUnique()
                .HasDatabaseName("UX_CustomerCredentialEvidences_Cred_Doc");
        }
    }
}
