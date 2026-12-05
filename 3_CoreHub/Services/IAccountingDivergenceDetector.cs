namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T5: state-based divergence detector.
/// Re-derives accounting obligations from committed order state (PaymentStatus=Paid)
/// instead of depending on events/intents that may have been lost in a crash window.
/// The detector is fully stateless — every scan is idempotent and crash-safe.
/// </summary>
public interface IAccountingDivergenceDetector
{
    /// <summary>
    /// Runs one scan cycle: find Paid orders with zero accounting footprint,
    /// requeue durable AccountingPostingRequested intents for them, and emit
    /// AccountingDivergenceAlert events. When central accounting is unreachable
    /// the cycle defers without writing anything (divergence cannot be confirmed).
    /// </summary>
    Task<AccountingDivergenceReport> DetectAndRequeueAsync(CancellationToken cancellationToken = default);
}

/// <summary>Result of one detector scan cycle — used for logging/monitoring and tests.</summary>
public sealed class AccountingDivergenceReport
{
    public int ScannedCount { get; set; }
    public int HealthyCount { get; set; }
    public int AlreadyHealingCount { get; set; }
    public int RequeuedCount { get; set; }
    public int DeferredCount { get; set; }
    public bool AccountingUnreachable { get; set; }
    public List<AccountingDivergenceItem> Divergences { get; } = [];
}

public sealed class AccountingDivergenceItem
{
    public required Guid OrderId { get; init; }
    public required Guid TenantId { get; init; }
    public required string Reason { get; init; }
}
