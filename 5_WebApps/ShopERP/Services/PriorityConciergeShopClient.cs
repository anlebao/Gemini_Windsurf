using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace VanAn.ShopERP.Services;

/// <summary>Staff intent result — opaque ids + staff JWT cho VoiceCallPanel.</summary>
public sealed record PriorityStaffIntentResult(
    bool Success,
    string? Error,
    Guid? GrantId,
    Guid? TargetUserId,
    string? Media,
    DateTime? ExpiresAt,
    Guid? ConversationId,
    string? VoiceContextType,
    string? VoiceContextReference,
    string? StaffToken);

public interface IPriorityConciergeShopClient
{
    Task<PriorityStaffIntentResult> CreateStaffIntentAsync(
        Guid tenantId, Guid sessionId, string media, string? idempotencyKey, CancellationToken ct = default);
}

/// <summary>
/// PR4A §5.2: ShopERP → Gateway POST /api/v1/priority/concierge-calls/staff-intents.
/// Staff JWT minted in-process (cùng cơ chế ShopInboxApiClient) — Gateway validate
/// issuer/signing key giống nhau. Fail-open → Success=false + error code.
/// </summary>
public sealed class PriorityConciergeShopClient(
    ShopInboxApiClient inbox,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<PriorityConciergeShopClient> logger) : IPriorityConciergeShopClient
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<PriorityStaffIntentResult> CreateStaffIntentAsync(
        Guid tenantId, Guid sessionId, string media, string? idempotencyKey, CancellationToken ct)
    {
        try
        {
            var token = await inbox.MintOwnerTokenAsync();
            var client = httpClientFactory.CreateClient("GatewayClient");
            client.BaseAddress = new Uri(configuration["Gateway:BaseUrl"] ?? "http://localhost:5001");

            using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/priority/concierge-calls/staff-intents");
            req.Headers.Authorization = new AuthenticationHeaderValue(JwtBearerDefaults.AuthenticationScheme, token);
            req.Content = JsonContent.Create(new
            {
                tenantId, prioritySessionId = sessionId, media, idempotencyKey
            });

            var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await ReadErrorAsync(resp, ct);
                return new PriorityStaffIntentResult(false, err, null, null, null, null, null, null, null, null);
            }
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts, ct);
            return new PriorityStaffIntentResult(true, null,
                body.GetProperty("grantId").GetGuid(),
                body.GetProperty("targetUserId").GetGuid(),
                body.GetProperty("media").GetString(),
                body.GetProperty("expiresAt").GetDateTime(),
                body.GetProperty("conversationId").GetGuid(),
                body.GetProperty("voiceContextType").GetString(),
                body.GetProperty("voiceContextReference").GetString(),
                token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Staff concierge intent failed");
            return new PriorityStaffIntentResult(false, "unavailable", null, null, null, null, null, null, null, null);
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (body.TryGetProperty("error", out var e))
                return e.GetString() ?? $"http_{(int)resp.StatusCode}";
        }
        catch { /* fall through */ }
        return $"http_{(int)resp.StatusCode}";
    }
}
