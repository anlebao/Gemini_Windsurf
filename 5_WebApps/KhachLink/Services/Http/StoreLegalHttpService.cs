using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VanAn.KhachLink.Models;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// BCT Compliance G3: HTTP-only client for public storefront legal disclosure and policy pages.
/// Caches per-tenant disclosure (200 and 404) within the WASM scoped session so StoreLegalFooter
/// and Checkout share one round-trip.
/// </summary>
public class StoreLegalHttpService(IHttpClientFactory httpClientFactory, ILogger<StoreLegalHttpService> logger)
{
    private static readonly JsonSerializerOptions GatewayJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<StoreLegalHttpService> _logger = logger;
    private readonly Dictionary<Guid, StoreLegalDisclosureDto?> _disclosureCache = [];

    /// <summary>
    /// Fetch public legal disclosure for a tenant. Returns null when 404 (no profile / inactive)
    /// or when the payload has no legalName.
    /// </summary>
    public async Task<StoreLegalDisclosureDto?> GetDisclosureAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
            return null;

        if (_disclosureCache.TryGetValue(tenantId, out var cached))
            return cached;

        try
        {
            using var response = await _httpClient.GetAsync($"api/tenants/{tenantId}/legal-disclosure", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _disclosureCache[tenantId] = null;
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Legal disclosure request for tenant {TenantId} returned {StatusCode}", tenantId, response.StatusCode);
                return null;
            }

            var dto = await response.Content.ReadFromJsonAsync<StoreLegalDisclosureDto>(GatewayJsonOptions, ct);
            if (dto is null || string.IsNullOrWhiteSpace(dto.LegalName))
            {
                _disclosureCache[tenantId] = null;
                return null;
            }

            _disclosureCache[tenantId] = dto;
            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading legal disclosure for tenant {TenantId}", tenantId);
            return null;
        }
    }

    /// <summary>
    /// Fetch published rendered HTML for a legal page key. Returns null on 404 or error.
    /// </summary>
    public async Task<string?> GetPageHtmlAsync(Guid tenantId, string key, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(key))
            return null;

        try
        {
            var encodedKey = Uri.EscapeDataString(key.Trim());
            using var response = await _httpClient.GetAsync($"api/tenants/{tenantId}/legal-pages/{encodedKey}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Legal page '{Key}' for tenant {TenantId} returned {StatusCode}", key, tenantId, response.StatusCode);
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<StoreLegalPageResponse>(GatewayJsonOptions, ct);
            return string.IsNullOrWhiteSpace(payload?.RenderedHtml) ? null : payload.RenderedHtml;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading legal page '{Key}' for tenant {TenantId}", key, tenantId);
            return null;
        }
    }
}
