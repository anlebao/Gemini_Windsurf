using System.Text.Json.Serialization;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR1B (VanAn Priority): deny taxonomy for cross-tenant customer data access.
/// Detailed reasons are server-side only — the public surface maps every deny to
/// a generic 404 "not_shared" so callers cannot oracle consent/customer state.
/// </summary>
public enum PriorityAccessDenyReason
{
    None = 0,
    NoConsent = 1,
    ConsentRevoked = 2,
    PurposeInactive = 3,
    NoSharingGrant = 4,
    SharingGrantExpired = 5,
    SharingGrantRevoked = 6,
    TenantMismatch = 7,
    CustomerNotFound = 8,
    EnforcementUnavailable = 9,
    /// <summary>PR1C §5.4: customer hide-flag — additional restriction overriding consent+grant.</summary>
    PrivacyHidden = 10
}

/// <summary>Immutable access decision — safe to cache. <see cref="FromCache"/> marks a replayed decision.</summary>
public sealed record PriorityAccessDecision(
    bool Allowed,
    PriorityAccessDenyReason Reason,
    Guid CustomerId,
    Guid AccessorTenantId,
    ConsentPurposeKind Purpose,
    SharingDataCategory Category,
    DateTime EvaluatedAtUtc,
    bool FromCache);

public enum SharedProfileStatus
{
    /// <summary>At least one requested category passed consent + grant.</summary>
    Shared = 1,
    /// <summary>All requested categories denied, or the customer does not exist (generic — no oracle).</summary>
    NotShared = 2,
    /// <summary>Infrastructure failure (DB/consent store). Endpoint maps to 503.</summary>
    Unavailable = 3
}

/// <summary>
/// Result of <see cref="IPriorityConsentEnforcementService.BuildSharedProfileAsync"/>.
/// <see cref="Decisions"/> is internal test/ops evidence — never serialized to callers.
/// </summary>
public sealed record SharedCustomerProfileResult(
    SharedProfileStatus Status,
    SharedCustomerProfileDto? Profile,
    IReadOnlyList<SharingDataCategory> AllowedCategories,
    IReadOnlyList<SharingDataCategory> RedactedCategories,
    IReadOnlyList<PriorityAccessDecision> Decisions);

public sealed record SharedBasicProfileDto(
    string FullName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreferredName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Salutation,
    string CustomerTier,
    string IdentityLevel);

public sealed record SharedContactInfoDto(string? PhoneNumber, string? Email);

public sealed record SharedLoyaltySummaryDto(int Points, string Tier);

/// <summary>
/// Phase-1 shared profile payload (card §3.4). Sections exist ONLY for allowed categories
/// that have a canonical cross-tenant payload in phase 1. Callers MUST use
/// <see cref="AllowedCategories"/> as the access decision source — a missing section
/// does not imply deny (VisitHistory/Preferences/Credentials have no payload yet).
/// </summary>
public sealed record SharedCustomerProfileDto(
    Guid CustomerId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SharedBasicProfileDto? BasicProfile,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SharedContactInfoDto? ContactInfo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SharedLoyaltySummaryDto? LoyaltySummary,
    IReadOnlyList<SharingDataCategory> AllowedCategories,
    IReadOnlyList<SharingDataCategory> RedactedCategories);

/// <summary>
/// PR1B enforcement surface (Gateway edge). Fail-closed: any missing consent/grant,
/// invalid identity or infrastructure error denies access. Never log PII.
/// </summary>
public interface IPriorityConsentEnforcementService
{
    /// <summary>Single (customer, tenant, purpose, category) decision with short-TTL caching.</summary>
    Task<PriorityAccessDecision> CheckAccessAsync(
        Guid customerId,
        Guid accessorTenantId,
        ConsentPurposeKind purpose,
        SharingDataCategory category,
        CancellationToken ct);

    /// <summary>
    /// Builds the cross-tenant shared profile: per-category decisions + field minimization.
    /// <paramref name="visitHistoryPurpose"/> is mandatory when <paramref name="requestedCategories"/>
    /// contains <see cref="SharingDataCategory.VisitHistory"/> (MVP: Presence or ProfileSharing only).
    /// </summary>
    /// <param name="actorUserId">PV1: optional internal staff/owner identity for the
    /// access-audit row (display label only — never a security input). Null = unknown actor.</param>
    Task<SharedCustomerProfileResult> BuildSharedProfileAsync(
        Guid customerId,
        Guid accessorTenantId,
        IReadOnlyCollection<SharingDataCategory> requestedCategories,
        ConsentPurposeKind? visitHistoryPurpose,
        CancellationToken ct,
        Guid? actorUserId = null);

    /// <summary>Evicts every cached decision for a customer (consent/grant lifecycle events).</summary>
    void InvalidateCustomer(Guid customerId);
}

/// <summary>
/// PR1C/PR1D hook: minor-restriction policy for cross-tenant sharing.
/// PR1B ships a no-op default — real behavior lands with Customer.MinorRestricted.
/// </summary>
public interface IMinorRestrictionPolicy
{
    /// <summary>True when the customer must NEVER be shared cross-tenant (e.g. minor).</summary>
    Task<bool> IsRestrictedAsync(Customer customer, CancellationToken ct);
}

/// <summary>Default no-op until Customer.MinorRestricted (PR1C/D) exists.</summary>
public sealed class NullMinorRestrictionPolicy : IMinorRestrictionPolicy
{
    public Task<bool> IsRestrictedAsync(Customer customer, CancellationToken ct) => Task.FromResult(false);
}
