using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR1D Priority onboarding orchestration. Composes the PR1A consent ledger
/// (<see cref="IConsentService"/>), sharing grants (<see cref="ISharingGrantService"/>)
/// and the per-tenant feature flag (<see cref="VanAn.Shared.Services.IShopFeatureSettingsService"/>)
/// behind customer opt-in/opt-out/mode semantics. Ledger writes remain append-only and
/// converge via derived idempotency keys — no distributed transaction across services.
/// </summary>
public interface IPriorityOnboardingService
{
    /// <summary>Read model for the opt-in UI. Never throws when the tenant feature is OFF.</summary>
    Task<PriorityStatusDto> GetStatusAsync(Guid customerId, Guid tenantId, CancellationToken ct);

    /// <summary>
    /// Opt-in: requires the tenant feature flag, all required consents (accepted now or
    /// previously granted) and a non-minor customer. Consent rows converge under
    /// "{idempotencyKey}:{purpose}"; customer flags update after all grants succeed.
    /// </summary>
    Task<PriorityStatusDto> OptInAsync(PriorityOptInCommand command, CancellationToken ct);

    /// <summary>
    /// Opt-out: always allowed (even while the tenant feature is OFF). Disables flags
    /// immediately, revokes all granted non-identity purposes and all active sharing
    /// grants. IdentityProcessing is a legal basis and is never revoked here.
    /// </summary>
    Task<PriorityStatusDto> OptOutAsync(PriorityOptOutCommand command, CancellationToken ct);

    /// <summary>Mode pause/resume. OFF is idempotent; ON requires feature + opt-in + required consents.</summary>
    Task<PriorityStatusDto> SetModeAsync(Guid customerId, Guid tenantId, bool enabled, string? idempotencyKey, CancellationToken ct);
}

public sealed record PriorityOptInCommand(
    Guid CustomerId,
    Guid TenantId,
    IReadOnlyList<PriorityConsentGrantRequest>? Grants = null,
    string? IdempotencyKey = null,
    string? EvidenceReference = null);

public sealed record PriorityOptOutCommand(
    Guid CustomerId,
    Guid TenantId,
    string? Reason = null,
    string? IdempotencyKey = null);

public sealed record PriorityConsentGrantRequest(ConsentPurposeKind Purpose, bool Accepted);

public sealed record PriorityStatusDto(
    Guid CustomerId,
    Guid TenantId,
    bool FeatureEnabled,
    bool PriorityEnabled,
    bool PriorityMode,
    bool MinorRestricted,
    IReadOnlyList<PriorityPurposeStatusDto> Purposes,
    IReadOnlyList<string> MissingRequiredPurposes,
    DateTime UpdatedAtUtc);

public sealed record PriorityPurposeStatusDto(
    string Purpose,
    int Version,
    bool Required,
    bool Sensitive,
    bool Granted,
    string TitleVi,
    string DescriptionVi);

/// <summary>
/// Domain-level rejection for onboarding transitions. <see cref="Code"/> is a stable
/// machine string ("priority_feature_disabled", "minor_restricted",
/// "missing_required_consents", "priority_not_enabled"); the Gateway controller maps it
/// to the HTTP contract in §7 of the task card.
/// </summary>
public class PriorityOnboardingException : Exception
{
    public string Code { get; }
    public IReadOnlyList<string> MissingPurposes { get; }

    public PriorityOnboardingException(
        string code,
        string? message = null,
        IEnumerable<string>? missingPurposes = null)
        : base(message ?? code)
    {
        Code = code;
        MissingPurposes = missingPurposes?.ToArray() ?? Array.Empty<string>();
    }
}
