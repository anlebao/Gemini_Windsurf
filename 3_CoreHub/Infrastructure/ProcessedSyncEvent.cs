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
        public string Subject { get; set; } = string.Empty;
        public string EventType { get; set; } = string.Empty;
        public string? RoutingKey { get; set; }
        public DateTime ProcessedAt { get; set; }
    }
}
