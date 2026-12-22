using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PR5A: CustomerCredentialEvent — append-only credential transition history (PG-only).</summary>
    public class CustomerCredentialEventConfiguration : IEntityTypeConfiguration<CustomerCredentialEvent>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CustomerCredentialEvent> builder)
        {
            _ = builder.ToTable("CustomerCredentialEvents");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY
            _ = builder.Ignore(e => e.CustomerCredentialEventId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CredentialId).IsRequired();
            _ = builder.Property(e => e.EventType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ActorUserId);
            _ = builder.Property(e => e.Reason).HasMaxLength(300);
            _ = builder.Property(e => e.MetadataJson).HasMaxLength(1000);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.CredentialId, e.CreatedAt })
                .HasDatabaseName("IX_CustomerCredentialEvents_Credential_CreatedAt");
        }
    }
}
