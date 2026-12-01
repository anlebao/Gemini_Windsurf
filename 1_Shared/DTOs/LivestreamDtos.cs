namespace VanAn.Shared.DTOs;

/// <summary>
/// LIVESTREAM (SRS_Livestream_HLS_BanHang_v1.0): DTOs cho control-plane phiên live.
/// Stream key KHÔNG BAO GIỜ nằm trong DTO trả về — chỉ CreateSessionResponse.KeyOnce
/// trả plaintext đúng 1 lần (D3).
/// </summary>

public record CreateLivestreamRequest(string? Title);

/// <summary>Trả sau khi tạo phiên — KeyOnce chỉ hiện 1 lần (copy ngay vào Larix/OBS).</summary>
public record CreateLivestreamResponse(
    Guid StreamId,
    string Title,
    string PublishUrl,   // rtmp://live.timlathay.com/live/{id}?secret=sk_... (key nhúng sẵn)
    string PlaybackUrl,  // https://live.timlathay.com/hls/{id}/index.m3u8
    string KeyOnce);     // plaintext key — hiển thị 1 lần, DB chỉ giữ hash

/// <summary>Public playback info cho KhachLink /live/{id} — không lộ key/nội bộ tenant.</summary>
public record LivestreamPublicDto(
    Guid StreamId,
    Guid TenantId,
    string? TenantSlug,
    string Title,
    string Status,                  // "created" | "live" | "ended"
    string PlaybackUrl,
    IReadOnlyList<LivestreamPinnedItem> PinnedItems,
    int ViewerPeak,
    /// <summary>D4-resume: publisher đang rớt mạng trong grace window — status
    /// vẫn "live" nhưng tín hiệu gián đoạn. Trailing param giữ JSON cũ tương thích.</summary>
    DateTime? InterruptedAt = null);

/// <summary>Món seller ghim lúc live — snapshot name+price (products sống ShopERP SQLite).
/// PU4: LiveOnly = chỉ mua được khi session đang Live; LivePrice = giá riêng trong live
/// (null = giá gốc, chỉ giới hạn availability). Defaults giữ backward-compat JSON cũ.</summary>
public record LivestreamPinnedItem(
    Guid ProductId, string Name, decimal Price,
    bool LiveOnly = false, decimal? LivePrice = null);

/// <summary>PU4: kết quả validate đơn có món live-only (checkout enforce server-side).</summary>
public record LiveOrderCheck(
    bool SessionLive,
    Guid SessionTenantId,
    IReadOnlyDictionary<Guid, decimal?> LiveOnlyPrices);

public record UpdatePinnedItemsRequest(IReadOnlyList<LivestreamPinnedItem> Items);

/// <summary>Dòng lịch sử phiên trong ShopERP /live.</summary>
public record LivestreamHistoryItem(
    Guid StreamId,
    string Title,
    string Status,
    DateTime CreatedAt,
    DateTime? PublishedAt,
    DateTime? EndedAt,
    int ViewerPeak,
    int? DurationMinutes,
    /// <summary>D4-resume: đang trong grace window rớt mạng (status vẫn "live").</summary>
    DateTime? InterruptedAt = null);

/// <summary>Dòng giám sát phiên live cho SystemAdmin — legal/abuse monitoring.</summary>
public record LivestreamAdminItem(
    Guid StreamId,
    Guid TenantId,
    string Title,
    string Status,
    DateTime CreatedAt,
    DateTime? PublishedAt,
    int ViewerPeak,
    int? DurationMinutes);

/// <summary>Dòng grant per-tenant cho SystemAdmin — Livestream_Enabled (admin-grant-only).</summary>
public record LivestreamGrantItem(Guid TenantId, string TenantName, bool Enabled);

/// <summary>Tin chat livestream — ephemeral ring buffer, không persist (W3).</summary>
public record LiveChatMessage(
    Guid Id,
    Guid StreamId,
    Guid SenderId,
    string SenderName,
    string Text,
    DateTime SentAtUtc);

/// <summary>POST /api/livestreams/{id}/chat body.</summary>
public record SendLiveChatRequest(string Text, string? SenderName);

/// <summary>MediaMTX externalAuthenticationURL payload (subset dùng).</summary>
public class MediamtxAuthRequest
{
    public string? User { get; set; }
    public string? Password { get; set; }
    public string? Ip { get; set; }
    public string? Action { get; set; }     // "publish" | "read"
    public string? Path { get; set; }       // "live/{sessionId}"
    public string? Protocol { get; set; }   // "rtmp" | "webrtc" | "hls" ...
    public string? Query { get; set; }      // "secret=sk_..."
}

/// <summary>MediaMTX runOnPublish / runOnUnpublish hook payload.</summary>
public class MediamtxHookRequest
{
    public string? Path { get; set; }
    public string? Query { get; set; }
}
