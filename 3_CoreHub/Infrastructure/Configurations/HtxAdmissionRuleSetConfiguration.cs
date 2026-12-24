using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// HTX Admission Rules (task card: htx_admission_rules — 2026-12-24).
    /// EF Core configuration cho HtxAdmissionRuleSet — PG-only (CoreHub), giống HtxProfile.
    /// Auto-discovered via ApplyConfigurationsFromAssembly.
    /// </summary>
    public class HtxAdmissionRuleSetConfiguration : IEntityTypeConfiguration<HtxAdmissionRuleSet>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<HtxAdmissionRuleSet> builder)
        {
            builder.ToTable("HtxAdmissionRuleSets");
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.AppliesToMembershipType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.RequiredVerificationLevel).HasConversion<int?>();
            _ = builder.Property(e => e.CapitalFeeMustBeSatisfied).IsRequired();
            _ = builder.Property(e => e.AllowedRegions).HasMaxLength(1000);
            _ = builder.Property(e => e.AllowedExpectedRoles).HasMaxLength(500);
            _ = builder.Property(e => e.MaxActiveMembers);
            _ = builder.Property(e => e.EffectiveFrom).IsRequired();
            _ = builder.Property(e => e.IsActive).IsRequired();
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);
            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            _ = builder.HasIndex(e => new { e.TenantId, e.AppliesToMembershipType, e.EffectiveFrom })
                .HasDatabaseName("IX_HtxAdmissionRuleSets_Tenant_Type_Effective");
        }
    }
}
