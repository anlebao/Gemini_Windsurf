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

        var warnings = new List<string>();
        var htxProfileReady = false;
        var tenantTypeReady = false;
        var issuerReady = false;
        Guid? issuerId = null;
        var membershipReady = false;
        Guid? networkId = null;

        // Step 1: HTX setup for CooperativeHtx only
        if (registration.PartnerType == RegistrationPartnerType.CooperativeHtx)
        {
            var existingProfile = await htxProfileService.GetAsync(tenantId, ct);
            if (existingProfile is null)
            {
                if (string.IsNullOrWhiteSpace(request.CharterVersion) || string.IsNullOrWhiteSpace(request.TermsVersion))
                    throw new ArgumentException("CharterVersion and TermsVersion are required to create HtxProfile for a CooperativeHtx registration.");

                _ = await htxProfileService.GetOrCreateAsync(tenantId, request.CharterVersion.Trim(), request.TermsVersion.Trim(), ct);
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
                var createdIssuerId = await credentialIssuerService.CreateAsync(
                    new CreateCredentialIssuerRequest(
                        CredentialIssuerType.Htx,
                        tenantId,
                        reloadedTenant.Name,
                        null),
                    sysAdminUserId,
                    ct);
                issuerId = createdIssuerId;
                issuerReady = true;
            }
        }

        // Step 2: Regional PartnerNetwork membership (if desired network code present and requested)
        var rawNetworkCode = !string.IsNullOrWhiteSpace(request.NetworkCodeOverride)
            ? request.NetworkCodeOverride
            : registration.DesiredNetworkCode;

        if (request.CreateNetworkMembership && !string.IsNullOrWhiteSpace(rawNetworkCode))
        {
            var normalizedCode = PartnerNetworkSlug.NormalizeAndValidate(rawNetworkCode, nameof(request.NetworkCodeOverride));
            var network = await context.PartnerNetworks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(n => !n.IsDeleted && n.Code == normalizedCode, ct);

            if (network is null || network.Status != PartnerNetworkStatus.Active)
            {
                warnings.Add($"Desired partner network '{normalizedCode}' was not found or is not Active.");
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
                        warnings.Add($"Existing membership in network '{normalizedCode}' is Suspended; manual SystemAdmin review required.");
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
}
