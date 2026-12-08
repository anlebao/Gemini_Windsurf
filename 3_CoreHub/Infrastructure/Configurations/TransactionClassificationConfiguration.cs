using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-2.1 (2026-12-21): EF config cho TransactionClassification —
    /// append-only classification labels (Đ4.1). PG-only.
    /// Index (TenantId, SourceType, SourceId) cho lookup; partial index IsLatest cho latest-only queries.
    /// </summary>
    public class TransactionClassificationConfiguration : IEntityTypeConfiguration<TransactionClassification>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<TransactionClassification> builder)
        {
            builder.ToTable("TransactionClassifications",
                t => t.HasCheckConstraint("CK_TransactionClassifications_Amounts",
                    "\"Amount\" >= 0 AND \"InternalAmount\" >= 0 AND \"ExternalAmount\" >= 0"));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.SourceType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.SourceId).IsRequired();
            _ = builder.Property(e => e.Label).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Amount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.InternalAmount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.ExternalAmount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.BuyerCustomerId);
            _ = builder.Property(e => e.BuyerMemberId);
            _ = builder.Property(e => e.AgreementRef).HasMaxLength(120);
            _ = builder.Property(e => e.RuleVersion).IsRequired().HasMaxLength(80);
            _ = builder.Property(e => e.ClassifiedAt).IsRequired();
            _ = builder.Property(e => e.IsLatest).IsRequired();
            _ = builder.Property(e => e.SupersedesId);
            _ = builder.Property(e => e.ClassifiedByUserId).IsRequired();

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.TenantId, e.SourceType, e.SourceId })
                .HasDatabaseName("IX_TransactionClassifications_TenantSource");
            _ = builder.HasIndex(e => new { e.TenantId, e.IsLatest })
                .HasDatabaseName("IX_TransactionClassifications_TenantLatest");
        }
    }
}
