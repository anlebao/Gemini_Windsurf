using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

/// <summary>
/// PR1C: immutable, append-only audit row for every access to customer personal data.
/// Retention purge by the retention worker is the ONLY exception — infrastructure, not a
/// business mutation (the entity intentionally exposes no mutation methods).
///
/// Compliance rule: rows carry metadata ONLY (field/category names, endpoint, outcome) —
/// never PII values (no phone/email/name/preference values). AccessorTenantId is the real
/// business tenant that accessed the data; null for customer self-service and platform system.
/// </summary>
public class DataAccessAudit : BaseEntity
{
    public DataAccessAuditId DataAccessAuditId { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public DataAccessActorType ActorType { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public Guid? AccessorTenantId { get; private set; }
    public DataAccessAction Action { get; private set; }
    public ConsentPurposeKind? Purpose { get; private set; }
    public SharingDataCategory? DataCategory { get; private set; }
    public string? FieldsAccessed { get; private set; }
    public string Endpoint { get; private set; } = string.Empty;
    public DataAccessOutcome Outcome { get; private set; }
    public string? ReasonCode { get; private set; }
    public DateTime AccessedAt { get; private set; }
    public Guid? CorrelationId { get; private set; }

    private DataAccessAudit() : base(new TenantId(PlatformIds.PlatformTenant)) { }

    /// <summary>Append a new audit row — the ONLY way a row comes into existence.</summary>
    public static DataAccessAudit Record(DataAccessAuditEntry entry, DateTime accessedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.CustomerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(entry));
        if (entry.AccessorTenantId == Guid.Empty)
            throw new ArgumentException("AccessorTenantId cannot be empty; use null for customer/platform access.", nameof(entry));
        if (entry.ActorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId cannot be empty; use null when there is no user actor.", nameof(entry));
        if (!Enum.IsDefined(entry.ActorType))
            throw new ArgumentException($"Unknown actor type: {entry.ActorType}.", nameof(entry));
        if (!Enum.IsDefined(entry.Action))
            throw new ArgumentException($"Unknown access action: {entry.Action}.", nameof(entry));
        if (!Enum.IsDefined(entry.Outcome))
            throw new ArgumentException($"Unknown access outcome: {entry.Outcome}.", nameof(entry));
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Endpoint);
        if (entry.Endpoint.Length > 200)
            throw new ArgumentException("Endpoint must be at most 200 characters.", nameof(entry));
        if (entry.FieldsAccessed?.Length > 1000)
            throw new ArgumentException("FieldsAccessed must be at most 1000 characters.", nameof(entry));
        if (entry.ReasonCode?.Length > 100)
            throw new ArgumentException("ReasonCode must be at most 100 characters.", nameof(entry));

        var key = new DataAccessAuditId(Guid.NewGuid());
        var entity = new DataAccessAudit
        {
            Id = key.Value,
            DataAccessAuditId = key,
            CustomerId = entry.CustomerId,
            ActorType = entry.ActorType,
            ActorUserId = entry.ActorUserId,
            AccessorTenantId = entry.AccessorTenantId,
            Action = entry.Action,
            Purpose = entry.Purpose,
            DataCategory = entry.DataCategory,
            FieldsAccessed = string.IsNullOrWhiteSpace(entry.FieldsAccessed) ? null : entry.FieldsAccessed.Trim(),
            Endpoint = entry.Endpoint.Trim(),
            Outcome = entry.Outcome,
            ReasonCode = string.IsNullOrWhiteSpace(entry.ReasonCode) ? null : entry.ReasonCode.Trim(),
            AccessedAt = AsUtc(accessedAtUtc),
            CorrelationId = entry.CorrelationId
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
