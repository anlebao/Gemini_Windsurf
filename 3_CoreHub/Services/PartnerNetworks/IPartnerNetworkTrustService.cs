using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.PartnerNetworks;

public sealed record CredentialAcceptanceDecision(
    bool Accepted,
    string Reason,
    IReadOnlyList<string> NetworkCodes);

public interface IPartnerNetworkTrustService
{
    Task<CredentialAcceptanceDecision> ResolveAsync(
        Guid verifierTenantId,
        CustomerCredentialType credentialType,
        Guid issuerTenantIdOrPlatform,
        CancellationToken ct);
}
