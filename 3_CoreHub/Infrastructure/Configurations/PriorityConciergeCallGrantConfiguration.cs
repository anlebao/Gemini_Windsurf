using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR4A: PriorityConciergeCallGrant — tenant-scoped grant (TenantId = session tenant).
    /// Enum stored as int (SQL verifier contract: g."Status" = 1 ⇔ Active).
    /// Partial unique index: 1 grant Active mỗi (session, caller, direction, media, escalation).
    /// </summary>
    public class PriorityConciergeCallGrantConfiguration : IEntityTypeConfiguration<PriorityConciergeCallGrant>
    {
        public void Configure(EntityTypeBuilder<PriorityConciergeCallGrant> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.PrioritySessionId).IsRequired();
            _ = builder.Property(e => e.ConversationId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.CallerUserId).IsRequired();
            _ = builder.Property(e => e.TargetUserId).IsRequired();
            _ = builder.Property(e => e.Direction).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Media).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.EscalationLevel).IsRequired();
            _ = builder.Property(e => e.RouteReason).HasMaxLength(64).IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ExpiresAt).IsRequired();
            _ = builder.Property(e => e.RevokeReason).HasMaxLength(64);
            _ = builder.HasIndex(e => e.PrioritySessionId);
            _ = builder.HasIndex(e => e.CustomerId);
            _ = builder.HasIndex(e => e.ConversationId);
            // Idempotency + race guard (T4/T5): 1 Active grant per (session, caller, direction, media, level).
            _ = builder.HasIndex(e => new
            {
                e.PrioritySessionId, e.CallerUserId, e.Direction, e.Media, e.EscalationLevel
            }).IsUnique().HasFilter("\"Status\" = 1");
        }
    }
}
