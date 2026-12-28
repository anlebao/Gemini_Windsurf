using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services;

/// <summary>
/// Realtime Platform P5 (2026-09-18): ShopERP client for the Gateway realtime shop-inbox surface.
/// Same pattern as <see cref="TenantCommunityAdminApiClient"/>: mints a short-lived Owner JWT
/// (tenant_id claim from the logged-in user) and calls
/// <c>GET /api/realtime/shop/conversations</c> — the shop's customer conversations, newest first.
/// The same JWT is exposed via <see cref="MintOwnerTokenAsync"/> so the RealtimeChatPanel can
/// authenticate the shop side of the conversation (staff identity on /hubs/messaging).
/// </summary>
public sealed class ShopInboxApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly AuthenticationStateProvider _authStateProvider;
    private readonly ILogger<ShopInboxApiClient> _logger;

    public ShopInboxApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<ShopInboxApiClient> logger)
    {
        _httpClient = httpClientFactory.CreateClient("GatewayClient");
        _jwtTokenService = jwtTokenService;
        _authStateProvider = authStateProvider;
        _logger = logger;

        string baseUrl = configuration["Gateway:BaseUrl"] ?? "http://localhost:5001";
        _httpClient.BaseAddress = new Uri(baseUrl);
    }

    /// <summary>GET /api/realtime/shop/conversations — the caller's shop inbox (newest first).</summary>
    public async Task<ShopInboxResult> GetConversationsAsync(CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, "api/realtime/shop/conversations");
        return await SendAndReadAsync<ShopInboxResult>(_httpClient, req, ct) ?? new();
    }

    /// <summary>Notification Hub (2026-10-15): POST /api/realtime/shop/conversations/{id}/read —
    /// shop đã mở hội thoại → đánh dấu tin của khách trong hội thoại là đã đọc.</summary>
    public async Task MarkConversationReadAsync(Guid conversationId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/realtime/shop/conversations/{conversationId}/read");
        _ = await _httpClient.SendAsync(req, ct);
    }

    /// <summary>
    /// Comms matrix card #1 (2026-12-29): GET /api/realtime/location/Order/{orderId}/latest —
    /// staff xem vị trí shipper trên đơn của mình (D3: poll thay SignalR client). Fail-open:
    /// non-200/403/transport error → Available=false, caller ẩn block chứ không phá trang đơn.
    /// </summary>
    public async Task<ShopOrderLocationResult> GetLatestOrderLocationAsync(Guid orderId, CancellationToken ct = default)
    {
        try
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/realtime/location/Order/{orderId}/latest");
            var response = await _httpClient.SendAsync(req, ct);
            if (!response.IsSuccessStatusCode)
                return new ShopOrderLocationResult { Available = false };
            var data = await response.Content.ReadFromJsonAsync<ShopOrderLocationResult>(GatewayJsonOptions, ct);
            return data ?? new ShopOrderLocationResult { Available = false };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Realtime: latest location fetch failed for order {OrderId}", orderId);
            return new ShopOrderLocationResult { Available = false };
        }
    }

    /// <summary>
    /// Interaction Ecosystem I3: GET .../shop/conversations/{id}/ai-context — AI session linked
    /// to the handoff conversation (link-not-copy; vanan-ai enforces tenant-owns-session upstream).
    /// Fail-open: non-200/204, transport error, AI service down → empty result, caller shows
    /// a soft "không tải được" state instead of breaking the inbox.
    /// </summary>
    public async Task<ShopAiContextResult> GetAiContextAsync(Guid conversationId, CancellationToken ct = default)
    {
        try
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/realtime/shop/conversations/{conversationId}/ai-context");
            var response = await _httpClient.SendAsync(req, ct);
            if (!response.IsSuccessStatusCode)
                return new ShopAiContextResult { Available = false };
            var data = await response.Content.ReadFromJsonAsync<ShopAiContextResult>(GatewayJsonOptions, ct);
            return data ?? new ShopAiContextResult { Available = false };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ShopInbox: ai-context fetch failed for {ConvId}", conversationId);
            return new ShopAiContextResult { Available = false };
        }
    }

    /// <summary>
    /// Mint a short-lived Owner JWT for the current user — used as the RealtimeChatPanel.StaffToken
    /// so the chat authenticates as the shop side (staff identity + tenant_id claim).
    /// </summary>
    public async Task<string> MintOwnerTokenAsync()
    {
        AuthenticationState authState = await _authStateProvider.GetAuthenticationStateAsync();
        ClaimsPrincipal user = authState.User;

        string userId = user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? user.FindFirst("user_id")?.Value
            ?? string.Empty;
        Guid userGuid = Guid.TryParse(userId, out Guid parsed) ? parsed : Guid.Empty;
        if (userGuid == Guid.Empty)
        {
            _logger.LogWarning("ShopInbox: minting owner token without stable user id claim — falling back to random id (re-login required for voice/chat)");
            userGuid = Guid.NewGuid();
        }

        string email = user.FindFirst("email")?.Value
            ?? user.FindFirst(ClaimTypes.Email)?.Value
            ?? "owner@vanan.vn";

        string? tenantIdStr = user.FindFirst("tenant_id")?.Value
            ?? user.FindFirst("TenantId")?.Value;
        Guid tenantId = Guid.TryParse(tenantIdStr, out Guid tid) ? tid : Guid.Empty;

        // DisplayName claim → voice IncomingCall caller identity (voice_presence).
        string? displayName = user.FindFirst("DisplayName")?.Value;
        var extraClaims = string.IsNullOrWhiteSpace(displayName)
            ? null
            : new[] { new Claim("DisplayName", displayName) };

        return _jwtTokenService.GenerateToken(
            userGuid,
            email,
            "Owner",
            tenantId,
            extraClaims);
    }

    /// <summary>The current user's id ("sub" claim) — the chat panel aligns bubbles by it.</summary>
    public async Task<Guid> GetCurrentUserIdAsync()
    {
        AuthenticationState authState = await _authStateProvider.GetAuthenticationStateAsync();
        string userId = authState.User.FindFirst("sub")?.Value
            ?? authState.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? authState.User.FindFirst("user_id")?.Value
            ?? string.Empty;
        if (Guid.TryParse(userId, out Guid id)) return id;
        _logger.LogWarning("ShopInbox: current user has no GUID identity claim — voice/chat disabled until re-login");
        return Guid.Empty;
    }

    private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string relativeUri, object? body = null)
    {
        string token = await MintOwnerTokenAsync();
        var request = new HttpRequestMessage(method, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue(JwtBearerDefaults.AuthenticationScheme, token);
        if (body != null)
        {
            request.Content = JsonContent.Create(body, options: new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
            });
        }
        return request;
    }

    private static readonly JsonSerializerOptions GatewayJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static async Task<T?> SendAndReadAsync<T>(HttpClient client, HttpRequestMessage request, CancellationToken ct = default)
    {
        HttpResponseMessage response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(GatewayJsonOptions, ct);
    }
}

