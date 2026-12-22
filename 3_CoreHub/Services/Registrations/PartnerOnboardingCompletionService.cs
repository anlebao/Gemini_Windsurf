using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Credentials;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Services.PartnerNetworks;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.Registrations;

public sealed record CompletePartnerOnboardingRequest(
    string? CharterVersion = null,
    string? TermsVersion = null,
    string? NetworkCodeOverride = null,
    bool CreateNetworkMembership = true);

public sealed record PartnerOnboardingCompletionResult(
    bool HtxProfileReady,
    bool TenantTypeReady,
    bool CredentialIssuerPendingOrActive,
    Guid? CredentialIssuerId,
    bool NetworkMembershipPendingOrActive,
    Guid? NetworkId,
    IReadOnlyList<string> Warnings);

public interface IPartnerOnboardingCompletionService
{
    Task<PartnerOnboardingCompletionResult> CompleteAsync(
        Guid registrationId,
        CompletePartnerOnboardingRequest request,
        Guid sysAdminUserId,
        CancellationToken ct);
}

/// <summary>
/// PR5B: Idempotent post-onboard completion checklist for external partners &amp; HTX cooperatives.
/// Hard stop: NEVER auto-activates CredentialIssuer (stays PendingReview) and NEVER auto-approves PartnerNetworkTenant (stays PendingApproval).
/// Reuses existing IHtxProfileService, ICredentialIssuerService, and IPartnerNetworkService.
/// </summary>
public class PartnerOnboardingCompletionService(
    VanAnDbContext context,
    IHtxProfileService htxProfileService,
    ICredentialIssuerService credentialIssuerService,
    IPartnerNetworkService partnerNetworkService,
    ILogger<PartnerOnboardingCompletionService>? logger = null) : IPartnerOnboardingCompletionService
{
    public async Task<PartnerOnboardingCompletionResult> CompleteAsync(
        Guid registrationId,
        CompletePartnerOnboardingRequest request,
        Guid sysAdminUserId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (sysAdminUserId == Guid.Empty)
            throw new ArgumentException("SysAdminUserId cannot be empty.", nameof(sysAdminUserId));

        var registration = await context.TenantRegistrations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == registrationId && !r.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Registration {registrationId} not found.");

        if (registration.Status != TenantRegistration.RegistrationStatus.Onboarded || !registration.OnboardedTenantId.HasValue)
            throw new InvalidOperationException("Registration must be Onboarded with an OnboardedTenantId before partner completion.");

        var tenantId = registration.OnboardedTenantId.Value;
        var tenant = await context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == new TenantId(tenantId) && !t.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Onboarded tenant {tenantId} not found.");

        if (!tenant.IsActive() && tenant.Status != TenantStatus.Pending)
            throw new InvalidOperationException($"Onboarded tenant {tenantId} is suspended or inactive.");

        // B2: Validate issuer eligibility BEFORE any writes.
        // CooperativeHtx requires CredentialIssuerService.CreateAsync which only admits Active tenants.
        if (registration.PartnerType == RegistrationPartnerType.CooperativeHtx && !tenant.IsActive())
            throw new InvalidOperationException(
                $"Onboarded HTX tenant {tenantId} must be Active before completing cooperative onboarding (current status: {tenant.Status}).");

        // B5: Resolve and validate effective network slug BEFORE any writes when membership creation is enabled.
        string? normalizedNetworkCode = null;
        var rawNetworkCode = !string.IsNullOrWhiteSpace(request.NetworkCodeOverride)
            ? request.NetworkCodeOverride
            : registration.DesiredNetworkCode;
        if (request.CreateNetworkMembership && !string.IsNullOrWhiteSpace(rawNetworkCode))
        {
            normalizedNetworkCode = PartnerNetworkSlug.NormalizeAndValidate(rawNetworkCode, nameof(request.NetworkCodeOverride));
        }

        // Pre-validate HTX profile charter/terms before opening write transaction.
        var existingProfilePrecheck = registration.PartnerType == RegistrationPartnerType.CooperativeHtx
            ? await htxProfileService.GetAsync(tenantId, ct)
            : null;
        if (registration.PartnerType == RegistrationPartnerType.CooperativeHtx
            && existingProfilePrecheck is null
            && (string.IsNullOrWhiteSpace(request.CharterVersion) || string.IsNullOrWhiteSpace(request.TermsVersion)))
        {
            throw new ArgumentException("CharterVersion and TermsVersion are required to create HtxProfile for a CooperativeHtx registration.");
        }

        // PR5A pattern (commit 7d3be0f1): wrap multi-write transaction inside CreateExecutionStrategy().ExecuteAsync
        // so NpgsqlRetryingExecutionStrategy does not reject user-initiated transactions on PostgreSQL.
        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var ownsTransaction = context.Database.CurrentTransaction is null;
            await using var tx = ownsTransaction
                ? await context.Database.BeginTransactionAsync(ct)
                : null;
            try
            {
                var warnings = new List<string>();
                var htxProfileReady = false;
                var tenantTypeReady = false;
                var issuerReady = false;
                Guid? issuerId = null;
                var membershipReady = false;
                Guid? networkId = null;

                // Step 1: HTX setup for CooperativeHtx only
                var htxClassificationApplied = false;
                if (registration.PartnerType == RegistrationPartnerType.CooperativeHtx)
                {
                    var existingProfile = await htxProfileService.GetAsync(tenantId, ct);
                    if (existingProfile is null)
                    {
                        _ = await htxProfileService.GetOrCreateAsync(tenantId, request.CharterVersion!.Trim(), request.TermsVersion!.Trim(), ct);
                        htxClassificationApplied = true;
                    }
                    htxProfileReady = true;

                    // Reload tenant and assert Type=HTX + AccountingStandard=TT71_2024
                    var reloadedTenant = await context.Tenants
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .FirstOrDefaultAsync(t => t.Id == new TenantId(tenantId) && !t.IsDeleted, ct)
                        ?? throw new KeyNotFoundException($"Onboarded tenant {tenantId} not found after HTX profile creation.");

                    tenantTypeReady = reloadedTenant.Type == TenantType.HTX
                        && reloadedTenant.AccountingStandard == AccountingStandard.TT71_2024;
                    if (!tenantTypeReady)
                        warnings.Add($"Tenant {tenantId} does not have Type=HTX and AccountingStandard=TT71_2024 after HtxProfile setup.");

                    // Ensure HTX CredentialIssuer (PendingReview if newly created; never auto-activate; never auto-revive Suspended/Revoked)
                    var existingIssuers = await context.CredentialIssuers
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(i => !i.IsDeleted && i.IssuerType == CredentialIssuerType.Htx && i.TenantIdValue == tenantId)
                        .OrderByDescending(i => i.CreatedAt)
                        .ToListAsync(ct);

                    var pendingOrActive = existingIssuers.FirstOrDefault(i =>
                        i.Status == CredentialIssuerStatus.Active || i.Status == CredentialIssuerStatus.PendingReview);

                    if (pendingOrActive is not null)
                    {
                        issuerId = pendingOrActive.Id;
                        issuerReady = true;
                    }
                    else if (existingIssuers.Count > 0)
                    {
                        var blocked = existingIssuers[0];
                        issuerId = blocked.Id;
                        issuerReady = false;
                        warnings.Add($"Existing HTX CredentialIssuer {blocked.Id} is {blocked.Status} and cannot be auto-reactivated; manual SystemAdmin action required.");
                    }
                    else
                    {
                        // B4: Derive a valid 3-120 char displayName; preserve full tenant name in legalName when truncated.
                        var (displayName, legalName) = DeriveIssuerNames(reloadedTenant.Name, tenantId);
                        var createdIssuerId = await credentialIssuerService.CreateAsync(
                            new CreateCredentialIssuerRequest(
                                CredentialIssuerType.Htx,
                                tenantId,
                                displayName,
                                legalName),
                            sysAdminUserId,
                            ct);
                        issuerId = createdIssuerId;
                        issuerReady = true;
                    }
                }

                // Step 2: Regional PartnerNetwork membership (well-formed but missing/inactive network stays on warning path)
                if (normalizedNetworkCode is not null)
                {
                    var network = await context.PartnerNetworks
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .FirstOrDefaultAsync(n => !n.IsDeleted && n.Code == normalizedNetworkCode, ct);

                    if (network is null || network.Status != PartnerNetworkStatus.Active)
                    {
                        warnings.Add($"Desired partner network '{normalizedNetworkCode}' was not found or is not Active.");
                    }
                    else
                    {
                        networkId = network.Id;
                        var role = registration.PartnerType == RegistrationPartnerType.CooperativeHtx
                            ? PartnerNetworkTenantRole.Hub
                            : PartnerNetworkTenantRole.Member;

                        var existingMembership = await context.PartnerNetworkTenants
                            .IgnoreQueryFilters()
                            .AsNoTracking()
                            .FirstOrDefaultAsync(m => !m.IsDeleted
                                && m.NetworkId == network.Id
                                && m.TenantIdValue == tenantId
                                && m.Status != PartnerNetworkTenantStatus.Removed, ct);

                        if (existingMembership is not null)
                        {
                            if (existingMembership.Status == PartnerNetworkTenantStatus.Suspended)
                            {
                                membershipReady = false;
                                warnings.Add($"Existing membership in network '{normalizedNetworkCode}' is Suspended; manual SystemAdmin review required.");
                            }
                            else if (existingMembership.Role != role)
                            {
                                // Never silently report ready when the persisted role diverges from the required one
                                // (e.g. a cooperative tracked as Member instead of Hub) — manual SystemAdmin decision.
                                membershipReady = false;
                                warnings.Add($"Existing membership in network '{normalizedNetworkCode}' has role {existingMembership.Role} but {role} is required; manual SystemAdmin review required.");
                            }
                            else
                            {
                                membershipReady = true;
                            }
                        }
                        else
                        {
                            _ = await partnerNetworkService.AddTenantAsync(network.Id, tenantId, role, sysAdminUserId, ct);
                            membershipReady = true;
                        }
                    }
                }

                if (tx is not null)
                    await tx.CommitAsync(ct);

                // Post-commit only: publish tenant-type mirror event after the HTX classification is durable.
                // GetOrCreateAsync skips its own publish inside ambient transactions; firing here guarantees
                // a rollback never leaves the ShopERP SQLite mirror diverged from PostgreSQL.
                if (ownsTransaction && htxClassificationApplied)
                    await htxProfileService.PublishTenantTypeChangedAsync(tenantId, ct);

                logger?.LogInformation(
                    "Completed partner onboarding checklist for registration {RegistrationId} tenant {TenantId} type={PartnerType} warnings={WarningCount}",
                    registrationId, tenantId, registration.PartnerType, warnings.Count);

                return new PartnerOnboardingCompletionResult(
                    HtxProfileReady: htxProfileReady,
                    TenantTypeReady: tenantTypeReady,
                    CredentialIssuerPendingOrActive: issuerReady,
                    CredentialIssuerId: issuerId,
                    NetworkMembershipPendingOrActive: membershipReady,
                    NetworkId: networkId,
                    Warnings: warnings);
            }
            catch
            {
                if (tx is not null)
                    await tx.RollbackAsync(ct);
                throw;
            }
        });
    }

    private static (string DisplayName, string? LegalName) DeriveIssuerNames(string? tenantName, Guid tenantId)
    {
        const int minDisplayLength = 3;
        const int maxDisplayLength = 120;
        const int maxLegalLength = 200;

        var trimmed = (tenantName ?? string.Empty).Trim();
        if (trimmed.Length >= minDisplayLength && trimmed.Length <= maxDisplayLength)
            return (trimmed, null);

        var legalName = string.IsNullOrEmpty(trimmed)
            ? null
            : (trimmed.Length <= maxLegalLength ? trimmed : trimmed[..maxLegalLength].TrimEnd());

        if (trimmed.Length > maxDisplayLength)
        {
            var truncated = trimmed[..maxDisplayLength].TrimEnd();
            if (truncated.Length >= minDisplayLength)
                return (truncated, legalName);
        }

        return ($"HTX {tenantId.ToString("N")[..8]}", legalName);
    }
}
