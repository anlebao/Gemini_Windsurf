using System.Text.Json;
using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain
{
    /// <summary>
    /// Outbox Message entity for reliable event publishing
    /// Implements atomic transaction pattern with orders
    /// </summary>
    public sealed class OutboxMessage : BaseEntity
    {
        private static readonly JsonSerializerOptions s_jsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public string EventType { get; private set; } = string.Empty;
        public string Payload { get; private set; } = string.Empty;
        public DateTime OccurredOn { get; private set; }
        public DateTime? ProcessedOn { get; private set; }
        public int RetryCount { get; private set; }
        public string? LastError { get; private set; }
        public DateTime? NextRetryAt { get; private set; }

        private OutboxMessage() { }

        /// <summary>
        /// Creates new outbox message with event data
        /// </summary>
        public static OutboxMessage Create(string eventType, object payload)
        {
            return new OutboxMessage
            {
                Id = Guid.NewGuid(),
                EventType = eventType,
                Payload = JsonSerializer.Serialize(payload, s_jsonOptions),
                OccurredOn = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            };
        }

        /// <summary>
        /// Marks message as successfully processed
        /// </summary>
        public void MarkAsProcessed()
        {
            ProcessedOn = DateTime.UtcNow;
            NextRetryAt = null;
            LastError = null;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Marks message as failed with retry schedule
        /// </summary>
        public void MarkAsFailed(string error)
        {
            RetryCount++;
            LastError = error;

            // Exponential backoff: 1, 2, 4, 8, 16 minutes
            double delayMinutes = Math.Min(60, Math.Pow(2, RetryCount));
            NextRetryAt = DateTime.UtcNow.AddMinutes(delayMinutes);
            UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Event type constants for type safety
    /// </summary>
    public static class EventTypes
    {
        public const string OrderCompleted = "OrderCompleted";
        public const string AccountingEntryCreated = "AccountingEntryCreated";
        public const string HKDBooksGenerated = "HKDBooksGenerated";
        public const string LoyaltyPointsChanged = "LoyaltyPointsChanged";
        // Loyalty Points Integrity (Batch 1): PG→SQLite mirror sync event.
        // NatsSyncWorker normalizes to "loyalty.changed" + RoutingKey → subject
        // "vanan.cloud.loyalty.changed.{customerDeviceId}" — matches LoyaltySyncSubscriber wildcard.
        public const string LoyaltyChanged = "LoyaltyChanged";
        // #185-3: ShopERP→PG shop feature settings sync event.
        // NatsSyncWorker (ShopERP) publishes "vanan.shoperp.shop.feature.settings.changed" →
        // Gateway DataSyncSubscriber upserts the PG ShopFeatureSettings row (closes the
        // SQLite→PG config drift: toggles edited in /settings/shop-features never reached
        // the Gateway-side order flow readers — estimate/banner/award).
        public const string ShopFeatureSettingsChanged = "ShopFeatureSettingsChanged";

        // PR1A (VanAn Priority consent engine): platform-level PG events. Additive only —
        // do not rename/reorder existing constants consumed by NatsSyncWorker/subscribers.
        public const string ConsentGranted = "ConsentGranted";
        public const string ConsentRevoked = "ConsentRevoked";
        public const string SharingGrantCreated = "SharingGrantCreated";
        public const string SharingGrantRevoked = "SharingGrantRevoked";

        // PR1C (VanAn Priority privacy rights): platform-level PG events. Additive only.
        public const string PrivacyRequestCreated = "PrivacyRequestCreated";
        public const string PrivacyRequestCompleted = "PrivacyRequestCompleted";

        // PR2A (VanAn Priority visit session): ShopERP SQLite → NATS events.
        // BuildSubject("PriorityCheckInCompleted","shoperp") → vanan.shoperp.priority.check.in.completed
        // BuildSubject("PrioritySessionEnded","shoperp")     → vanan.shoperp.priority.session.ended
        public const string PriorityCheckInCompleted = "PriorityCheckInCompleted";
        public const string PrioritySessionEnded = "PrioritySessionEnded";

        // PR2B: durable access-audit hook — staff viewed a customer mini-profile.
        // Payload: sessionId/staffUserId/tenantId/customerId/categoriesReturned/occurredAtUtc.
        // NOT a finished audit — PR1C privacy pipeline is the consumer (card §4.5 step 5).
        // BuildSubject → vanan.shoperp.priority.profile.viewed
        public const string PriorityProfileViewed = "PriorityProfileViewed";

        // PR2C: access-audit — staff quét presentation pass của khách (check-in capability).
        // Payload: staffUserId/tenantId/sessionId/passNonceHash/occurredAtUtc — KHÔNG token.
        // BuildSubject → vanan.shoperp.priority.presentation.pass.scanned
        public const string PriorityPresentationPassScanned = "PriorityPresentationPassScanned";

        // PR2F (SRS AC-04/§7.3): customer tắt Priority Mode → ShopERP đóng active sessions.
        // Payload: customerId/tenantId/occurredAtUtc. Platform-level PG event (prefix "cloud").
        // BuildSubject → vanan.cloud.priority.mode.off
        public const string PriorityModeOff = "PriorityModeOff";

        // PR2D (service fee): ShopERP-canonical TenantPriorityConfig → up-sync PG replica
        // cho Gateway checkout. Payload: { tenantId, config: {id,mode,percent,fixedVnd,
        // effectiveFrom,effectiveTo,version,changedByUserId}, closedIds:[...] }.
        // BuildSubject → vanan.shoperp.priority.config.changed
        public const string PriorityConfigChanged = "PriorityConfigChanged";

        // PR2E (VIP rank): rank đổi sau recompute → notify + audit trail.
        // Payload: { eventId, tenantId, customerId, oldRank, newRank,
        // rankConfigVersion, points, occurredAtUtc }.
        // BuildSubject → vanan.shoperp.vip.rank.changed
        public const string VIPRankChanged = "VIPRankChanged";

        // PR3B (membership/subscription): level/status membership đổi (upgrade, downgrade
        // sau grace, expire) → consumers hiển thị/gate. Payload: { eventId, customerId,
        // membershipId, oldLevel, newLevel, status, occurredAtUtc }.
        // BuildSubject → vanan.shoperp.priority.membership.changed
        public const string PriorityMembershipChanged = "PriorityMembershipChanged";

        // PR3B: payment subscription confirm → hook point cho e-invoice obligation
        // (D-LEGAL.4 — OQ-4 mẫu hóa đơn chờ kế toán chốt trước khi thu thật).
        // Payload: { eventId, customerId, subscriptionId, gatewayPaymentId, amountVnd,
        // period, occurredAtUtc }.
        // BuildSubject → vanan.shoperp.priority.subscription.paid
        public const string PrioritySubscriptionPaid = "PrioritySubscriptionPaid";
    }
}
