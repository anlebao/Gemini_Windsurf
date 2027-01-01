using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Services.Privacy;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR1B (card §3.3/§3.4): cross-tenant consent enforcement at the Gateway edge.
///
/// Fail-closed contract:
/// - consent deny short-circuits before the grant check;
/// - no grant / expired / revoked grant / unknown tenant / unknown customer → deny;
/// - ANY infrastructure error → <see cref="PriorityAccessDenyReason.EnforcementUnavailable"/>
///   (endpoint maps to 503; the decision is never cached).
///
/// Field minimization (card §3.2): only categories passing BOTH consent purpose and the
/// sharing grant are returned; denied categories are omitted (no masked placeholders) and
/// surfaced via <c>redactedCategories</c> metadata.
///
/// PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant and the shared customer
/// view is cross-tenant by design — every platform query uses .IgnoreQueryFilters() and is
/// additionally constrained by explicit customerId/accessorTenantId predicates. No PII and
/// no evidence plaintext is ever logged.
/// </summary>
public class PriorityConsentEnforcementService : IPriorityConsentEnforcementService
{
    private readonly IConsentService _consentService;
    private readonly ISharingGrantService _sharingGrantService;
    private readonly IVanAnDbContext _db;
    private readonly PriorityAccessDecisionCache _cache;
    private readonly ILogger<PriorityConsentEnforcementService> _logger;
    private readonly IMinorRestrictionPolicy _minorRestriction;
    private readonly ICustomerPrivacyRestrictionService? _privacyRestrictions;
    private readonly IDataAccessAuditRecorder? _accessAudit;

    public PriorityConsentEnforcementService(
        IConsentService consentService,
        ISharingGrantService sharingGrantService,
        IVanAnDbContext db,
        PriorityAccessDecisionCache cache,
        ILogger<PriorityConsentEnforcementService> logger,
        IMinorRestrictionPolicy minorRestriction,
        // PR1C additions — OPTIONAL so existing tests/consumers construct unchanged (null = no-op).
        ICustomerPrivacyRestrictionService? privacyRestrictions = null,
        IDataAccessAuditRecorder? accessAudit = null)
    {
        _consentService = consentService;
        _sharingGrantService = sharingGrantService;
        _db = db;
        _cache = cache;
        _logger = logger;
        _minorRestriction = minorRestriction;
        _privacyRestrictions = privacyRestrictions;
        _accessAudit = accessAudit;
    }

