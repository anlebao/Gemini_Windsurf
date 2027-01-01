using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C: privacy rights application service — customer-facing reads/writes plus the
/// internal 72h-SLA workflow. Controllers do token validation + error mapping only.
/// </summary>
public interface IPrivacyRightsService
{
    Task<PrivacyRequestDto> SubmitRequestAsync(SubmitPrivacyRequestCommand command, CancellationToken ct);
    Task<IReadOnlyList<PrivacyRequestDto>> ListMyRequestsAsync(Guid customerId, CancellationToken ct);
    Task<PrivacyRequestDto?> GetMyRequestAsync(Guid customerId, Guid requestId, CancellationToken ct);
    Task<PrivacyRequestDto?> CancelMyRequestAsync(Guid customerId, Guid requestId, string? idempotencyKey, CancellationToken ct);

    Task<PrivacyExportDto> ExportMyDataAsync(Guid customerId, CancellationToken ct);
    Task<CustomerPrivacySettingDto> GetSettingsAsync(Guid customerId, CancellationToken ct);
    Task<CustomerPrivacySettingDto> UpdateSettingsAsync(Guid customerId, UpdatePrivacySettingsCommand command, CancellationToken ct);
    Task<PagedResult<DataAccessAuditDto>> GetAccessHistoryAsync(Guid customerId, int page, int pageSize, CancellationToken ct);

    /// <summary>
    /// PV2: per-tenant sharing matrix — every tenant the customer has a privacy
    /// relationship with (grants ∪ consent scopes ∪ audit accessors), per-category
    /// effective state (granted / no_grant / hidden_global). Display names resolved
    /// server-side; tenants that no longer exist still appear (name null).
    /// </summary>
    Task<IReadOnlyList<TenantPrivacyMatrixItemDto>> GetTenantPrivacyMatrixAsync(Guid customerId, CancellationToken ct);

    /// <summary>Internal ops list ([InternalApiKey] surface): status/type/overdue filters + paging.</summary>
    Task<PagedResult<PrivacyRequestDto>> ListRequestsForOpsAsync(
        PrivacyRequestStatus? status,
        PrivacyRequestType? type,
        bool overdueOnly,
        int page,
        int pageSize,
        CancellationToken ct);

    Task<PrivacyRequestDto> StartReviewAsync(Guid requestId, Guid actorUserId, CancellationToken ct);
    Task<PrivacyRequestDto> CompleteAsync(Guid requestId, CompletePrivacyRequestCommand command, CancellationToken ct);
    Task<PrivacyRequestDto> RejectAsync(Guid requestId, string reason, Guid? actorUserId, CancellationToken ct);
}

public sealed record SubmitPrivacyRequestCommand(
    Guid CustomerId,
    PrivacyRequestType Type,
    string? CustomerNote = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);

public sealed record CompletePrivacyRequestCommand(
    PrivacyRequestOutcome Outcome,
    string? ResolutionNotes = null,
    Guid? ActorUserId = null);

/// <summary>Full replace of the six boolean flags — no sparse/JSON updates.</summary>
public sealed record UpdatePrivacySettingsCommand(
    bool HideBasicProfileFromTenants,
    bool HideContactInfoFromTenants,
    bool HidePreferencesFromTenants,
    bool HideCredentialsFromTenants,
    bool HideLoyaltySummaryFromTenants,
    bool HidePresenceHistoryFromTenants);

public sealed record PrivacyRequestDto(
    Guid RequestId,
    Guid CustomerId,
    PrivacyRequestType Type,
    PrivacyRequestStatus Status,
    PrivacyRequestOutcome Outcome,
    DateTime RequestedAtUtc,
    DateTime DueAtUtc,
    DateTime? StartedReviewAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? CancelledAtUtc,
    string? ResolutionNotes,
    PrivacySlaState SlaState,
    double SlaRemainingHours,
    string? CustomerNote = null);

public sealed record CustomerPrivacySettingDto(
    Guid CustomerId,
    bool HideBasicProfileFromTenants,
    bool HideContactInfoFromTenants,
    bool HidePreferencesFromTenants,
    bool HideCredentialsFromTenants,
    bool HideLoyaltySummaryFromTenants,
    bool HidePresenceHistoryFromTenants,
    bool MinorRestricted,
    DateTime UpdatedAtUtc);

/// <summary>
/// Customer-facing audit projection — actor type + tenant, never ActorUserId.
/// PV1: AccessorTenantName/ActorLabel are server-resolved display labels (actor role in
/// that tenant, e.g. "Chủ shop"/"Nhân viên"); the raw ActorUserId is never exposed.
/// </summary>
public sealed record DataAccessAuditDto(
    Guid AuditId,
    Guid CustomerId,
    DataAccessActorType ActorType,
    Guid? AccessorTenantId,
    DataAccessAction Action,
    ConsentPurposeKind? Purpose,
    SharingDataCategory? DataCategory,
    string? FieldsAccessed,
    string Endpoint,
    DataAccessOutcome Outcome,
    string? ReasonCode,
    DateTime AccessedAtUtc,
    Guid? CorrelationId,
    string? AccessorTenantName = null,
    string? ActorLabel = null);

/// <summary>PV2: one tenant row in the customer privacy matrix.</summary>
public sealed record TenantPrivacyMatrixItemDto(
    Guid TenantId,
    string? TenantName,
    IReadOnlyList<TenantPrivacyCategoryStateDto> Categories,
    DateTime? LastAccessAtUtc);

/// <summary>
/// PV2: per-category effective state for a tenant.
/// State: "granted" (valid active grant) | "no_grant" | "hidden_global" (customer
/// hide-flag overrides any grant). GrantId set when a grant row exists (any status)
/// so the client can revoke without another lookup.
/// </summary>
public sealed record TenantPrivacyCategoryStateDto(
    SharingDataCategory Category,
    string State,
    Guid? GrantId);

/// <summary>Generic paged result (Page/PageSize reflect the CLAMPED values applied).</summary>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>On-demand machine-readable export payload + attachment filename.</summary>
public sealed record PrivacyExportDto(
    string Json,
    string FileName);

/// <summary>
/// Business conflict that maps to HTTP 409. <see cref="Code"/> is the machine-readable
/// contract ("open_request_exists", "minor_restricted"); ExistingRequestId is set for
/// duplicate-open submissions so the client can deep-link the existing request.
/// </summary>
public sealed class PrivacyConflictException : Exception
{
    public string Code { get; }
    public Guid? ExistingRequestId { get; }

    public PrivacyConflictException(string code, string message, Guid? existingRequestId = null)
        : base(message)
    {
        Code = code;
        ExistingRequestId = existingRequestId;
    }
}

/// <summary>
/// Compliance-critical audit write failure. Personal-data read/export operations are
/// fail-closed: the caller maps this to 503 and MUST NOT return the data payload.
/// </summary>
public sealed class PrivacyAuditWriteException : Exception
{
    public PrivacyAuditWriteException(string message, Exception? inner = null)
        : base(message, inner) { }
}
