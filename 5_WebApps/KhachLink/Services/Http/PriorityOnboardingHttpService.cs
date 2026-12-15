using System.Net.Http.Json;
using System.Text.Json;
using VanAn.KhachLink.Models;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR1D — KhachLink client for the Gateway Priority onboarding endpoints
/// (api/v1/priority/me|opt-in|opt-out|mode). All calls require X-Customer-Token.
/// Read path fails open (returns null → caller hides the section); write paths surface
/// failures to the caller for inline error display.
/// </summary>
public class PriorityOnboardingHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityOnboardingHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityOnboardingHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>GET /me — null on any failure (fail-open: section stays hidden).</summary>
    public async Task<PriorityStatusModel?> GetStatusAsync(Guid tenantId, string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/priority/me?tenantId={tenantId}");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogDebug("Priority status returned {StatusCode}", (int)resp.StatusCode);
                return null;
            }
            return await resp.Content.ReadFromJsonAsync<PriorityStatusModel>(_jsonOpts, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Priority status fetch failed — section hidden.");
            return null;
        }
    }

    /// <summary>POST /opt-in — throws on failure so the UI can show an inline error + keep toggles.</summary>
    public async Task<PriorityStatusModel?> OptInAsync(
        Guid tenantId,
        IReadOnlyList<PriorityGrantModel> grants,
        string? idempotencyKey,
        string customerToken,
        CancellationToken ct = default)
        => await PostAsync<PriorityStatusModel?>("/api/v1/priority/opt-in",
            new { tenantId, grants, idempotencyKey, evidenceReference = "priority-optin-ui:v1" }, customerToken, ct);

    /// <summary>POST /mode.</summary>
    public async Task<PriorityStatusModel?> SetModeAsync(
        Guid tenantId,
        bool enabled,
        string? idempotencyKey,
        string customerToken,
        CancellationToken ct = default)
        => await PostAsync<PriorityStatusModel?>("/api/v1/priority/mode",
            new { tenantId, enabled, idempotencyKey }, customerToken, ct);

    /// <summary>POST /opt-out — tenantId optional per contract.</summary>
    public async Task<PriorityStatusModel?> OptOutAsync(
        Guid? tenantId,
        string? idempotencyKey,
        string customerToken,
        CancellationToken ct = default)
        => await PostAsync<PriorityStatusModel?>("/api/v1/priority/opt-out",
            new { tenantId, idempotencyKey }, customerToken, ct);

    private async Task<T?> PostAsync<T>(string path, object body, string customerToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-Customer-Token", customerToken);
        request.Content = JsonContent.Create(body);
        var resp = await _httpClient.SendAsync(request, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<T>(_jsonOpts, ct);
    }
}

public sealed record PriorityGrantModel(string Purpose, bool Accepted);
