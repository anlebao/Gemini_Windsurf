using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// Interaction Ecosystem I1 (2026-11-29): HTTP client cho unified inbox phía khách —
/// GET /api/realtime/my/conversations + POST /api/realtime/my/conversations/{id}/read.
/// Headers: X-Customer-Token (ưu tiên) + X-Customer-Device-Id (guest fallback —
/// pattern MyStoresHttpService). Token hết hạn → retry deviceId-only.
/// Fail-open: lỗi nào cũng trả list rỗng (section ẩn).
/// </summary>
public class MyConversationsHttpService(IHttpClientFactory httpClientFactory, ILogger<MyConversationsHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<MyConversationsHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<MyConversationsResult> GetMyConversationsAsync(string? customerToken, string? customerDeviceId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(customerToken) && string.IsNullOrEmpty(customerDeviceId))
            return MyConversationsResult.Empty;
        try
        {
            var result = await SendListAsync(customerToken, customerDeviceId, ct);
            if (result == null && !string.IsNullOrEmpty(customerToken) && !string.IsNullOrEmpty(customerDeviceId))
            {
                // Token invalid/expired → retry guest-level (deviceId only)
                result = await SendListAsync(null, customerDeviceId, ct);
            }
            return result ?? MyConversationsResult.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error loading my-conversations — section hides");
            return MyConversationsResult.Empty;
        }
    }

    private async Task<MyConversationsResult?> SendListAsync(string? token, string? deviceId, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/realtime/my/conversations");
        if (!string.IsNullOrEmpty(token)) req.Headers.Add("X-Customer-Token", token);
        if (!string.IsNullOrEmpty(deviceId)) req.Headers.Add("X-Customer-Device-Id", deviceId);

        var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        var data = await resp.Content.ReadFromJsonAsync<MyConversationsResponse>(_jsonOpts, ct);
        if (data == null) return null;
        return new MyConversationsResult(data.Conversations ?? [], data.TotalUnread);
    }

    /// <summary>Đánh dấu hội thoại đã đọc (tin bên kia). Best-effort — caller bỏ qua kết quả.</summary>
    public async Task MarkReadAsync(string? customerToken, string? customerDeviceId, Guid conversationId,
        CancellationToken ct = default)
    {
        try
        {
            var marked = await SendReadAsync(customerToken, customerDeviceId, conversationId, ct);
            if (!marked && !string.IsNullOrEmpty(customerToken) && !string.IsNullOrEmpty(customerDeviceId))
                await SendReadAsync(null, customerDeviceId, conversationId, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mark-read failed for {ConversationId}", conversationId);
        }
    }

    private async Task<bool> SendReadAsync(string? token, string? deviceId, Guid conversationId, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/realtime/my/conversations/{conversationId}/read");
        if (!string.IsNullOrEmpty(token)) req.Headers.Add("X-Customer-Token", token);
        if (!string.IsNullOrEmpty(deviceId)) req.Headers.Add("X-Customer-Device-Id", deviceId);

        var resp = await _httpClient.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    /// <summary>
    /// Interaction Ecosystem I4 (2026-11-29): POST /api/realtime/conversations/{id}/actions —
    /// link một action (v1: booking) về conversation nguồn để đo Conversation-to-Transaction.
    /// Best-effort/fail-open: booking đã tạo thành công kể cả khi link lỗi — caller bỏ qua
    /// kết quả trả về.
    /// </summary>
    public async Task CreateActionLinkAsync(string? customerToken, string? customerDeviceId,
        Guid conversationId, string actionType, string actionRef, string? label = null,
        CancellationToken ct = default)
    {
        try
        {
            var sent = await SendActionAsync(customerToken, customerDeviceId, conversationId,
                actionType, actionRef, label, ct);
            if (!sent && !string.IsNullOrEmpty(customerToken) && !string.IsNullOrEmpty(customerDeviceId))
                await SendActionAsync(null, customerDeviceId, conversationId, actionType, actionRef, label, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Action link failed for {ConversationId} {ActionType}/{ActionRef}",
                conversationId, actionType, actionRef);
        }
    }

    private async Task<bool> SendActionAsync(string? token, string? deviceId, Guid conversationId,
        string actionType, string actionRef, string? label, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/realtime/conversations/{conversationId}/actions")
        {
            Content = JsonContent.Create(new { actionType, actionRef, label })
        };
        if (!string.IsNullOrEmpty(token)) req.Headers.Add("X-Customer-Token", token);
        if (!string.IsNullOrEmpty(deviceId)) req.Headers.Add("X-Customer-Device-Id", deviceId);

        var resp = await _httpClient.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    // === Response DTOs — mirror Gateway MyConversationItem ===

    public sealed record MyConversationsResult(IReadOnlyList<MyConversationItem> Conversations, int TotalUnread)
    {
        public static readonly MyConversationsResult Empty = new([], 0);
    }

    public class MyConversationsResponse
    {
        public int TotalUnread { get; set; }
        public List<MyConversationItem>? Conversations { get; set; }
    }

    public class MyConversationItem
    {
        public Guid ConversationId { get; set; }
        public string SubjectType { get; set; } = string.Empty;
        public Guid SubjectId { get; set; }
        public Guid? TenantId { get; set; }
        public string? CounterpartName { get; set; }
        public string? CounterpartSlug { get; set; }
        public string? CounterpartLogoUrl { get; set; }
        public string? LastMessage { get; set; }
        public DateTime? LastMessageAt { get; set; }
        public Guid? LastSenderId { get; set; }
        public int UnreadCount { get; set; }
    }
}
