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
/// </summary>
public class PartnerCredentialVerifyService(
    IHttpClientFactory httpClientFactory,
    ILogger<PartnerCredentialVerifyService> logger) : IPartnerCredentialVerifyService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<PartnerCredentialVerifyResult> VerifyPresentationAsync(string rawCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
        }

        try
        {
            var client = httpClientFactory.CreateClient("GatewayApi");
            using var resp = await client.PostAsJsonAsync(
                "/api/v1/partner/credentials/verify-presentation",
                new { rawCode = rawCode.Trim() },
                ct);

            if (!resp.IsSuccessStatusCode)
            {
                return new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
            }

            var result = await resp.Content.ReadFromJsonAsync<PartnerCredentialVerifyResult>(JsonOpts, ct);
            return result ?? new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Partner credential verification request failed");
            return new PartnerCredentialVerifyResult(false, false, 0, 0, [], "presentation_invalid");
        }
    }
}
