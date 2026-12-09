using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CommunityAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// CE-2.5 (2026-12-09): EF Core configuration cho CollaboratorJoinRequest.
    /// PG-only (Gateway source of truth). ShopERP SQLite ignores entity qua contract-only DbSet.
    /// Auto-discovered via ApplyConfigurationsFromAssembly trong VanAnDbContext.OnModelCreating.
    /// </summary>
    public class CollaboratorJoinRequestConfiguration : IEntityTypeConfiguration<CollaboratorJoinRequest>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CollaboratorJoinRequest> builder)
        {
            builder.ToTable("CollaboratorJoinRequests");

            _ = builder.HasKey(e => e.Id);

            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.DesiredRole).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Note).HasMaxLength(500);
            _ = builder.Property(e => e.SubmittedAt);
            _ = builder.Property(e => e.ReviewedByUserId);
            _ = builder.Property(e => e.ReviewedAt);
            _ = builder.Property(e => e.RejectionReason).HasMaxLength(1000);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            // FKs — tenant đích + customer xin làm cộng tác viên (Restrict: audit không xóa cứng).
            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne<Customer>()
                .WithMany()
                .HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            _ = builder.HasIndex(e => new { e.TenantId, e.Status })
                .HasDatabaseName("IX_CollaboratorJoinRequests_Tenant_Status");
            _ = builder.HasIndex(e => e.CustomerId)
                .HasDatabaseName("IX_CollaboratorJoinRequests_CustomerId");

            // Race-safe duplicate guard: chỉ 1 active review (Draft=0/Submitted=1)
            // per (tenant, customer, desired role). Rejected/Approved có thể nộp lại.
            _ = builder.HasIndex(e => new { e.TenantId, e.CustomerId, e.DesiredRole })
                .IsUnique()
                .HasFilter("\"Status\" IN (0, 1)")
                .HasDatabaseName("UX_CollaboratorJoinRequests_ActiveReview");
        }
    }
}
