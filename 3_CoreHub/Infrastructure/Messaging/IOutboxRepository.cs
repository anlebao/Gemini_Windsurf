using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Messaging;

/// <summary>
/// IOutboxRepository - Repository for OutboxEvent entities
/// Atomic transaction support for Invoice + Outbox
/// </summary>
public interface IOutboxRepository
{
    /// <summary>
    /// Enqueue outbox event into change tracker (does NOT call SaveChangesAsync).
    /// Caller owns the Unit of Work and must commit the transaction.
    /// </summary>
    Task EnqueueAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Get pending outbox events for processing
    /// </summary>
    Task<List<OutboxEvent>> GetPendingEventsAsync(
        int batchSize = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Mark outbox event as processed
    /// </summary>
    Task MarkAsProcessedAsync(
        Guid outboxEventId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Mark outbox event as failed with retry increment
    /// </summary>
    Task MarkAsFailedAsync(
        Guid outboxEventId,
        string errorDetails,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Get outbox event by ID
    /// </summary>
    Task<OutboxEvent?> GetByIdAsync(
        Guid outboxEventId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// PA-7: events published (Status=Processed) but not yet central-ACKed
    /// (SyncedAt == null) and older than <paramref name="processedBefore"/>.
    /// Resend-until-ACK is the real end-to-end durability mechanism — NATS hops
    /// are transport; the outbox is the store of record.
    /// </summary>
    Task<List<OutboxEvent>> GetUnackedEventsAsync(
        DateTime processedBefore,
        int maxResends,
        int batchSize = 50,
        CancellationToken cancellationToken = default);

    /// <summary>PA-7: central ingest confirmed — stamp SyncedAt (idempotent).</summary>
    Task MarkSyncedAsync(Guid outboxEventId, CancellationToken cancellationToken = default);

    /// <summary>PA-7: bump resend counter after a republish attempt.</summary>
    Task BumpSyncResendAsync(Guid outboxEventId, CancellationToken cancellationToken = default);
}