/// <summary>GET /api/realtime/shop/conversations response (camelCase from Gateway).</summary>
public class ShopInboxResult
{
    public Guid TenantId { get; set; }
    public List<ShopInboxConversationItem> Conversations { get; set; } = new();
    public int TotalUnread { get; set; }
}

public class ShopInboxConversationItem
{
    public Guid ConversationId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? LastMessage { get; set; }
    public DateTime? LastMessageAt { get; set; }
    public Guid? LastSenderId { get; set; }
    public int UnreadCount { get; set; }
    /// <summary>I3: conversation carries an AI-session handoff link (staff shows expander).</summary>
    public bool HasAiContext { get; set; }
    public string? AiSessionRef { get; set; }
}

/// <summary>
/// Comms matrix card #1: GET /api/realtime/location/Order/{id}/latest response — lat/lng/recordedAt
/// là null khi chưa có ping nào (endpoint trả nulls, không 404). Available=false = lỗi/403.
/// </summary>
public class ShopOrderLocationResult
{
    public bool Available { get; set; } = true;
    public string? SubjectType { get; set; }
    public Guid SubjectId { get; set; }
    public double? Lat { get; set; }
    public double? Lng { get; set; }
    public Guid? TrackerId { get; set; }
    public DateTime? RecordedAt { get; set; }
}

/// <summary>I3: GET .../ai-context response — Available=false when the AI service or the link
/// is unavailable (fail-open; the inbox itself must never break on AI outages).</summary>
public class ShopAiContextResult
{
    public bool Available { get; set; } = true;
    public Guid ConversationId { get; set; }
    public bool AiSessionLinked { get; set; }
    public List<ShopAiContextMessage> Messages { get; set; } = new();
}

public class ShopAiContextMessage
{
    public string? Role { get; set; }
    public string? Text { get; set; }
    public string? SentAt { get; set; }
}
