using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR1A: ConsentPurpose versioned catalog — PG-only, platform-level.
    /// Auto-discovered by VanAnDbContext; explicitly Ignored in ShopERPDbContext.
    /// </summary>
    public class ConsentPurposeConfiguration : IEntityTypeConfiguration<ConsentPurpose>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<ConsentPurpose> builder)
        {
            _ = builder.ToTable("ConsentPurposes");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: constructor syncs Id = ConsentPurposeId.Value; business key is never a DB column.
            _ = builder.Ignore(e => e.ConsentPurposeId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.Purpose).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Version).IsRequired();
            _ = builder.Property(e => e.TitleVi).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.DescriptionVi).IsRequired().HasMaxLength(2000);
            _ = builder.Property(e => e.LegalBasis).IsRequired().HasMaxLength(300);
            _ = builder.Property(e => e.IsSensitive).IsRequired();
            _ = builder.Property(e => e.IsRequiredForPriority).IsRequired();
            _ = builder.Property(e => e.IsActive).IsRequired();
            _ = builder.Property(e => e.EffectiveFrom).IsRequired();
            _ = builder.Property(e => e.EffectiveTo);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.Purpose, e.Version })
                .IsUnique()
                .HasDatabaseName("UX_ConsentPurposes_Purpose_Version");
            _ = builder.HasIndex(e => new { e.Purpose, e.IsActive, e.EffectiveFrom })
                .HasDatabaseName("IX_ConsentPurposes_Active_Effective");
        }
    }
}
