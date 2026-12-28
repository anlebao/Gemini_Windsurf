using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR3B: PriorityMembership + PrioritySubscription — global entities (TenantId.Empty,
    /// KHÔNG filter theo tenant: membership là Customer × global level, SRS §4.2).
    /// Single-identity pattern: BusinessKey VOs ignored, Id = PK duy nhất.
    /// </summary>
    public class PriorityMembershipConfiguration : IEntityTypeConfiguration<PriorityMembership>
    {
        public void Configure(EntityTypeBuilder<PriorityMembership> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityMembershipId);
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.Level).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.StartedAt).IsRequired();
            _ = builder.Property(e => e.LastLevelChangedAt).IsRequired();
            _ = builder.HasIndex(e => e.CustomerId).IsUnique();
        }
    }

    public class PrioritySubscriptionConfiguration : IEntityTypeConfiguration<PrioritySubscription>
    {
        public void Configure(EntityTypeBuilder<PrioritySubscription> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PrioritySubscriptionId);
            _ = builder.Property(e => e.MembershipId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.Period).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.PriceVnd).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.AutoRenew).IsRequired();
            _ = builder.Property(e => e.CancelReason).HasMaxLength(500);
            // PR7A (SRS v2.3 §4.6): silo sub scope — null = platform.
            _ = builder.Property(e => e.ScopedTenantId);
            _ = builder.HasIndex(e => e.ScopedTenantId); // per-tenant sub queries
            _ = builder.Property(e => e.Version).IsRequired().IsConcurrencyToken();
            _ = builder.HasIndex(e => e.MembershipId);
            _ = builder.HasIndex(e => e.CustomerId);
            // 1 subscription "mở" (Pending/Active/Grace) mỗi membership — Cancelled/Expired
            // được phép nhiều (history append-only). Partial index chạy trên cả PG + SQLite.
            _ = builder.HasIndex(e => e.MembershipId).IsUnique()
                .HasFilter("\"Status\" IN (0,1,2)");
        }
    }
}
