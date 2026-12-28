namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// PA-7 (edge cell write-path): ingest-side idempotency record.
    /// One row per outbox eventId consumed from NATS — the PK itself is the dedup
    /// guard: a second delivery of the same eventId hits a unique violation and is
    /// skipped (but still re-ACKed, since the cell may have missed the first ACK).
    /// Not a business entity — pure sync infrastructure, mirrors OutboxMessage.
    /// </summary>
    public sealed class ProcessedSyncEvent
    {
        /// <summary>Outbox event id (OutboxMessage.Id on the publishing box).</summary>
        public Guid EventId { get; set; }

        /// <summary>
        /// Subscriber consumer group — dedupe phải scoped theo subscriber vì NHIỀU subscriber
        /// độc lập (DataSync, notification, concierge-revocation…) cùng consume 1 eventId cho
        /// mục đích khác nhau. PK đơn EventId gây 2 bug: (a) subscriber B thấy row của A →
        /// skip xử lý của chính mình (silent drop); (b) race insert → duplicate key crash.
        /// Rows cũ trước migration có Subscriber='' (legacy, không bao giờ collide).
        /// </summary>
        public string Subscriber { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string EventType { get; set; } = string.Empty;
        public string? RoutingKey { get; set; }
        public DateTime ProcessedAt { get; set; }
    }
}
