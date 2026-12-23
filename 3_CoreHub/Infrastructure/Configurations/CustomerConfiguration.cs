using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.CoreHub.Infrastructure.DataProtection;
using VanAn.CoreHub.Infrastructure.ValueConverters;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// EF Core configuration for Customer entity
    /// </summary>
    public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
    {
        public void Configure(EntityTypeBuilder<Customer> builder)
        {
            // Primary key
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: CustomerId is synced to Id in constructor (Id = CustomerId.Value).
            // Ignore — no separate DB column. Code reads entity.Id, not entity.CustomerId.Value.
            _ = builder.Ignore(e => e.CustomerId);

            // Property configurations
            _ = builder.Property(e => e.FullName)
                .IsRequired()
                .HasMaxLength(200);

            // Wave 2: PII encryption for PhoneNumber and Email
            _ = builder.Property(e => e.PhoneNumber)
                .IsRequired()
                .HasMaxLength(500)
                .HasConversion(new EncryptedStringConverter(
                    DataProtectionProviderAccessor.CreateProtector("Customer.PhoneNumber")));

            // PHONE-HASH: deterministic lookup key (HMAC tail-9) — non-unique index vì
            // cùng 1 người có thể có nhiều customer rows cross-tenant.
            _ = builder.Property(e => e.PhoneNumberHash).HasMaxLength(64);
            _ = builder.HasIndex(e => e.PhoneNumberHash);

            _ = builder.Property(e => e.Email)
                .HasMaxLength(500)
                .HasConversion(new EncryptedStringConverter(
                    DataProtectionProviderAccessor.CreateProtector("Customer.Email")));

            _ = builder.Property(e => e.CustomerTier)
                .IsRequired()
                .HasMaxLength(20);

            // NO HasDefaultValue here: it would mark the property ValueGenerated.OnAdd, and EF
            // omits values equal to the CLR default (IdentityLevel.Guest = 0) from INSERTs —
            // the DB then stores Social and guest stubs can never persist as Guest.
            // The Customer ctor already defaults to Social; existing DBs keep their
            // DEFAULT constraint (harmless fallback for raw inserts).
            _ = builder.Property(e => e.IdentityLevel)
                .IsRequired()
                .HasConversion<int>();

            _ = builder.Property(e => e.TotalSpent)
                .HasPrecision(18, 2);

            _ = builder.Property(e => e.DeviceId);

            // ATRS-3 (2026-11-15): TokenVersion — token revocation (additive int)
            _ = builder.Property(e => e.TokenVersion);

            // PU3: email opt-in — flag + timestamp (không mã hóa, không PII nhạy)
            _ = builder.Property(e => e.EmailOptIn);
            _ = builder.Property(e => e.EmailOptInAt);

            // Customer Context CC-W1 (2026-12-02): danh xưng có nguồn gốc.
            // NameConfirmedAt/By map tự động (không cần cấu hình).
            _ = builder.Property(e => e.PreferredName)
                .HasMaxLength(50);

            _ = builder.Property(e => e.Salutation)
                .HasMaxLength(10);

            _ = builder.Property(e => e.NameSource)
                .HasConversion<int>();

            _ = builder.Property(e => e.NicknamePublic);

            // PR1D: Priority opt-in flags — nullable (null = false cho legacy rows, không backfill)
            _ = builder.Property(e => e.PriorityEnabled).IsRequired(false);
            _ = builder.Property(e => e.PriorityMode).IsRequired(false);
            _ = builder.Property(e => e.MinorRestricted).IsRequired(false);

            // TenantId converter
            _ = builder.Property(e => e.TenantId)
                .IsRequired();

            // Soft delete query filter
            _ = builder.HasQueryFilter(e => !e.IsDeleted);

            // Navigation property: Orders - REMOVED
            // Relationship configuration moved to OrderConfiguration.cs to avoid duplicate EF Core configuration
            // OrderConfiguration defines the complete relationship with both navigation properties
            // (HasOne(o => o.Customer).WithMany(c => c.Orders))

            // Navigation property: LoyaltyRewards - REMOVED
            // Relationship configured in LoyaltyRewardsConfiguration.cs (one-to-one)
            // This prevents SQLite schema generation errors

            // Indexes
            _ = builder.HasIndex(e => e.DeviceId);
            _ = builder.HasIndex(e => new { e.TenantId, e.DeviceId });
        }
    }
}
