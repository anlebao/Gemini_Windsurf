using System.Net;
using System.Net.Http.Json;
using VanAn.UI.Platform.Components.Ai;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// Interaction Ecosystem I3 — IAiChatClient adapter for the platform concierge
/// (cross-tenant "find me X"): calls the Gateway /api/public/concierge surface.
/// tenantId is ignored by design — the concierge is platform-scoped (T-I12), the
/// widget passes it through ClientOverride on non-store surfaces (KhachLink Home).
/// Fail-safe contract identical to TenantAiPublicHttpService: every error → null.
/// </summary>
public class ConciergeHttpService : IAiChatClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ConciergeHttpService> _logger;

    public ConciergeHttpService(IHttpClientFactory httpClientFactory, ILogger<ConciergeHttpService> logger)
    {
        _httpClient = httpClientFactory.CreateClient("gateway");
        _logger = logger;
    }

    public async Task<AiWidgetConfig?> GetWidgetConfigAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            var resp = await _httpClient.GetAsync("api/public/concierge/widget-config", ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<AiWidgetConfig>(cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Concierge widget-config failed");
            return null;
        }
    }

    public async Task<AiChatResult?> SendChatAsync(Guid tenantId, string sessionId, string messageId,
        string text, string? locale = null, string? channel = null, CancellationToken ct = default)
    {
        try
        {
            var resp = await _httpClient.PostAsJsonAsync("api/public/concierge/chat",
                new { sessionId, messageId, text, channel }, ct);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                return new AiChatResult(
                    "Bạn đã gửi quá nhiều tin nhắn trong giờ này. Vui lòng thử lại sau.",
                    [], [], 0, Refused: true, "rate_limited", StaleData: false, Degraded: false);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadFromJsonAsync<ConciergeChatDto>(cancellationToken: ct);
            if (body is null) return null;
            return new AiChatResult(
                body.Answer ?? "Trợ lý tạm nghỉ, bạn thử lại sau nhé.",
                [], [], 0, Refused: false, null, StaleData: false, body.Degraded,
                Suggestion: body.DidYouMean, OfferHandoff: false,
                Stores: body.Stores?.Select(s => new AiStoreCardItem(
                    s.TenantId, s.Name, s.Slug, s.Address, s.LogoUrl,
                    s.HasBooking, s.BookingLink)).ToList(),
                Offerings: body.Offerings?.Select(o => new AiOfferingCardItem(
                    o.OfferingId, o.TenantId, o.TenantSlug, o.TenantName,
                    o.DisplayName, o.Price, o.DurationMinutes, o.BookingLink)).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Concierge chat failed");
            return null;
        }
    }

    public async Task<IReadOnlyList<AiSessionMessage>?> GetSessionMessagesAsync(
        Guid tenantId, string sessionId, CancellationToken ct = default)
    {
        try
        {
            var url = $"api/public/concierge/sessions/{Uri.EscapeDataString(sessionId)}/messages";
            var resp = await _httpClient.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadFromJsonAsync<SessionMessagesDto>(cancellationToken: ct);
            return body?.Messages;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Concierge session history failed");
            return null;
        }
    }

    /// <summary>Concierge has no one-shot semantic search — defer to chat (returns null
    /// so callers hide the block, same fail-safe as transport errors).</summary>
    public Task<AiChatResult?> SearchAiAsync(Guid tenantId, string query, CancellationToken ct = default)
        => Task.FromResult<AiChatResult?>(null);

    private sealed record ConciergeChatDto(
        string? Answer, bool Degraded, IReadOnlyList<ConciergeStoreDto>? Stores,
        string? MatchStrategy, string? DidYouMean,
        IReadOnlyList<ConciergeOfferingDto>? Offerings = null, string? Intent = null);

    private sealed record ConciergeStoreDto(
        Guid TenantId, string Name, string? Slug, string? Address, string? LogoUrl,
        bool HasBooking = false, bool HasOfferings = false, string? BookingLink = null);

    private sealed record ConciergeOfferingDto(
        Guid OfferingId, Guid TenantId, string? TenantSlug, string TenantName,
        string DisplayName, decimal Price, int DurationMinutes, string? BookingLink);

    private sealed record SessionMessagesDto(string SessionId, IReadOnlyList<AiSessionMessage> Messages);
}
