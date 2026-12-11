using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// DV-1 (2026-12-10): EF Core configuration cho CustomerIdentityDocument (vault).
    /// PG-only (Gateway source of truth), Ignore trong ShopERPDbContext.
    ///
    /// TenantId = PlatformIds.PlatformTenant (pseudo …c1e1) — KHÔNG FK Tenants
    /// (precedent BusinessRegistrationCase pre-tenant). CustomerId = logical FK
    /// (plain Guid + index — precedent LinkedTenantId).
    ///
    /// Dedup: unique (CustomerId, Sha256) filtered WHERE Sha256 IS NOT NULL —
    /// cùng file upload lại → trả entry cũ (tiết kiệm storage + review).
    ///
    /// Auto-discovered via ApplyConfigurationsFromAssembly trong VanAnDbContext.OnModelCreating.
    /// </summary>
    public class CustomerIdentityDocumentConfiguration : IEntityTypeConfiguration<CustomerIdentityDocument>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CustomerIdentityDocument> builder)
        {
            builder.ToTable("CustomerIdentityDocuments");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.DocType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.R2Key).IsRequired().HasMaxLength(500);
            _ = builder.Property(e => e.Sha256).HasMaxLength(128);
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.VerifiedByUserId);
            _ = builder.Property(e => e.VerifiedAt);
            _ = builder.Property(e => e.ReviewNote).HasMaxLength(500);
            _ = builder.Property(e => e.SourceFlow).IsRequired().HasMaxLength(50);
            _ = builder.Property(e => e.SourceRefId);
            _ = builder.Property(e => e.ConsentVersion).HasMaxLength(50);
            _ = builder.Property(e => e.FileName).HasMaxLength(300);
            _ = builder.Property(e => e.ContentType).HasMaxLength(100);
            _ = builder.Property(e => e.FileSizeBytes);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            // Dedup enforce ở service level (chỉ match doc còn dùng được) — index
            // KHÔNG unique: doc Rejected/Superseded/deleted giữ nguyên sha256 cho
            // audit, và re-upload cùng file phải tạo được entry mới. Index chỉ
            // tăng tốc tra cứu dedup. Filtered: bỏ qua null hash.
            _ = builder.HasIndex(e => new { e.CustomerId, e.Sha256 })
                .HasFilter("\"Sha256\" IS NOT NULL")
                .HasDatabaseName("IX_CustomerIdentityDocuments_Customer_Sha256");
            _ = builder.HasIndex(e => new { e.CustomerId, e.DocType, e.Status })
                .HasDatabaseName("IX_CustomerIdentityDocuments_Customer_Type_Status");
        }
    }
}