    public async Task<PriorityAccessDecision> CheckAccessAsync(
        Guid customerId,
        Guid accessorTenantId,
        ConsentPurposeKind purpose,
        SharingDataCategory category,
        CancellationToken ct)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        // Step 1 — identity validation is fail-closed and too cheap to cache.
        if (customerId == Guid.Empty)
            return LogDecision(new PriorityAccessDecision(false, PriorityAccessDenyReason.CustomerNotFound, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);
        if (accessorTenantId == Guid.Empty)
            return LogDecision(new PriorityAccessDecision(false, PriorityAccessDenyReason.TenantMismatch, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);
        if (!Enum.IsDefined(category) || !Enum.IsDefined(purpose))
            return LogDecision(new PriorityAccessDecision(false, PriorityAccessDenyReason.NoConsent, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);

        try
        {
            // Step 1.5 — PR1C §5.4: customer hide flags are an ADDITIONAL restriction that
            // overrides consent + grant. Evaluated BEFORE the decision cache (fresh read)
            // so a just-set flag is never masked by a stale cached allow.
            if (_privacyRestrictions is not null
                && await _privacyRestrictions.IsHiddenForTenantAccessAsync(customerId, category, ct))
            {
                return CacheAndLog(new PriorityAccessDecision(false, PriorityAccessDenyReason.PrivacyHidden, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);
            }

            // Step 2 — cache lookup (optimization only, never the source of truth).
            if (_cache.TryGet(customerId, accessorTenantId, purpose, category, out var cached))
                return LogDecision(cached!, started);

            // Step 3 — consent decision (PR1A service owns ledger semantics + fail-closed read).
            var consent = await _consentService.CheckAsync(customerId, purpose, accessorTenantId, ct);
            if (!consent.Allowed)
            {
                var reason = MapConsentDeny(consent.ReasonCode);
                return CacheAndLog(new PriorityAccessDecision(false, reason, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);
            }

            // Step 4 — sharing grant check (PR1A service owns validity semantics).
            if (await _sharingGrantService.HasValidGrantAsync(customerId, accessorTenantId, category, ct))
            {
                return CacheAndLog(new PriorityAccessDecision(true, PriorityAccessDenyReason.None, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);
            }

            // Step 5 — classify the deny reason (revoked vs expired vs missing vs unknown tenant).
            var denyReason = await ClassifyGrantDenyAsync(customerId, accessorTenantId, category, ct);
            return CacheAndLog(new PriorityAccessDecision(false, denyReason, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false), started);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Step 6 — infrastructure failure: deny with EnforcementUnavailable, never cached.
            _logger.LogWarning(ex,
                "Priority enforcement failed closed (infra): customer={CustomerId} accessor={AccessorTenantId} purpose={Purpose} category={Category}",
                customerId, accessorTenantId, purpose, category);
            return new PriorityAccessDecision(false, PriorityAccessDenyReason.EnforcementUnavailable, customerId, accessorTenantId, purpose, category, DateTime.UtcNow, false);
        }
    }

    public async Task<SharedCustomerProfileResult> BuildSharedProfileAsync(
        Guid customerId,
        Guid accessorTenantId,
        IReadOnlyCollection<SharingDataCategory> requestedCategories,
        ConsentPurposeKind? visitHistoryPurpose,
        CancellationToken ct,
        Guid? actorUserId = null)
    {
        if (requestedCategories is null || requestedCategories.Count == 0)
            requestedCategories = new[] { SharingDataCategory.BasicProfile };

        // Caller contract (card §5.1): VisitHistory requires an explicit purpose — no default.
        var categories = requestedCategories.Distinct().ToList();
        if (categories.Contains(SharingDataCategory.VisitHistory))
        {
            if (visitHistoryPurpose is null)
                throw new ArgumentException("visitHistoryPurpose is required when requesting VisitHistory.", nameof(visitHistoryPurpose));
            if (visitHistoryPurpose is not (ConsentPurposeKind.Presence or ConsentPurposeKind.ProfileSharing))
                throw new ArgumentException("visitHistoryPurpose must be Presence or ProfileSharing.", nameof(visitHistoryPurpose));
        }

        var result = await BuildSharedProfileCoreAsync(customerId, accessorTenantId, categories, visitHistoryPurpose, ct);

        // PR1C §5.3: every shared-profile build is a personal-data access → audit row.
        // Fail-closed: a failed audit write throws PrivacyAuditWriteException → controller 503.
        await RecordSharedProfileAuditAsync(customerId, accessorTenantId, visitHistoryPurpose, categories, result, actorUserId, ct);
        return result;
    }

    /// <summary>PR1C: appends one DataAccessAudit row per shared-profile access (metadata only).</summary>
    private async Task RecordSharedProfileAuditAsync(
        Guid customerId,
        Guid accessorTenantId,
        ConsentPurposeKind? visitHistoryPurpose,
        List<SharingDataCategory> categories,
        SharedCustomerProfileResult result,
        Guid? actorUserId,
        CancellationToken ct)
    {
        if (_accessAudit is null)
            return;

        var outcome = result.Status switch
        {
            SharedProfileStatus.Shared when result.RedactedCategories.Count > 0 => DataAccessOutcome.Partial,
            SharedProfileStatus.Shared => DataAccessOutcome.Allowed,
            SharedProfileStatus.Unavailable => DataAccessOutcome.Error,
            _ => DataAccessOutcome.Denied
        };

        await _accessAudit.RecordAsync(new DataAccessAuditEntry(
            customerId,
            DataAccessActorType.Staff,
            ActorUserId: actorUserId == Guid.Empty ? null : actorUserId,
            AccessorTenantId: accessorTenantId == Guid.Empty ? null : accessorTenantId,
            Action: DataAccessAction.ViewProfile,
            Purpose: visitHistoryPurpose,
            DataCategory: categories.Count == 1 ? categories[0] : null,
            FieldsAccessed: result.AllowedCategories.Count == 0
                ? "none"
                : string.Join(',', result.AllowedCategories.Select(c => c.ToString())),
            Endpoint: "GET /api/internal/priority/shared-profile",
            Outcome: outcome), ct);
    }

    private async Task<SharedCustomerProfileResult> BuildSharedProfileCoreAsync(
        Guid customerId,
        Guid accessorTenantId,
        List<SharingDataCategory> categories,
        ConsentPurposeKind? visitHistoryPurpose,
        CancellationToken ct)
    {

        if (customerId == Guid.Empty || accessorTenantId == Guid.Empty)
        {
            return new SharedCustomerProfileResult(
                SharedProfileStatus.NotShared, null,
                Array.Empty<SharingDataCategory>(), categories,
                new[] { new PriorityAccessDecision(false,
                    customerId == Guid.Empty ? PriorityAccessDenyReason.CustomerNotFound : PriorityAccessDenyReason.TenantMismatch,
                    customerId, accessorTenantId, ConsentPurposeKind.ProfileSharing, categories[0], DateTime.UtcNow, false) });
        }

        Customer? customer;
        try
        {
            // PLATFORM-LEVEL: shared profile is cross-tenant by definition; access is gated by
            // consent + grant decisions below, not by the ambient tenant filter.
            customer = await _db.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == customerId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Priority shared-profile customer load failed: customer={CustomerId}", customerId);
            return new SharedCustomerProfileResult(
                SharedProfileStatus.Unavailable, null,
                Array.Empty<SharingDataCategory>(), categories,
                Array.Empty<PriorityAccessDecision>());
        }

        if (customer is null)
        {
            _logger.LogInformation("Priority shared-profile: customer {CustomerId} not found → not_shared", customerId);
            return new SharedCustomerProfileResult(
                SharedProfileStatus.NotShared, null,
                Array.Empty<SharingDataCategory>(), categories,
                new[] { new PriorityAccessDecision(false, PriorityAccessDenyReason.CustomerNotFound, customerId, accessorTenantId, ConsentPurposeKind.ProfileSharing, categories[0], DateTime.UtcNow, false) });
        }

        if (await _minorRestriction.IsRestrictedAsync(customer, ct))
        {
            _logger.LogInformation("Priority shared-profile: customer {CustomerId} restricted → not_shared", customerId);
            return new SharedCustomerProfileResult(
                SharedProfileStatus.NotShared, null,
                Array.Empty<SharingDataCategory>(), categories,
                Array.Empty<PriorityAccessDecision>());
        }

        var decisions = new List<PriorityAccessDecision>(categories.Count);
        var allowed = new List<SharingDataCategory>();
        var redacted = new List<SharingDataCategory>();
        var unavailable = false;

        foreach (var category in categories)
        {
            var purpose = RequiredPurpose(category, visitHistoryPurpose);
            var decision = await CheckAccessAsync(customerId, accessorTenantId, purpose, category, ct);
            decisions.Add(decision);
            if (decision.Reason == PriorityAccessDenyReason.EnforcementUnavailable)
            {
                unavailable = true; // fail-closed: infra error poisons the whole response → 503
                continue;
            }
            if (decision.Allowed)
                allowed.Add(category);
            else
                redacted.Add(category);
        }

        if (unavailable)
        {
            return new SharedCustomerProfileResult(
                SharedProfileStatus.Unavailable, null,
                allowed, redacted, decisions);
        }

        if (allowed.Count == 0)
        {
            return new SharedCustomerProfileResult(
                SharedProfileStatus.NotShared, null,
                allowed, redacted, decisions);
        }

        var profile = BuildDto(customer, allowed, redacted);
        return new SharedCustomerProfileResult(SharedProfileStatus.Shared, profile, allowed, redacted, decisions);
    }

    public void InvalidateCustomer(Guid customerId) => _cache.InvalidateCustomer(customerId);

    // ── Internals ────────────────────────────────────────────────────────────

    /// <summary>Category → required consent purpose (card §3.2). Endpoint may not infer others.</summary>
    internal static ConsentPurposeKind RequiredPurpose(SharingDataCategory category, ConsentPurposeKind? visitHistoryPurpose)
        => category switch
        {
            SharingDataCategory.BasicProfile or SharingDataCategory.ContactInfo or SharingDataCategory.LoyaltySummary
                => ConsentPurposeKind.ProfileSharing,
            SharingDataCategory.Preferences => ConsentPurposeKind.PreferenceSharing,
            SharingDataCategory.Credentials
                or SharingDataCategory.CredentialIdentity
                or SharingDataCategory.CredentialBusiness
                or SharingDataCategory.CredentialMembership => ConsentPurposeKind.CredentialSharing,
            // Explicit caller purpose only — guaranteed non-null by the upfront contract check.
            SharingDataCategory.VisitHistory => visitHistoryPurpose!.Value,
            _ => throw new ArgumentException($"Unknown sharing data category: {category}.", nameof(category))
        };

    private static SharedCustomerProfileDto BuildDto(Customer customer, List<SharingDataCategory> allowed, List<SharingDataCategory> redacted)
    {
        SharedBasicProfileDto? basic = null;
        SharedContactInfoDto? contact = null;
        SharedLoyaltySummaryDto? loyalty = null;

        if (allowed.Contains(SharingDataCategory.BasicProfile))
        {
            var showName = customer.CanDisplayPreferredName;
            basic = new SharedBasicProfileDto(
                customer.FullName,
                showName ? customer.PreferredName : null,
                showName ? customer.Salutation : null,
                customer.CustomerTier,
                customer.IdentityLevel.ToString());
        }

        if (allowed.Contains(SharingDataCategory.ContactInfo))
            contact = new SharedContactInfoDto(customer.PhoneNumber, customer.Email);

        if (allowed.Contains(SharingDataCategory.LoyaltySummary))
            loyalty = new SharedLoyaltySummaryDto(customer.LoyaltyPoints, customer.CustomerTier);

        return new SharedCustomerProfileDto(customer.Id, basic, contact, loyalty, allowed, redacted);
    }

    private static PriorityAccessDenyReason MapConsentDeny(string reasonCode)
        => reasonCode switch
        {
            "ALLOWED" => PriorityAccessDenyReason.None,
            "NO_CONSENT" => PriorityAccessDenyReason.NoConsent,
            "CONSENT_REVOKED" => PriorityAccessDenyReason.ConsentRevoked,
            "PURPOSE_INACTIVE" => PriorityAccessDenyReason.PurposeInactive,
            // CONSENT_CHECK_ERROR and anything unexpected → infra-fail, uncacheable.
            _ => PriorityAccessDenyReason.EnforcementUnavailable
        };

    /// <summary>
    /// Distinguishes the grant-deny reason for server-side diagnostics. Runs only on the
    /// deny path; the response itself stays generic.
    /// </summary>
    private async Task<PriorityAccessDenyReason> ClassifyGrantDenyAsync(Guid customerId, Guid accessorTenantId, SharingDataCategory category, CancellationToken ct)
    {
        // PLATFORM-LEVEL: grant rows live under PlatformTenant; filtered by explicit keys.
        var rows = await _db.SharingGrants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(g => g.CustomerId == customerId && g.GrantTenantId == accessorTenantId && g.DataCategory == category)
            .ToListAsync(ct);

        if (rows.Count > 0)
        {
            var grant = rows[0];
            if (grant.Status == SharingGrantStatus.Revoked)
                return PriorityAccessDenyReason.SharingGrantRevoked;
            return PriorityAccessDenyReason.SharingGrantExpired; // Active but not currently valid → expired
        }

        // No grant row: distinguish "tenant does not exist" from "no grant for this tenant".
        var tenantExists = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(t => t.Id == new TenantId(accessorTenantId), ct);
        return tenantExists ? PriorityAccessDenyReason.NoSharingGrant : PriorityAccessDenyReason.TenantMismatch;
    }

    private PriorityAccessDecision CacheAndLog(PriorityAccessDecision decision, long started)
    {
        _cache.Set(decision); // skips EnforcementUnavailable internally
        return LogDecision(decision, started);
    }

    private PriorityAccessDecision LogDecision(PriorityAccessDecision decision, long started)
    {
        var durationMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (decision.Allowed)
        {
            _logger.LogDebug(
                "Priority access: customer={CustomerId} accessor={AccessorTenantId} purpose={Purpose} category={Category} allowed={Allowed} reason={Reason} fromCache={FromCache} durationMs={DurationMs:F1}",
                decision.CustomerId, decision.AccessorTenantId, decision.Purpose, decision.Category,
                decision.Allowed, decision.Reason, decision.FromCache, durationMs);
        }
        else
        {
            _logger.LogInformation(
                "Priority access deny: customer={CustomerId} accessor={AccessorTenantId} purpose={Purpose} category={Category} allowed={Allowed} reason={Reason} fromCache={FromCache} durationMs={DurationMs:F1}",
                decision.CustomerId, decision.AccessorTenantId, decision.Purpose, decision.Category,
                decision.Allowed, decision.Reason, decision.FromCache, durationMs);
        }
        return decision;
    }
}
