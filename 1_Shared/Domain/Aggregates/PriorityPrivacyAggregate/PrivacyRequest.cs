using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

/// <summary>
/// PR1C (VanAn Priority — quyền riêng tư): customer privacy rights request with 72h SLA.
/// Platform-level PG-only row: Base TenantId is the platform sentinel; CustomerId is a
/// logical reference (no database FK to Customers).
///
/// Free-text fields (CustomerNote/ResolutionNotes/LegalHoldSummary) may contain PII —
/// they are encrypted at rest by EF configuration and plaintext is limited to 1000 chars.
///
/// State machine: Submitted → UnderReview → Completed | Rejected; Submitted/UnderReview →
/// Cancelled (customer). Final states never transition again; Complete/Reject/Cancel are
/// only valid from open states.
/// </summary>
public class PrivacyRequest : BaseEntity
{
    /// <summary>SLA per PDPD/contract: every request must resolve within 72 hours.</summary>
    public const int SlaHours = 72;

    /// <summary>Remaining ≤12h marks the request as DueSoon (yellow SLA badge).</summary>
    public const int DueSoonThresholdHours = 12;

    public PrivacyRequestId PrivacyRequestId { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public PrivacyRequestType Type { get; private set; }
    public PrivacyRequestStatus Status { get; private set; }
    public PrivacyRequestOutcome Outcome { get; private set; }
    public DateTime RequestedAt { get; private set; }
    public DateTime DueAt { get; private set; }
    public DateTime? StartedReviewAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public string? CustomerNote { get; private set; }
    public string? ResolutionNotes { get; private set; }
    public string? LegalHoldSummary { get; private set; }
    public Guid? AssignedToUserId { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public Guid? CorrelationId { get; private set; }

    private PrivacyRequest() : base(new TenantId(PlatformIds.PlatformTenant)) { }

    public static PrivacyRequest Create(
        Guid customerId,
        PrivacyRequestType type,
        string? customerNote,
        string? idempotencyKey,
        Guid? correlationId,
        DateTime requestedAtUtc)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (!Enum.IsDefined(type))
            throw new ArgumentException($"Unknown privacy request type: {type}.", nameof(type));
        if (customerNote?.Length > 1000)
            throw new ArgumentException("CustomerNote plaintext must be at most 1000 characters.", nameof(customerNote));
        if (idempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(idempotencyKey));

        var requestedAt = AsUtc(requestedAtUtc);
        var key = new PrivacyRequestId(Guid.NewGuid());
        var entity = new PrivacyRequest
        {
            Id = key.Value,
            PrivacyRequestId = key,
            CustomerId = customerId,
            Type = type,
            Status = PrivacyRequestStatus.Submitted,
            Outcome = PrivacyRequestOutcome.None,
            RequestedAt = requestedAt,
            DueAt = requestedAt.AddHours(SlaHours),
            CustomerNote = string.IsNullOrWhiteSpace(customerNote) ? null : customerNote.Trim(),
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            CorrelationId = correlationId
        };
        entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
        return entity;
    }

    /// <summary>Only Submitted → UnderReview (internal/staff starts processing).</summary>
    public void StartReview(Guid actorUserId, DateTime utcNow)
    {
        if (Status != PrivacyRequestStatus.Submitted)
            throw new InvalidOperationException($"Cannot start review from status {Status}; only Submitted requests can enter review.");
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));

        Status = PrivacyRequestStatus.UnderReview;
        AssignedToUserId = actorUserId;
        StartedReviewAt = AsUtc(utcNow);
        UpdateAudit();
    }

    /// <summary>Only open (Submitted/UnderReview) → Completed.</summary>
    public void Complete(PrivacyRequestOutcome outcome, string? resolutionNotes, string? legalHoldSummary, DateTime utcNow)
    {
        if (Status is not (PrivacyRequestStatus.Submitted or PrivacyRequestStatus.UnderReview))
            throw new InvalidOperationException($"Cannot complete a request in status {Status}.");
        if (outcome is not (PrivacyRequestOutcome.Fulfilled or PrivacyRequestOutcome.PartiallyRestricted))
            throw new ArgumentException($"Complete requires a fulfilled outcome (Fulfilled/PartiallyRestricted), got {outcome}.", nameof(outcome));
        if (resolutionNotes?.Length > 1000)
            throw new ArgumentException("ResolutionNotes plaintext must be at most 1000 characters.", nameof(resolutionNotes));
        if (legalHoldSummary?.Length > 1000)
            throw new ArgumentException("LegalHoldSummary plaintext must be at most 1000 characters.", nameof(legalHoldSummary));

        Status = PrivacyRequestStatus.Completed;
        Outcome = outcome;
        ResolutionNotes = string.IsNullOrWhiteSpace(resolutionNotes) ? null : resolutionNotes.Trim();
        LegalHoldSummary = string.IsNullOrWhiteSpace(legalHoldSummary) ? null : legalHoldSummary.Trim();
        CompletedAt = AsUtc(utcNow);
        UpdateAudit();
    }

    /// <summary>Only open (Submitted/UnderReview) → Rejected; reason is mandatory (audit).</summary>
    public void Reject(string reason, DateTime utcNow)
    {
        if (Status is not (PrivacyRequestStatus.Submitted or PrivacyRequestStatus.UnderReview))
            throw new InvalidOperationException($"Cannot reject a request in status {Status}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Length > 1000)
            throw new ArgumentException("Reject reason must be at most 1000 characters.", nameof(reason));

        Status = PrivacyRequestStatus.Rejected;
        Outcome = PrivacyRequestOutcome.RejectedLegalBasis;
        ResolutionNotes = reason.Trim();
        CompletedAt = AsUtc(utcNow);
        UpdateAudit();
    }

    /// <summary>Only open (Submitted/UnderReview) → Cancelled (customer self-service).</summary>
    public void Cancel(DateTime utcNow)
    {
        if (Status is not (PrivacyRequestStatus.Submitted or PrivacyRequestStatus.UnderReview))
            throw new InvalidOperationException($"Cannot cancel a request in status {Status}.");

        Status = PrivacyRequestStatus.Cancelled;
        Outcome = PrivacyRequestOutcome.CancelledByCustomer;
        CancelledAt = AsUtc(utcNow);
        UpdateAudit();
    }

    public bool IsOpen => Status is PrivacyRequestStatus.Submitted or PrivacyRequestStatus.UnderReview;

    public bool IsOverdue(DateTime utcNow) => IsOpen && AsUtc(utcNow) > DueAt;

    /// <summary>SLA badge state: Closed (final) → gray; Overdue → red; ≤12h → DueSoon; else OnTrack.</summary>
    public PrivacySlaState SlaState(DateTime utcNow)
    {
        if (!IsOpen) return PrivacySlaState.Closed;
        var now = AsUtc(utcNow);
        if (now > DueAt) return PrivacySlaState.Overdue;
        return (DueAt - now) <= TimeSpan.FromHours(DueSoonThresholdHours)
            ? PrivacySlaState.DueSoon
            : PrivacySlaState.OnTrack;
    }

    private static DateTime AsUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
