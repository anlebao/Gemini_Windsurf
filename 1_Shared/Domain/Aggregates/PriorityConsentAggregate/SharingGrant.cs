using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

/// <summary>
/// PR1A: operational customer × tenant × data-category sharing grant. Platform-level PG-only.
/// Chosen lifecycle model: unique tuple with in-place reactivation of the same row (card option 1);
/// rows are never hard-deleted.
/// </summary>
public class SharingGrant : BaseEntity
{
    public SharingGrantId SharingGrantId { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public Guid GrantTenantId { get; private set; }
    public SharingDataCategory DataCategory { get; private set; }
    public SharingGrantStatus Status { get; private set; }
    public DateTime GrantedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public ConsentSource Source { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private SharingGrant() : base(new TenantId(PlatformIds.PlatformTenant)) { }

    public static SharingGrant Create(
        Guid customerId,
        Guid grantTenantId,
        SharingDataCategory dataCategory,
        DateTime? expiresAt,
        ConsentSource source,
        string? idempotencyKey,
        DateTime? grantedAtUtc = null)
    {
        ValidateIdentity(customerId, grantTenantId, dataCategory, source, idempotencyKey);
        var now = AsUtc(grantedAtUtc ?? DateTime.UtcNow);
        ValidateExpiry(expiresAt, now);

        var key = new SharingGrantId(Guid.NewGuid());
        var entity = new SharingGrant
        {
            Id = key.Value,
            SharingGrantId = key,
            CustomerId = customerId,
            GrantTenantId = grantTenantId,
            DataCategory = dataCategory,
            Status = SharingGrantStatus.Active,
            GrantedAt = now,
            ExpiresAt = expiresAt.HasValue ? AsUtc(expiresAt.Value) : null,
            Source = source,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()
        };
        entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
        return entity;
    }

    public bool IsCurrentlyValid(DateTime utcNow)
    {
        var now = AsUtc(utcNow);
        return Status == SharingGrantStatus.Active && (ExpiresAt == null || ExpiresAt > now);
    }

    /// <summary>Idempotent lifecycle transition. The first RevokedAt is retained on repeated calls.</summary>
    public void Revoke(DateTime? revokedAtUtc = null)
    {
        if (Status == SharingGrantStatus.Revoked)
            return;

        Status = SharingGrantStatus.Revoked;
        RevokedAt = AsUtc(revokedAtUtc ?? DateTime.UtcNow);
        UpdateAudit();
    }

    /// <summary>
    /// Reactivates the unique tuple row after revocation (card option 1). This is operational
    /// state, not the append-only consent ledger; the service emits a fresh SharingGrantCreated event.
    /// </summary>
    public void Reactivate(DateTime? expiresAt, ConsentSource source, string? idempotencyKey, DateTime? grantedAtUtc = null)
    {
        ValidateIdentity(CustomerId, GrantTenantId, DataCategory, source, idempotencyKey);
        var now = AsUtc(grantedAtUtc ?? DateTime.UtcNow);
        ValidateExpiry(expiresAt, now);

        Status = SharingGrantStatus.Active;
        GrantedAt = now;
        ExpiresAt = expiresAt.HasValue ? AsUtc(expiresAt.Value) : null;
        RevokedAt = null;
        Source = source;
        IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        UpdateAudit();
    }

    private static void ValidateIdentity(
        Guid customerId,
        Guid grantTenantId,
        SharingDataCategory dataCategory,
        ConsentSource source,
        string? idempotencyKey)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (grantTenantId == Guid.Empty)
            throw new ArgumentException("GrantTenantId cannot be empty.", nameof(grantTenantId));
        if (!Enum.IsDefined(dataCategory))
            throw new ArgumentException($"Unknown sharing data category: {dataCategory}.", nameof(dataCategory));
        if (!Enum.IsDefined(source))
            throw new ArgumentException($"Unknown consent source: {source}.", nameof(source));
        if (idempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(idempotencyKey));
    }

    private static void ValidateExpiry(DateTime? expiresAt, DateTime nowUtc)
    {
        if (expiresAt.HasValue && AsUtc(expiresAt.Value) <= nowUtc)
            throw new ArgumentException("ExpiresAt cannot be in the past.", nameof(expiresAt));
    }

    private static DateTime AsUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
