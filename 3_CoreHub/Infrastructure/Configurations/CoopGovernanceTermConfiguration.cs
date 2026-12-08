using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): EF config cho CoopGovernanceTerm —
    /// nhiệm kỳ quản trị HTX (Đ60–Đ62). PG-only.
    /// </summary>
    public class CoopGovernanceTermConfiguration : IEntityTypeConfiguration<CoopGovernanceTerm>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopGovernanceTerm> builder)
        {
            builder.ToTable("CoopGovernanceTerms",
                t => t.HasCheckConstraint("CK_CoopGovernanceTerms_Dates",
                    "\"EndDate\" IS NULL OR \"EndDate\" > \"StartDate\""));

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.Name).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.StartDate).IsRequired();
            _ = builder.Property(e => e.EndDate);
            _ = builder.Property(e => e.ResolutionRef).HasMaxLength(200);
            _ = builder.Property(e => e.ClosedAt);

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => e.TenantId).HasDatabaseName("IX_CoopGovernanceTerms_TenantId");
        }
    }
}
