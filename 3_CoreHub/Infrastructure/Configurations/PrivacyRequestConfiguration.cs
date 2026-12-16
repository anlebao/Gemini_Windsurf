using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.CoreHub.Infrastructure.DataProtection;
using VanAn.CoreHub.Infrastructure.ValueConverters;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR1C: PrivacyRequest — PG-only, platform-level (TenantId = PlatformIds.PlatformTenant).
    /// CustomerId is a logical Guid reference (NO FK to Customers).
    /// CustomerNote/ResolutionNotes/LegalHoldSummary are PII-bearing free text — encrypted
    /// at rest; plaintext domain limit is 1000, ciphertext column is 4000.
    /// </summary>
    public class PrivacyRequestConfiguration : IEntityTypeConfiguration<PrivacyRequest>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<PrivacyRequest> builder)
        {
            _ = builder.ToTable("PrivacyRequests");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = PrivacyRequestId.Value; business key is never a DB column.
            _ = builder.Ignore(e => e.PrivacyRequestId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.Type).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Outcome).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.RequestedAt).IsRequired();
            _ = builder.Property(e => e.DueAt).IsRequired();
            _ = builder.Property(e => e.StartedReviewAt);
            _ = builder.Property(e => e.CompletedAt);
            _ = builder.Property(e => e.CancelledAt);

            // PII at rest — never use these columns in equality predicates.
            _ = builder.Property(e => e.CustomerNote)
                .HasMaxLength(4000)
                .HasConversion(new EncryptedStringConverter(
                    DataProtectionProviderAccessor.CreateProtector("PrivacyRequest.CustomerNote")));
            _ = builder.Property(e => e.ResolutionNotes)
                .HasMaxLength(4000)
                .HasConversion(new EncryptedStringConverter(
                    DataProtectionProviderAccessor.CreateProtector("PrivacyRequest.ResolutionNotes")));
            _ = builder.Property(e => e.LegalHoldSummary)
                .HasMaxLength(4000)
                .HasConversion(new EncryptedStringConverter(
                    DataProtectionProviderAccessor.CreateProtector("PrivacyRequest.LegalHoldSummary")));

            _ = builder.Property(e => e.AssignedToUserId);
            _ = builder.Property(e => e.IdempotencyKey).HasMaxLength(100);
            _ = builder.Property(e => e.CorrelationId);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.CustomerId, e.RequestedAt })
                .IsDescending(false, true)
                .HasDatabaseName("IX_PrivacyRequests_Customer_RequestedAt");
            _ = builder.HasIndex(e => new { e.Status, e.DueAt })
                .HasDatabaseName("IX_PrivacyRequests_Status_DueAt");
            // PostgreSQL 15+: NULLS NOT DISTINCT so a repeated (CustomerId,Type,key) always
            // maps to one request row; ignored by SQLite tests.
            _ = builder.HasIndex(e => new { e.CustomerId, e.Type, e.IdempotencyKey })
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL")
                .HasDatabaseName("UX_PrivacyRequests_Customer_Type_Idempotency")
                .AreNullsDistinct(false);
        }
    }
}
