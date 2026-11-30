using System.Net;
using System.Net.Http.Json;
using VanAn.Shared.DTOs;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// LIVESTREAM W2 (SRS G2): public playback info cho viewer page /live/{id}
/// + storefront badge "ĐANG LIVE". Anonymous — gateway endpoints AllowAnonymous.
/// Fail-open: mọi lỗi HTTP → null (badge/player tự ẩn, không làm hỏng trang).
/// </summary>
public class LivestreamHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<LivestreamHttpService> logger)
{
    private readonly HttpClient _http = httpClientFactory.CreateClient("gateway");

    /// <summary>GET /api/livestreams/{id} — stream public info (null = không tồn tại/lỗi).</summary>
    public async Task<LivestreamPublicDto?> GetPublicAsync(Guid streamId, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync($"api/livestreams/{streamId}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<LivestreamPublicDto>(cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "GetPublicAsync({StreamId}) failed — fail-open", streamId);
            return null;
        }
    }

    /// <summary>GET /api/livestreams/{id}/chat — 50 tin gần nhất (public read).</summary>
    public async Task<IReadOnlyList<LiveChatMessage>> GetChatAsync(Guid streamId, CancellationToken ct = default)
    {
        try
        {
            var result = await _http.GetFromJsonAsync<List<LiveChatMessage>>(
                $"api/livestreams/{streamId}/chat", ct);
            return result ?? [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "GetChatAsync({StreamId}) failed — fail-open", streamId);
            return [];
        }
    }

    /// <summary>POST /api/livestreams/{id}/chat — cần X-Customer-Token (D9 logged-in only).</summary>
    public async Task<(bool Ok, string? Error)> SendChatAsync(
        Guid streamId, string customerToken, string text, string? senderName, CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"api/livestreams/{streamId}/chat")
            {
                Content = JsonContent.Create(new SendLiveChatRequest(text, senderName))
            };
            request.Headers.Add("X-Customer-Token", customerToken);
            var response = await _http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return (true, null);
            var err = await response.Content.ReadAsStringAsync(ct);
            return (false, response.StatusCode == HttpStatusCode.Unauthorized
                ? "Đăng nhập để tham gia chat."
                : "Không gửi được tin nhắn — thử lại.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "SendChatAsync({StreamId}) failed", streamId);
            return (false, "Không gửi được tin nhắn — thử lại.");
        }
    }

    /// <summary>W5: GET /api/livestreams/{id}/viewers — snapshot count (realtime qua hub event).</summary>
    public async Task<int> GetViewerCountAsync(Guid streamId, CancellationToken ct = default)
    {
        try
        {
            var result = await _http.GetFromJsonAsync<ViewerCountResponse>(
                $"api/livestreams/{streamId}/viewers", ct);
            return result?.Viewers ?? 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "GetViewerCountAsync({StreamId}) failed — fail-open", streamId);
            return 0;
        }
    }

    private sealed record ViewerCountResponse(int Viewers);

    /// <summary>GET /api/livestreams/live?tenantId= — stream đang live của tenant (badge).</summary>
    public async Task<LivestreamPublicDto?> GetLiveForTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync($"api/livestreams/live?tenantId={tenantId}", ct);
            if (response.StatusCode == HttpStatusCode.NoContent
                || response.StatusCode == HttpStatusCode.NotFound)
                return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<LivestreamPublicDto>(cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "GetLiveForTenantAsync({TenantId}) failed — fail-open", tenantId);
            return null;
        }
    }
}
