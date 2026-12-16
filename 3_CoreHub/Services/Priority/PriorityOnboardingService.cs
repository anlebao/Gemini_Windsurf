using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR1D Priority onboarding orchestrator. See <see cref="IPriorityOnboardingService"/>
/// and task card `task_pr1d_priority_optin_flags` §6: convergence over distributed
/// transactions (derived idempotency keys "{key}:{purpose}"), privacy-protective opt-out
/// (IdentityProcessing never revoked — legal basis), fail-closed on minors.
/// Consent/sharing rows are platform-level: every read path uses IgnoreQueryFilters and
/// is constrained by CustomerId/tenant business keys, not ambient tenant context.
/// </summary>
public class PriorityOnboardingService : IPriorityOnboardingService
{
    private static readonly System.Text.Json.JsonSerializerOptions EventJsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    };

    /// <summary>Required for Priority opt-in and for turning Priority Mode ON.</summary>
    public static readonly IReadOnlyList<ConsentPurposeKind> RequiredPurposes = new[]
    {
        ConsentPurposeKind.IdentityProcessing,
        ConsentPurposeKind.Presence,
        ConsentPurposeKind.ProfileSharing
    };

    /// <summary>Every purpose revoked on opt-out — IdentityProcessing is a legal basis, never revoked.</summary>
    private static readonly IReadOnlyCollection<ConsentPurposeKind> RevocableOnOptOut =
        Enum.GetValues<ConsentPurposeKind>()
            .Where(p => p != ConsentPurposeKind.IdentityProcessing)
            .ToHashSet();

    private const string DefaultEvidenceReference = "priority-optin-ui:v1";

    private readonly IVanAnDbContext _context;
    private readonly IConsentService _consents;
    private readonly ISharingGrantService _sharing;
    private readonly IShopFeatureSettingsService _features;
    private readonly VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository? _outboxRepository;
    private readonly ILogger<PriorityOnboardingService>? _logger;

    public PriorityOnboardingService(
        IVanAnDbContext context,
        IConsentService consents,
        ISharingGrantService sharing,
        IShopFeatureSettingsService features,
        VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository? outboxRepository = null,
        ILogger<PriorityOnboardingService>? logger = null)
    {
        _context = context;
        _consents = consents;
        _sharing = sharing;
        _features = features;
        _outboxRepository = outboxRepository;
        _logger = logger;
    }

    public async Task<PriorityStatusDto> GetStatusAsync(Guid customerId, Guid tenantId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));

        var featureEnabled = await IsFeatureEnabledAsync(tenantId, ct);
        var customer = await LoadCustomerAsync(customerId, ct);
        var granted = await GetGrantedGlobalPurposesAsync(customerId, ct);
        var catalog = await GetActiveCatalogAsync(ct);

        return ToStatus(customer, tenantId, featureEnabled, catalog, granted);
    }

    public async Task<PriorityStatusDto> OptInAsync(PriorityOptInCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await IsFeatureEnabledAsync(command.TenantId, ct))
            throw new PriorityOnboardingException("priority_feature_disabled",
                "Priority is not enabled for this tenant.");

        var customer = await LoadCustomerAsync(command.CustomerId, ct);
        await EnsureNotMinorAsync(customer, ct);

        var granted = await GetGrantedGlobalPurposesAsync(command.CustomerId, ct);
        var accepted = (command.Grants ?? Array.Empty<PriorityConsentGrantRequest>())
            .Where(g => g.Accepted)
            .Select(g => g.Purpose)
            .ToHashSet();

        var missing = RequiredPurposes
            .Where(r => !granted.Contains(r) && !accepted.Contains(r))
            .Select(r => r.ToString())
            .ToArray();
        if (missing.Length > 0)
            throw new PriorityOnboardingException("missing_required_consents",
                $"Missing required consents: {string.Join(", ", missing)}.", missing);

        // Convergence: grant each accepted-but-not-yet-granted purpose under a derived
        // idempotency key. Retries replay harmlessly in IConsentService.GrantAsync.
        foreach (var purpose in accepted.Where(p => !granted.Contains(p)).OrderBy(p => (int)p))
        {
            await _consents.GrantAsync(new GrantConsentCommand(
                command.CustomerId,
                purpose,
                TenantScopeId: null,
                Source: ConsentSource.PriorityOptIn,
                EvidenceReference: command.EvidenceReference ?? DefaultEvidenceReference,
                IdempotencyKey: DeriveKey(command.IdempotencyKey, purpose)), ct);
        }

        // Flags update only after all grants succeed. A crash mid-way is safe: consent
        // writes converged under derived keys; the retry completes the flag update.
        customer.EnablePriority(modeOn: true);
        await _context.SaveChangesAsync(ct);

        return await GetStatusAsync(command.CustomerId, command.TenantId, ct);
    }

    public async Task<PriorityStatusDto> OptOutAsync(PriorityOptOutCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var customer = await LoadCustomerAsync(command.CustomerId, ct);

        // Feature flag is intentionally NOT checked — users must be able to leave
        // Priority even while the tenant pilot is disabled. Idempotent on re-entry.
        if (customer.PriorityEnabled != false || customer.PriorityMode != false)
            customer.DisablePriority();

        // Revoke every currently-granted global purpose except IdentityProcessing
        // (legal basis for account operation). RevokeAsync is a no-op when the tuple
        // is already revoked/never granted — no ledger noise, retries converge.
        var statuses = await _consents.ListCurrentAsync(command.CustomerId, tenantScopeId: null, ct);
        foreach (var status in statuses.Where(s =>
                     s.Status == "Granted" && s.ScopeTenantId is null && RevocableOnOptOut.Contains(s.Purpose)))
        {
            await _consents.RevokeAsync(new RevokeConsentCommand(
                command.CustomerId,
                Purpose: status.Purpose,
                TenantScopeId: null,
                IdempotencyKey: DeriveKey(command.IdempotencyKey, status.Purpose)), ct);
        }

        // Revoke all active sharing grants for this customer.
        var grants = await _sharing.ListForCustomerAsync(command.CustomerId, ct);
        foreach (var grant in grants.Where(g => g.Status == SharingGrantStatus.Active))
            await _sharing.RevokeAsync(grant.GrantId, command.CustomerId, ct);

        await _context.SaveChangesAsync(ct);

        // Opt-out tenant is optional per card §7 — fall back to the customer's own tenant
        // for the status read (feature flag is per-tenant but opt-out never depends on it).
        var statusTenant = command.TenantId != Guid.Empty ? command.TenantId : customer.TenantId.Value;
        return await GetStatusAsync(command.CustomerId, statusTenant, ct);
    }

    public async Task<PriorityStatusDto> SetModeAsync(
        Guid customerId, Guid tenantId, bool enabled, string? idempotencyKey, CancellationToken ct)
    {
        var customer = await LoadCustomerAsync(customerId, ct);

        if (enabled)
        {
            if (!await IsFeatureEnabledAsync(tenantId, ct))
                throw new PriorityOnboardingException("priority_feature_disabled",
                    "Priority is not enabled for this tenant.");
            await EnsureNotMinorAsync(customer, ct);
            if (customer.PriorityEnabled != true)
                throw new PriorityOnboardingException("priority_not_enabled",
                    "Priority must be enabled before Priority Mode can turn on.");

            var granted = await GetGrantedGlobalPurposesAsync(customerId, ct);
            var missing = RequiredPurposes
                .Where(r => !granted.Contains(r))
                .Select(r => r.ToString())
                .ToArray();
            if (missing.Length > 0)
                throw new PriorityOnboardingException("missing_required_consents",
                    $"Missing required consents: {string.Join(", ", missing)}.", missing);
        }

        customer.SetPriorityMode(enabled);

        // PR2F (SRS AC-04/§7.3): mode OFF → enqueue PriorityModeOff so ShopERP
        // PrioritySessionEndSubscriber cancels any open visit session for the customer.
        // Enqueue BEFORE SaveChanges — event và flag flip commit cùng transaction
        // (cùng pattern ConsentService ledger+event).
        if (!enabled && _outboxRepository is not null)
        {
            var payload = new
            {
                eventId = Guid.NewGuid(),
                customerId,
                tenantId,
                occurredAtUtc = DateTime.UtcNow
            };
            await _outboxRepository.EnqueueAsync(
                new OutboxEvent(
                    new TenantId(PlatformIds.PlatformTenant),
                    new ElectronicInvoiceId(Guid.Empty),
                    EventTypes.PriorityModeOff,
                    System.Text.Json.JsonSerializer.Serialize(payload, EventJsonOptions),
                    routingKey: null,
                    correlationId: customerId),
                ct);
        }

        await _context.SaveChangesAsync(ct);
        return await GetStatusAsync(customerId, tenantId, ct);
    }

    // ── Internals ────────────────────────────────────────────────────────────

    private Task<bool> IsFeatureEnabledAsync(Guid tenantId, CancellationToken ct)
        => _features.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled), ct);

    private async Task<Customer> LoadCustomerAsync(Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // Identity comes from the validated customer token, not ambient tenant context.
        return await _context.Customers.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == customerId, ct)
            ?? throw new KeyNotFoundException($"Customer {customerId} not found.");
    }

    /// <summary>
    /// Fail-closed minor gate. Persisted MinorRestricted wins; a legacy NULL flag is
    /// re-evaluated from Birthday at decision time and backfilled when restricted.
    /// </summary>
    private async Task EnsureNotMinorAsync(Customer customer, CancellationToken ct)
    {
        if (customer.MinorRestricted == true)
            throw new PriorityOnboardingException("minor_restricted",
                "Priority is not available for accounts requiring guardian consent.");

        if (customer.MinorRestricted is null && customer.Birthday is { } birthday
            && Customer.IsMinorAt(DateOnly.FromDateTime(birthday), DateOnly.FromDateTime(DateTime.UtcNow)))
        {
            customer.ApplyMinorRestriction();
            await _context.SaveChangesAsync(ct);
            _logger?.LogInformation("Applied minor restriction at Priority evaluation for a customer.");
            throw new PriorityOnboardingException("minor_restricted",
                "Priority is not available for accounts requiring guardian consent.");
        }
    }

    private async Task<HashSet<ConsentPurposeKind>> GetGrantedGlobalPurposesAsync(Guid customerId, CancellationToken ct)
    {
        var statuses = await _consents.ListCurrentAsync(customerId, tenantScopeId: null, ct);
        return statuses
            .Where(s => s.Status == "Granted" && s.ScopeTenantId is null)
            .Select(s => s.Purpose)
            .ToHashSet();
    }

    private async Task<List<ConsentPurpose>> GetActiveCatalogAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await _context.ConsentPurposes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(ct);
        return rows
            .Where(p => p.IsEffectiveAt(now))
            .GroupBy(p => p.Purpose)
            .Select(g => g.OrderByDescending(p => p.Version).First())
            .OrderBy(p => (int)p.Purpose)
            .ToList();
    }

    private static PriorityStatusDto ToStatus(
        Customer customer,
        Guid tenantId,
        bool featureEnabled,
        IReadOnlyList<ConsentPurpose> catalog,
        HashSet<ConsentPurposeKind> granted)
    {
        var purposes = catalog
            .Select(p => new PriorityPurposeStatusDto(
                p.Purpose.ToString(),
                p.Version,
                p.IsRequiredForPriority,
                p.IsSensitive,
                granted.Contains(p.Purpose),
                p.TitleVi,
                p.DescriptionVi))
            .ToList();

        var missing = RequiredPurposes
            .Where(r => !granted.Contains(r))
            .Select(r => r.ToString())
            .ToList();

        return new PriorityStatusDto(
            customer.Id,
            tenantId,
            featureEnabled,
            customer.PriorityEnabled == true,
            customer.PriorityMode == true,
            customer.MinorRestricted == true,
            purposes,
            missing,
            customer.UpdatedAt);
    }

    private static string? DeriveKey(string? requestKey, ConsentPurposeKind purpose)
        => string.IsNullOrWhiteSpace(requestKey) ? null : $"{requestKey}:{purpose}";
}
