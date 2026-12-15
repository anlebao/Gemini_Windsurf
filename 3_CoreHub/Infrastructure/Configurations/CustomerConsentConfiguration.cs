using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.CoreHub.Infrastructure.DataProtection;
using VanAn.CoreHub.Infrastructure.ValueConverters;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR1A: append-only CustomerConsent ledger — PG-only, platform-level.
    /// CustomerId is a logical Guid reference (NO FK to Customers). PurposeId is the only
    /// database FK and is Restrict because catalog rows are legal evidence.
    /// </summary>
    public class CustomerConsentConfiguration : IEntityTypeConfiguration<CustomerConsent>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CustomerConsent> builder)
        {
            _ = builder.ToTable("CustomerConsents");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = CustomerConsentId.Value; business key is never a DB column.
            _ = builder.Ignore(e => e.CustomerConsentId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.PurposeId).IsRequired();
            _ = builder.Property(e => e.Purpose).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.PurposeVersion).IsRequired();
            _ = builder.Property(e => e.ScopeTenantId);
            _ = builder.Property(e => e.EventType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.EventAt).IsRequired();
            _ = builder.Property(e => e.Source).HasConversion<int>().IsRequired();

            // PII/evidence at rest. Plaintext domain limit is 500; ciphertext is larger,
            // so the provider column uses 2000. Never use this column in equality predicates.
            _ = builder.Property(e => e.EvidenceReference)
                .HasMaxLength(2000)
                .HasConversion(new EncryptedStringConverter(
                    DataProtectionProviderAccessor.CreateProtector("CustomerConsent.EvidenceReference")));

            _ = builder.Property(e => e.IdempotencyKey).HasMaxLength(100);
            _ = builder.Property(e => e.CorrelationId);
            _ = builder.Property(e => e.RevokedConsentId);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasOne<ConsentPurpose>()
                .WithMany()
                .HasForeignKey(e => e.PurposeId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.CustomerId, e.Purpose, e.ScopeTenantId, e.EventAt })
                .IsDescending(false, false, false, true)
                .HasDatabaseName("IX_CustomerConsents_Customer_Purpose_Scope_EventAt");
            _ = builder.HasIndex(e => new { e.CustomerId, e.Purpose, e.EventAt })
                .IsDescending(false, false, true)
                .HasDatabaseName("IX_CustomerConsents_Customer_Purpose_EventAt");
            // PostgreSQL 15+: NULLS NOT DISTINCT is required because global consent uses
            // ScopeTenantId=NULL; without it PG would allow duplicate idempotency keys for
            // global rows. The annotation is Npgsql-specific and is ignored by SQLite tests.
            _ = builder.HasIndex(e => new { e.CustomerId, e.Purpose, e.ScopeTenantId, e.IdempotencyKey })
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL")
                .HasDatabaseName("UX_CustomerConsents_Idempotency")
                .AreNullsDistinct(false);
        }
    }
}
