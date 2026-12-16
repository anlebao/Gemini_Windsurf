using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

/// <summary>
/// PR1C: input payload for <see cref="DataAccessAudit.Record"/>. Metadata only — callers
/// must never put PII values into FieldsAccessed/Endpoint/ReasonCode (field/category
/// names only). AccessedAt is stamped server-side by the recorder, not supplied here.
/// </summary>
public sealed record DataAccessAuditEntry(
    Guid CustomerId,
    DataAccessActorType ActorType,
    Guid? ActorUserId = null,
    Guid? AccessorTenantId = null,
    DataAccessAction Action = DataAccessAction.ViewProfile,
    ConsentPurposeKind? Purpose = null,
    SharingDataCategory? DataCategory = null,
    string? FieldsAccessed = null,
    string Endpoint = "",
    DataAccessOutcome Outcome = DataAccessOutcome.Allowed,
    string? ReasonCode = null,
    Guid? CorrelationId = null);
