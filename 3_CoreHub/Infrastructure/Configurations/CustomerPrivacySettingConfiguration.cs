using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR1C: CustomerPrivacySetting — one row per customer, PG-only platform-level.
    /// Unique CustomerId enforces the one-row-per-customer contract.
    /// </summary>
    public class CustomerPrivacySettingConfiguration : IEntityTypeConfiguration<CustomerPrivacySetting>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CustomerPrivacySetting> builder)
        {
            _ = builder.ToTable("CustomerPrivacySettings");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = CustomerPrivacySettingId.Value; business key is never a DB column.
            _ = builder.Ignore(e => e.CustomerPrivacySettingId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.HideBasicProfileFromTenants).IsRequired();
            _ = builder.Property(e => e.HideContactInfoFromTenants).IsRequired();
            _ = builder.Property(e => e.HidePreferencesFromTenants).IsRequired();
            _ = builder.Property(e => e.HideCredentialsFromTenants).IsRequired();
            _ = builder.Property(e => e.HideLoyaltySummaryFromTenants).IsRequired();
            _ = builder.Property(e => e.HidePresenceHistoryFromTenants).IsRequired();
            _ = builder.Property(e => e.UpdatedAtUtc).IsRequired();
            _ = builder.Property(e => e.CorrelationId);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.CustomerId)
                .IsUnique()
                .HasDatabaseName("UX_CustomerPrivacySettings_CustomerId");
        }
    }
}
