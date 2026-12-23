using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR2A — KhachLink client cho Gateway priority check-in surface
/// (api/v1/priority/check-in|check-out|sessions/active). Mọi call gửi X-Customer-Token;
/// response KHÔNG chứa customerId/PII (AC-06) — client chỉ nhận identifiers + timestamps.
/// Write path trả (statusCode, body) để UI map đúng error (403 gate / 503 degraded).
/// </summary>
public class PriorityCheckInHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityCheckInHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityCheckInHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>POST /check-in — trả status + payload; UI map 2xx/403/404/503.</summary>
    public async Task<PriorityCheckInResponse> CheckInAsync(
        Guid tenantId,
        string method,
        Guid? bookingId,
        string? idempotencyKey,
        string? deviceId,
        string customerToken,
        string? source = null,
        CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/check-in");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { tenantId, method, bookingId, idempotencyKey, deviceId, source });
            var resp = await _httpClient.SendAsync(request, ct);
            var session = resp.IsSuccessStatusCode
                ? await resp.Content.ReadFromJsonAsync<PrioritySessionModel>(_jsonOpts, ct)
                : null;
            return new PriorityCheckInResponse((int)resp.StatusCode, session);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Priority check-in call failed");
            return new PriorityCheckInResponse(0, null);
        }
    }

    /// <summary>GET /sessions/active — session open của customer tại tenant (lazy-expire server-side).</summary>
    public async Task<PrioritySessionModel?> GetActiveAsync(
        Guid tenantId, string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"/api/v1/priority/sessions/active?tenantId={tenantId}");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogDebug("Priority sessions/active returned {StatusCode}", (int)resp.StatusCode);
                return null;
            }
            var wrapper = await resp.Content.ReadFromJsonAsync<PriorityActiveWrapper>(_jsonOpts, ct);
            return wrapper?.Active;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Priority sessions/active fetch failed");
            return null;
        }
    }

    /// <summary>POST /check-out — idempotent; trả success flag cho UI.</summary>
    public async Task<bool> CheckOutAsync(
        Guid tenantId, Guid sessionId, string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/check-out");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { tenantId, sessionId });
            var resp = await _httpClient.SendAsync(request, ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Priority check-out call failed");
            return false;
        }
    }

    private sealed class PriorityActiveWrapper
    {
        public PrioritySessionModel? Active { get; set; }
    }
}

/// <summary>AC-06: payload public — không customerId/name/phone.</summary>
public sealed class PrioritySessionModel
{
    public Guid SessionId { get; set; }
    public Guid TenantId { get; set; }
    public string? Status { get; set; }
    public string? CheckInMethod { get; set; }
    public DateTime CheckedInAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool Existing { get; set; }
}

public sealed record PriorityCheckInResponse(int StatusCode, PrioritySessionModel? Session);
