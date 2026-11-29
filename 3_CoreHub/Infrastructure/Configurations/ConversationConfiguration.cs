using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// EF Core configuration for Conversation entity (Community Commerce Sprint 0).
    /// Realtime Platform P2 (2026-09-17): uniqueness moved from OrderId to
    /// (TenantId, SubjectType, SubjectId) so a conversation can be keyed by any subject
    /// (Shop, Ticket, Shipment...) — an OrderId-only unique index would collide on the second
    /// non-order conversation in the whole database (all of them carry OrderId = Guid.Empty).
    /// OrderId keeps a plain index: legacy queries still filter by OrderId
    /// (ChatService.GetOrCreateConversationAsync).
    /// </summary>
    public class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
    {
        public void Configure(EntityTypeBuilder<Conversation> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.OrderId).IsRequired();
            _ = builder.Property(e => e.ShipperId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.SubjectType).IsRequired().HasMaxLength(32)
                .HasDefaultValue(RealtimeSubjectType.Order.ToString());
            _ = builder.Property(e => e.SubjectId).IsRequired();
            // I3 handoff bridge: "ai-session:{sid}" link — no index (read per-conversation only).
            _ = builder.Property(e => e.ExternalRef).HasMaxLength(128);
            _ = builder.HasIndex(e => e.OrderId); // legacy lookup path — no longer unique
            // 2026-11-13: per-(shop, customer) threads — CustomerId holds the initiator
            // (customer/guest device id) so a shop can have one conversation per customer.
            _ = builder.HasIndex(e => new { e.TenantId, e.SubjectType, e.SubjectId, e.CustomerId }).IsUnique();
            _ = builder.Property(e => e.TenantId).IsRequired();
        }
    }

    /// <summary>
    /// EF Core configuration for ConversationActionLink (Interaction Ecosystem I4, 2026-11-29):
    /// unique (ConversationId, ActionType, ActionRef) → idempotent create (dedupe returns the
    /// existing row). ConversationId index covers per-thread lookups.
    /// </summary>
    public class ConversationActionLinkConfiguration : IEntityTypeConfiguration<ConversationActionLink>
    {
        public void Configure(EntityTypeBuilder<ConversationActionLink> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.ConversationId).IsRequired();
            _ = builder.Property(e => e.ActionType).IsRequired().HasMaxLength(32);
            _ = builder.Property(e => e.ActionRef).IsRequired().HasMaxLength(128);
            _ = builder.Property(e => e.ActionLabel).HasMaxLength(200);
            _ = builder.Property(e => e.CreatedByParticipantId).IsRequired();
            _ = builder.Property(e => e.CreatedAtUtc).IsRequired();
            _ = builder.HasIndex(e => e.ConversationId);
            _ = builder.HasIndex(e => new { e.ConversationId, e.ActionType, e.ActionRef }).IsUnique();
            _ = builder.Property(e => e.TenantId).IsRequired();
        }
    }
}
