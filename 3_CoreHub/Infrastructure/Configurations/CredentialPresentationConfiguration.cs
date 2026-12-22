using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5A: CredentialPresentation — one-time partner verification token (hash-only, PG-only).</summary>
    public class CredentialPresentationConfiguration : IEntityTypeConfiguration<CredentialPresentation>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CredentialPresentation> builder)
        {
            _ = builder.ToTable("CredentialPresentations");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY
            _ = builder.Ignore(e => e.CredentialPresentationId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.TargetTenantId).IsRequired();
            _ = builder.Property(e => e.CodeHash).IsRequired().HasMaxLength(128);
            _ = builder.Property(e => e.CredentialIdsJson).IsRequired().HasMaxLength(2000);
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ExpiresAt).IsRequired();
            _ = builder.Property(e => e.ConsumedAt);
            _ = builder.Property(e => e.ConsumedByUserId);
            _ = builder.Property(e => e.ConsentEvidenceReference).IsRequired().HasMaxLength(100);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.CodeHash)
                .IsUnique()
                .HasDatabaseName("UX_CredentialPresentations_CodeHash");
            _ = builder.HasIndex(e => new { e.CustomerId, e.Status })
                .HasDatabaseName("IX_CredentialPresentations_Customer_Status");
        }
    }
}
