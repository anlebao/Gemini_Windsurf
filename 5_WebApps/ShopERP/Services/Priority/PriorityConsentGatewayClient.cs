using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Services.Priority;

namespace VanAn.ShopERP.Services.Priority;

/// <summary>
/// PR4B §4.2: ShopERP → Gateway consent boundary. Sessions là SQLite-canonical nên
/// ShopERP validate session trước, rồi hỏi Gateway "customer này có đủ purposes không".
/// Fail-closed: transport/5xx/timeout → Allowed=false "unavailable". KHÔNG cache (G-4).
/// </summary>
public interface IPriorityConsentChecker
{
    Task<PriorityConsentDecision> CheckGuidanceConsentAsync(
        Guid tenantId, Guid customerId, CancellationToken ct = default);
}

public sealed class PriorityConsentGatewayClient(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityConsentGatewayClient>? logger = null) : IPriorityConsentChecker
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<PriorityConsentDecision> CheckGuidanceConsentAsync(
        Guid tenantId, Guid customerId, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsJsonAsync(
                "/api/internal/priority/consent/check-guidance",
                new { tenantId, customerId }, JsonOpts, ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger?.LogDebug("Guidance consent check HTTP {Status} (tenant {TenantId})", (int)resp.StatusCode, tenantId);
                return new PriorityConsentDecision(false, "unavailable");
            }

            var dto = await resp.Content.ReadFromJsonAsync<ConsentCheckDto>(JsonOpts, ct);
            return dto is null
                ? new PriorityConsentDecision(false, "unavailable")
                : new PriorityConsentDecision(dto.Allowed, dto.DenyReason);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Guidance consent check transport error — fail-closed");
            return new PriorityConsentDecision(false, "unavailable");
        }
    }

    private sealed record ConsentCheckDto(bool Allowed, string? DenyReason);
}
