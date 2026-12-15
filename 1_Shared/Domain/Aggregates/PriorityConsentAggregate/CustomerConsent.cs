using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

/// <summary>
/// PR1A: append-only customer consent ledger. Revocation is represented only by a new
/// Revoked row; grant rows are never edited or deleted. CustomerId/PurposeId are logical
/// references (no database FK to Customers). Base TenantId is always PlatformTenant;
/// ScopeTenantId is the real tenant business scope.
/// </summary>
public class CustomerConsent : BaseEntity
{
    public CustomerConsentId CustomerConsentId { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public Guid PurposeId { get; private set; }
    public ConsentPurposeKind Purpose { get; private set; }
    public int PurposeVersion { get; private set; }
    public Guid? ScopeTenantId { get; private set; }
    public ConsentLedgerEventType EventType { get; private set; }
    public DateTime EventAt { get; private set; }
    public ConsentSource Source { get; private set; }
    public string? EvidenceReference { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public Guid? CorrelationId { get; private set; }
    public Guid? RevokedConsentId { get; private set; }

    private CustomerConsent() : base(new TenantId(PlatformIds.PlatformTenant)) { }

    public static CustomerConsent CreateGrant(
        Guid customerId,
        ConsentPurpose purpose,
        Guid? scopeTenantId,
        ConsentSource source,
        string? evidenceReference,
        string? idempotencyKey,
        Guid? correlationId,
        DateTime eventAtUtc)
        => Create(
            customerId, purpose, scopeTenantId, ConsentLedgerEventType.Granted,
            source, evidenceReference, idempotencyKey, correlationId,
            revokedConsentId: null, eventAtUtc);

    public static CustomerConsent CreateRevoke(
        Guid customerId,
        ConsentPurpose purpose,
        Guid? scopeTenantId,
        ConsentSource source,
        string? idempotencyKey,
        Guid? correlationId,
        Guid? revokedConsentId,
        DateTime eventAtUtc)
        => Create(
            customerId, purpose, scopeTenantId, ConsentLedgerEventType.Revoked,
            source, evidenceReference: null, idempotencyKey, correlationId,
            revokedConsentId, eventAtUtc);

    private static CustomerConsent Create(
        Guid customerId,
        ConsentPurpose purpose,
        Guid? scopeTenantId,
        ConsentLedgerEventType eventType,
        ConsentSource source,
        string? evidenceReference,
        string? idempotencyKey,
        Guid? correlationId,
        Guid? revokedConsentId,
        DateTime eventAtUtc)
    {
        ArgumentNullException.ThrowIfNull(purpose);
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (purpose.Id == Guid.Empty)
            throw new ArgumentException("Purpose must be persisted or have a stable non-empty identity.", nameof(purpose));
        if (scopeTenantId == Guid.Empty)
            throw new ArgumentException("ScopeTenantId cannot be empty; use null for global consent.", nameof(scopeTenantId));
        if (!Enum.IsDefined(source))
            throw new ArgumentException($"Unknown consent source: {source}.", nameof(source));
        if (evidenceReference?.Length > 500)
            throw new ArgumentException("EvidenceReference plaintext must be at most 500 characters.", nameof(evidenceReference));
        if (idempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(idempotencyKey));
        if (eventType == ConsentLedgerEventType.Granted && revokedConsentId.HasValue)
            throw new ArgumentException("Grant rows cannot reference a revoked consent.", nameof(revokedConsentId));

        var key = new CustomerConsentId(Guid.NewGuid());
        var entity = new CustomerConsent
        {
            Id = key.Value,
            CustomerConsentId = key,
            CustomerId = customerId,
            PurposeId = purpose.Id,
            Purpose = purpose.Purpose,
            PurposeVersion = purpose.Version,
            ScopeTenantId = scopeTenantId,
            EventType = eventType,
            EventAt = AsUtc(eventAtUtc),
            Source = source,
            EvidenceReference = string.IsNullOrWhiteSpace(evidenceReference) ? null : evidenceReference.Trim(),
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            CorrelationId = correlationId,
            RevokedConsentId = revokedConsentId
        };
        entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
        return entity;
    }

    private static DateTime AsUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
