using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR6A: PriorityPlanCatalog — global entity (TenantId.Empty, KHÔNG IMustHaveTenant —
    /// không tenant filter, theo precedent PriorityMembership/PrioritySubscription).
    /// Single-identity pattern: BusinessKey VO ignored, Id = PK duy nhất.
    /// </summary>
    public class PriorityPlanCatalogConfiguration : IEntityTypeConfiguration<PriorityPlanCatalog>
    {
        public void Configure(EntityTypeBuilder<PriorityPlanCatalog> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityPlanCatalogId);
            _ = builder.Property(e => e.Code).HasMaxLength(50).IsRequired();
            _ = builder.Property(e => e.NameVi).HasMaxLength(100).IsRequired();
            _ = builder.Property(e => e.DurationDays).IsRequired();
            _ = builder.Property(e => e.PriceVnd).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.AutoRenew).IsRequired();
            _ = builder.Property(e => e.IsActive).IsRequired();
            _ = builder.HasIndex(e => e.Code).IsUnique();
            // PR7A (SRS v2.3 §4.4): TenantId.Empty = platform, {shop} = silo — picker group/filter per tenant.
            _ = builder.HasIndex(e => new { e.TenantId, e.IsActive });
        }
    }
}
