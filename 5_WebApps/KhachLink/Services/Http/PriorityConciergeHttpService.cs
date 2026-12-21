using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>Intent response — opaque ids only (server never returns PII).</summary>
public sealed record PriorityConciergeIntentModel(
    bool Success,
    string? Error,
    Guid? GrantId,
    Guid? TargetUserId,
    string? Media,
    DateTime? ExpiresAt,
    Guid? ConversationId,
    Guid? PeerId,
    string? VoiceContextType,
    string? VoiceContextReference);

public interface IPriorityConciergeHttpService
{
    Task<PriorityConciergeIntentModel> CreateIntentAsync(
        Guid tenantId, Guid sessionId, string media, int escalationLevel,
        string? idempotencyKey, string? customerToken, CancellationToken ct = default);
}

/// <summary>
/// PR4A — KhachLink client cho POST /api/v1/priority/concierge-calls/intents.
/// X-Customer-Token boundary giống PriorityMembershipHttpService. Fail-open →
/// Success=false với error code wire (no_eligible_staff / session_inactive / ...).
/// </summary>
public class PriorityConciergeHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityConciergeHttpService> logger) : IPriorityConciergeHttpService
{
    private readonly HttpClient _http = httpClientFactory.CreateClient("gateway");
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<PriorityConciergeIntentModel> CreateIntentAsync(
        Guid tenantId, Guid sessionId, string media, int escalationLevel,
        string? idempotencyKey, string? customerToken, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(customerToken))
            return new PriorityConciergeIntentModel(false, "unauthorized", null, null, null, null, null, null, null, null);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/concierge-calls/intents");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new
            {
                tenantId, prioritySessionId = sessionId, media, escalationLevel, idempotencyKey
            });
            var resp = await _http.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await ReadErrorAsync(resp, ct);
                return new PriorityConciergeIntentModel(false, err, null, null, null, null, null, null, null, null);
            }
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts, ct);
            return new PriorityConciergeIntentModel(true, null,
                body.GetProperty("grantId").GetGuid(),
                body.GetProperty("targetUserId").GetGuid(),
                body.GetProperty("media").GetString(),
                body.GetProperty("expiresAt").GetDateTime(),
                body.GetProperty("conversationId").GetGuid(),
                body.TryGetProperty("peerId", out var p) ? p.GetGuid() : null,
                body.GetProperty("voiceContextType").GetString(),
                body.GetProperty("voiceContextReference").GetString());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Concierge intent failed");
            return new PriorityConciergeIntentModel(false, "unavailable", null, null, null, null, null, null, null, null);
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (body.TryGetProperty("error", out var e)) return e.GetString() ?? $"http_{(int)resp.StatusCode}";
        }
        catch { /* fall through */ }
        return $"http_{(int)resp.StatusCode}";
    }
}
