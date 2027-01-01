namespace VanAn.KhachLink.Models;

/// <summary>PR1C — client-side models for the privacy dashboard wire format (camelCase JSON).</summary>
public sealed record PrivacyConsentItemModel(
    string Purpose,
    int Version,
    string Status,
    Guid? ScopeTenantId,
    DateTime? GrantedAt,
    DateTime? RevokedAt);

public sealed record PrivacySharingGrantModel(
    Guid GrantId,
    Guid CustomerId,
    Guid TenantId,
    string DataCategory,
    string Status,
    DateTime? GrantedAt,
    DateTime? ExpiresAt,
    DateTime? RevokedAt,
    // PV1: server-resolved shop display name (null = unknown tenant).
    string? TenantName = null);

public sealed record PrivacySettingsModel(
    Guid CustomerId,
    bool HideBasicProfileFromTenants,
    bool HideContactInfoFromTenants,
    bool HidePreferencesFromTenants,
    bool HideCredentialsFromTenants,
    bool HideLoyaltySummaryFromTenants,
    bool HidePresenceHistoryFromTenants,
    bool MinorRestricted,
    DateTime UpdatedAtUtc);

public sealed record PrivacyAccessAuditItemModel(
    Guid AuditId,
    Guid CustomerId,
    string ActorType,
    Guid? AccessorTenantId,
    string Action,
    string? Purpose,
    string? DataCategory,
    string? FieldsAccessed,
    string Endpoint,
    string Outcome,
    string? ReasonCode,
    DateTime AccessedAtUtc,
    Guid? CorrelationId,
    // PV1: server-resolved labels — shop name + actor role ("Chủ shop"/"Nhân viên").
    string? AccessorTenantName = null,
    string? ActorLabel = null);

public sealed record PrivacyAccessHistoryPageModel(
    List<PrivacyAccessAuditItemModel> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>PV2 — one tenant row in the per-shop privacy matrix (GET /privacy/tenants).</summary>
public sealed record PrivacyTenantMatrixItemModel(
    Guid TenantId,
    string? TenantName,
    List<PrivacyTenantCategoryStateModel> Categories,
    DateTime? LastAccessAtUtc);

/// <summary>PV2 — per-category state: "granted" | "no_grant" | "hidden_global".</summary>
public sealed record PrivacyTenantCategoryStateModel(
    string Category,
    string State,
    Guid? GrantId);

public sealed record PrivacyRequestItemModel(
    Guid RequestId,
    Guid CustomerId,
    string Type,
    string Status,
    string Outcome,
    DateTime RequestedAtUtc,
    DateTime DueAtUtc,
    DateTime? StartedReviewAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? CancelledAtUtc,
    string? ResolutionNotes,
    string SlaState,
    double SlaRemainingHours);

/// <summary>Result of a settings PUT — carries the conflict code so the UI can explain 409s.</summary>
public sealed record PrivacySettingsUpdateResult(bool Success, string? ErrorCode = null);

/// <summary>PR5C — Result of POST /api/v1/priority/privacy/requests.</summary>
public sealed record SubmitPrivacyRequestResult(
    bool Success,
    PrivacyRequestItemModel? Request = null,
    string? ErrorCode = null);
