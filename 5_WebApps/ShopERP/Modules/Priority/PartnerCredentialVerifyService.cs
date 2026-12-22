using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.ShopERP.Modules.Priority;

public sealed record PartnerCredentialSummaryView(
    string CredentialType,
    string Status,
    string IssuerDisplayName,
    string IssuerTrustLevel,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    bool AcceptedByTenantPolicy = true,
    string AcceptanceReason = "platform_baseline");

public sealed record PartnerCredentialVerifyResult(
    bool Valid,
    bool AllValid,
    int RequestedCredentialCount,
    int ValidCredentialCount,
    IReadOnlyList<PartnerCredentialSummaryView> Credentials,
    string? ErrorCode = null);

public interface IPartnerCredentialVerifyService
{
    Task<PartnerCredentialVerifyResult> VerifyPresentationAsync(string rawCode, CancellationToken ct = default);
}

/// <summary>
/// PR5A — Thin ShopERP partner verification client calling Gateway POST /api/v1/partner/credentials/verify-presentation.
/// PR5C review fix: the endpoint requires [Authorize] + tenant_id/sub claims, so this client
/// mints a short-lived Staff JWT for the current user via GatewayAdminApiClientBase (the
/// previous "GatewayApi" named client was never registered and sent no bearer token).
/// </summary>
public class PartnerCredentialVerifyService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    VanAn.CoreHub.Services.IJwtTokenService jwtTokenService,
    Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider authStateProvider,
    ILogger<PartnerCredentialVerifyService> logger)
    : VanAn.ShopERP.Services.GatewayAdminApiClientBase(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger), IPartnerCredentialVerifyService
{
    // The verify endpoint requires only an authenticated tenant user — Staff is the
    // least-privileged role that satisfies [Authorize] + tenant_id/sub claims.
    protected override string GatewayRole => "Staff";

    public async Task<PartnerCredentialVerifyResult> VerifyPresentationAsync(string rawCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
        }

        try
        {
            using var request = await CreateRequestAsync(
                HttpMethod.Post,
                "/api/v1/partner/credentials/verify-presentation",
                new { rawCode = rawCode.Trim() });

            using var resp = await HttpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
            }

            var result = await resp.Content.ReadFromJsonAsync<PartnerCredentialVerifyResult>(GatewayJsonOptions, ct);
            return result ?? new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Partner credential verification request failed");
            return new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
        }
    }
}
