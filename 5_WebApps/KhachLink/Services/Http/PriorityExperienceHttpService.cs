using System.Net.Http.Json;
using System.Text.Json;
using VanAn.KhachLink.Models;

namespace VanAn.KhachLink.Services.Http;

/// <summary>(statusCode, payload) — 0 cho transport fail; UI phân biệt 401 vs transient.</summary>
public sealed record PriorityApiResponse<T>(int StatusCode, T? Value);

/// <summary>
/// PR2C §3.6: KhachLink client cho Priority hub surface (Gateway):
/// - GET /api/v1/priority/me/experience — eligibility + capabilities + active session.
/// - POST /api/v1/priority/me/presentation-pass — mint pass 120s.
/// - GET /api/customer-identity/me — greeting (PreferredName/Salutation/GreetingDisplayName).
/// Mọi call gửi X-Customer-Token; response KHÔNG chứa PII ngoài self-read.
/// Pass KHÔNG persist localStorage — truth luôn server (T27).
/// </summary>
public class PriorityExperienceHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityExperienceHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityExperienceHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>GET me/experience — status 200 + model; 401; 0/5xx → transient.</summary>
    public async Task<PriorityApiResponse<PriorityExperienceModel>> GetExperienceAsync(
        string? customerToken, Guid? tenantId, CancellationToken ct = default)
    {
        try
        {
            var url = tenantId is { } tid && tid != Guid.Empty
                ? $"/api/v1/priority/me/experience?tenantId={tid}"
                : "/api/v1/priority/me/experience";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(customerToken))
                request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            var model = resp.IsSuccessStatusCode
                ? await resp.Content.ReadFromJsonAsync<PriorityExperienceModel>(_jsonOpts, ct)
                : null;
            return new PriorityApiResponse<PriorityExperienceModel>((int)resp.StatusCode, model);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Priority experience call failed (transient)");
            return new PriorityApiResponse<PriorityExperienceModel>(0, null);
        }
    }

    /// <summary>POST me/presentation-pass — mint; 403 = not eligible.</summary>
    public async Task<PriorityApiResponse<PriorityPresentationPassModel>> CreatePresentationPassAsync(
        string? customerToken, Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/me/presentation-pass");
            if (!string.IsNullOrWhiteSpace(customerToken))
                request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { tenantId });
            var resp = await _httpClient.SendAsync(request, ct);
            var pass = resp.IsSuccessStatusCode
                ? await resp.Content.ReadFromJsonAsync<PriorityPresentationPassModel>(_jsonOpts, ct)
                : null;
            return new PriorityApiResponse<PriorityPresentationPassModel>((int)resp.StatusCode, pass);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Presentation pass mint failed (transient)");
            return new PriorityApiResponse<PriorityPresentationPassModel>(0, null);
        }
    }

    /// <summary>GET customer-identity/me — greeting + tier/points cho member card.</summary>
    public async Task<CustomerSelfModel?> GetSelfAsync(
        string? customerToken, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/customer-identity/me");
            if (!string.IsNullOrWhiteSpace(customerToken))
                request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            return resp.IsSuccessStatusCode
                ? await resp.Content.ReadFromJsonAsync<CustomerSelfModel>(_jsonOpts, ct)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Customer self read failed (transient)");
            return null;
        }
    }
}
