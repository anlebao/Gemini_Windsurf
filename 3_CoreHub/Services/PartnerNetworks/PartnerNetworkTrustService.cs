using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;

namespace VanAn.CoreHub.Services.PartnerNetworks;

/// <summary>
/// PR5B: Evaluates whether a verifier tenant's regional partner network trust policy accepts a credential.
/// Does NOT replace customer consent or cryptographic/business credential validity.
/// </summary>
public class PartnerNetworkTrustService(
    VanAnDbContext context,
    ILogger<PartnerNetworkTrustService>? logger = null) : IPartnerNetworkTrustService
{
    public async Task<CredentialAcceptanceDecision> ResolveAsync(
        Guid verifierTenantId,
        CustomerCredentialType credentialType,
        Guid issuerTenantIdOrPlatform,
        CancellationToken ct)
    {
        if (verifierTenantId == Guid.Empty)
            return new CredentialAcceptanceDecision(false, "no_network_trust", Array.Empty<string>());

        // Issuer self-verification for HTX member credentials always accepted
        if (credentialType == CustomerCredentialType.HtxMemberActive
            && issuerTenantIdOrPlatform != Guid.Empty
            && verifierTenantId == issuerTenantIdOrPlatform)
        {
            return new CredentialAcceptanceDecision(true, "issuer_self", Array.Empty<string>());
        }

        // Active memberships joined with Active networks only (Draft/Suspended/Archived networks and Pending/Suspended/Removed memberships excluded)
        var activeRows = await (
            from m in context.PartnerNetworkTenants.IgnoreQueryFilters().AsNoTracking()
            join n in context.PartnerNetworks.IgnoreQueryFilters().AsNoTracking()
                on m.NetworkId equals n.Id
            where !m.IsDeleted
                && !n.IsDeleted
                && m.TenantIdValue == verifierTenantId
                && m.Status == PartnerNetworkTenantStatus.Active
                && n.Status == PartnerNetworkStatus.Active
            select new
            {
                n.Code,
                m.TrustPlatformCredentials,
                m.TrustHtxMemberCredentials,
                m.TrustBusinessLicenseCredentials
            })
            .ToListAsync(ct);

        switch (credentialType)
        {
            case CustomerCredentialType.IdentityVerified:
                if (activeRows.Count == 0)
                    return new CredentialAcceptanceDecision(true, "platform_baseline", Array.Empty<string>());

                var idMatches = activeRows
                    .Where(r => r.TrustPlatformCredentials)
                    .Select(r => r.Code)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(c => c, StringComparer.Ordinal)
                    .ToList();

                return idMatches.Count > 0
                    ? new CredentialAcceptanceDecision(true, "platform_baseline", idMatches)
                    : new CredentialAcceptanceDecision(false, "network_opt_out", Array.Empty<string>());

            case CustomerCredentialType.BusinessLicenseVerified:
                if (activeRows.Count == 0)
                    return new CredentialAcceptanceDecision(true, "platform_baseline", Array.Empty<string>());

                var bizMatches = activeRows
                    .Where(r => r.TrustBusinessLicenseCredentials)
                    .Select(r => r.Code)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(c => c, StringComparer.Ordinal)
                    .ToList();

                return bizMatches.Count > 0
                    ? new CredentialAcceptanceDecision(true, "platform_baseline", bizMatches)
                    : new CredentialAcceptanceDecision(false, "network_opt_out", Array.Empty<string>());

            case CustomerCredentialType.HtxMemberActive:
                var htxMatches = activeRows
                    .Where(r => r.TrustHtxMemberCredentials)
                    .Select(r => r.Code)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(c => c, StringComparer.Ordinal)
                    .ToList();

                if (htxMatches.Count > 0)
                    return new CredentialAcceptanceDecision(true, "network_opt_in", htxMatches);

                return new CredentialAcceptanceDecision(false, "no_network_trust", Array.Empty<string>());

            default:
                logger?.LogWarning("Unknown credential type {CredentialType} in PartnerNetworkTrustService", credentialType);
                return new CredentialAcceptanceDecision(false, "no_network_trust", Array.Empty<string>());
        }
    }
}
