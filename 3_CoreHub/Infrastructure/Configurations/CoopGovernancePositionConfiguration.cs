using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): EF config cho CoopGovernancePosition —
    /// chức danh quản trị theo nhiệm kỳ (Luật HTX 2023 Đ62).
    /// CHECK: party exactly-one + ExternalName chỉ khi Role=Director (3 = enum ordinal).
    /// </summary>
    public class CoopGovernancePositionConfiguration : IEntityTypeConfiguration<CoopGovernancePosition>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CoopGovernancePosition> builder)
        {
            builder.ToTable("CoopGovernancePositions",
                t =>
                {
                    t.HasCheckConstraint("CK_CoopPositions_SingleParty",
                        "(\"MemberId\" IS NULL) <> (\"ExternalName\" IS NULL)");
                    // Đ62.2a: chỉ Director (3) được thuê ngoài.
                    t.HasCheckConstraint("CK_CoopPositions_ExternalOnlyDirector",
                        "\"Role\" = 3 OR \"ExternalName\" IS NULL");
                });

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.TermId).IsRequired();
            _ = builder.Property(e => e.Role).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.MemberId);
            _ = builder.Property(e => e.ExternalName).HasMaxLength(200);
            _ = builder.Property(e => e.AppointedAt).IsRequired();
            _ = builder.Property(e => e.EndedAt);
            _ = builder.Property(e => e.EndReason).HasMaxLength(500);

            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<CoopGovernanceTerm>()
                .WithMany()
                .HasForeignKey(e => e.TermId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<Member>()
                .WithMany()
                .HasForeignKey(e => e.MemberId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => e.TermId).HasDatabaseName("IX_CoopPositions_TermId");
            _ = builder.HasIndex(e => new { e.TenantId, e.MemberId }).HasDatabaseName("IX_CoopPositions_TenantMember");
        }
    }
}
