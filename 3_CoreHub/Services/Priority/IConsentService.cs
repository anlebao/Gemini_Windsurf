using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR1A consent engine application service. Distinct from Membership.IConsentService
/// (HTX evidence documents); this service owns the platform Priority consent ledger.
/// </summary>
public interface IConsentService
{
    Task<ConsentDto> GrantAsync(GrantConsentCommand command, CancellationToken ct);
    Task<ConsentDto> RevokeAsync(RevokeConsentCommand command, CancellationToken ct);
    Task<IReadOnlyList<ConsentStatusDto>> ListCurrentAsync(Guid customerId, Guid? tenantScopeId, CancellationToken ct);
    Task<ConsentDecision> CheckAsync(Guid customerId, ConsentPurposeKind purpose, Guid? requestingTenantId, CancellationToken ct);
}

public sealed record GrantConsentCommand(
    Guid CustomerId,
    ConsentPurposeKind Purpose,
    Guid? TenantScopeId = null,
    ConsentSource Source = ConsentSource.KhachLinkProfile,
    string? EvidenceReference = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);

/// <summary>
/// Revoke either a specific grant row (ConsentId — customer endpoint) or the current
/// purpose/scope state (service/tests). Reason is audit metadata for future expansion;
/// PR1A intentionally does not persist free-text reasons because they may contain PII.
/// </summary>
public sealed record RevokeConsentCommand(
    Guid CustomerId,
    Guid? ConsentId = null,
    ConsentPurposeKind? Purpose = null,
    Guid? TenantScopeId = null,
    string? Reason = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);

public sealed record ConsentDto(
    Guid? ConsentId,
    Guid CustomerId,
    ConsentPurposeKind Purpose,
    int? PurposeVersion,
    Guid? ScopeTenantId,
    ConsentLedgerEventType EventType,
    DateTime? EventAt,
    ConsentSource Source,
    bool IsPersisted);

public sealed record ConsentStatusDto(
    ConsentPurposeKind Purpose,
    int Version,
    string Status,
    Guid? ScopeTenantId,
    DateTime? GrantedAt,
    DateTime? RevokedAt);

public sealed record ConsentDecision(
    bool Allowed,
    string ReasonCode,
    Guid? ConsentId,
    int? PurposeVersion,
    DateTime EvaluatedAt);
