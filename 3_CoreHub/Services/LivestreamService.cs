using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.Shared.Domain;
using VanAn.Shared.DTOs;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services;

/// <summary>
/// LIVESTREAM (SRS_Livestream_HLS_BanHang_v1.0 — G3 platform + G1 seller control).
/// Control-plane cho phiên live: mint key (lưu SHA-256 hash, plaintext trả 1 lần),
/// verify key cho MediaMTX auth hook, liveness từ publish/unpublish webhook (D4),
/// pinned items ≤5, history cho ShopERP.
/// Metering live.minutes = W4 (accrue PublishedAt→EndedAt window).
/// </summary>
public interface ILivestreamService
{
    /// <summary>Tạo phiên — flag Livestream_Enabled bắt buộc. Trả session + plaintext key (1 lần).</summary>
    Task<(LivestreamSessionEntity Session, string PlainKey)> CreateAsync(Guid tenantId, string? title, CancellationToken ct = default);

    /// <summary>Public playback DTO — viewer page + share link.</summary>
    Task<LivestreamPublicDto?> GetPublicAsync(Guid streamId, CancellationToken ct = default);

    /// <summary>Stream đang Live của tenant (badge storefront) — mới nhất nếu nhiều.</summary>
    Task<LivestreamPublicDto?> GetLiveByTenantAsync(Guid tenantId, CancellationToken ct = default);

    /// <summary>Auth hook: path "live/{sessionId}" + query "secret=sk_..." → key hợp lệ + flag ON?</summary>
    Task<(bool Allowed, Guid SessionId, string Reason)> VerifyPublishAsync(string? path, string? query, CancellationToken ct = default);

    /// <summary>onPublish hook → mark Live + PublishedAt (D4 webhook-truth).</summary>
    Task<bool> OnPublishAsync(string? path, CancellationToken ct = default);

    /// <summary>onUnpublish hook → mark Ended + EndedAt (W4 chốt phí tại đây).</summary>
    Task<bool> OnUnpublishAsync(string? path, CancellationToken ct = default);

    /// <summary>Seller kết thúc chủ động (owner-gate theo tenantId).</summary>
    Task<bool> EndAsync(Guid tenantId, Guid streamId, CancellationToken ct = default);

    /// <summary>Reset stream key — key cũ chết ngay. Trả plaintext key mới (1 lần).</summary>
    Task<string?> RotateKeyAsync(Guid tenantId, Guid streamId, CancellationToken ct = default);

    /// <summary>Pin ≤5 món (snapshot JSON) — realtime push viewer ở W3.</summary>
    Task<bool> UpdatePinnedItemsAsync(Guid tenantId, Guid streamId, IReadOnlyList<LivestreamPinnedItem> items, CancellationToken ct = default);

    /// <summary>History phiên cho ShopERP /live — mới nhất trước.</summary>
    Task<IReadOnlyList<LivestreamHistoryItem>> ListHistoryAsync(Guid tenantId, int take, CancellationToken ct = default);

    /// <summary>URL publish RTMP nhúng secret (trả seller 1 lần cùng key).</summary>
    string PublishUrl(Guid sessionId, string plainKey);

    /// <summary>URL phát HLS công khai.</summary>
    string PlaybackUrl(Guid sessionId);
}

/// <summary>Livestream URLs — ingest (rtmp) + playback (hls) base, inject qua config.</summary>
public class LivestreamOptions
{
    public const string SectionName = "Livestream";
    /// <summary>rtmp://live.timlathay.com — seller publish base.</summary>
    public string IngestBaseUrl { get; set; } = "rtmp://live.timlathay.com";
    /// <summary>https://live.timlathay.com — viewer HLS base.</summary>
    public string PlaybackBaseUrl { get; set; } = "https://live.timlathay.com";
}

public class LivestreamService(
    IVanAnDbContext db,
    IShopFeatureSettingsService featureSettings,
    IOptions<LivestreamOptions> options,
    ILogger<LivestreamService> logger) : ILivestreamService
{
    private const string KeyPrefix = "sk_";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<(LivestreamSessionEntity Session, string PlainKey)> CreateAsync(
        Guid tenantId, string? title, CancellationToken ct = default)
    {
        if (!await featureSettings.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Livestream_Enabled), ct))
            throw new InvalidOperationException("Livestream_Enabled chưa bật — bật trong /settings/shop-features trước.");

        string plainKey = MintKey();
        var session = new LivestreamSessionEntity(
            new TenantId(tenantId), Hash(plainKey),
            string.IsNullOrWhiteSpace(title) ? "Livestream" : title.Trim()[..Math.Min(200, title.Trim().Length)]);
        db.LivestreamSessions.Add(session);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream session {Id} created for tenant {TenantId}", session.Id, tenantId);
        return (session, plainKey);
    }

    public async Task<LivestreamPublicDto?> GetPublicAsync(Guid streamId, CancellationToken ct = default)
    {
        var s = await db.LivestreamSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == streamId, ct);
        return s == null ? null : await ToPublicDtoAsync(s, ct);
    }

    public async Task<LivestreamPublicDto?> GetLiveByTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tid = new TenantId(tenantId);
        var s = await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tid && x.Status == LivestreamSessionEntity.StatusLive)
            .OrderByDescending(x => x.PublishedAt)
            .FirstOrDefaultAsync(ct);
        return s == null ? null : await ToPublicDtoAsync(s, ct);
    }

    public async Task<(bool Allowed, Guid SessionId, string Reason)> VerifyPublishAsync(
        string? path, string? query, CancellationToken ct = default)
    {
        var session = await FindByPathAsync(path, ct);
        if (session == null) return (false, Guid.Empty, "unknown path");
        if (session.Status == LivestreamSessionEntity.StatusEnded)
            return (false, session.Id, "session ended");

        string? secret = ExtractSecret(query);
        if (secret == null || !FixedTimeEquals(Hash(secret), session.StreamKeyHash))
            return (false, session.Id, "bad key");

        if (!await featureSettings.IsEnabledAsync(session.TenantId.Value, nameof(ShopFeatureSettingsDto.Livestream_Enabled), ct))
            return (false, session.Id, "flag off");

        return (true, session.Id, "ok");
    }

    public async Task<bool> OnPublishAsync(string? path, CancellationToken ct = default)
    {
        var session = await FindByPathAsync(path, ct);
        if (session == null) return false;
        session.MarkLive(DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream {Id} → LIVE", session.Id);
        return true;
    }

    public async Task<bool> OnUnpublishAsync(string? path, CancellationToken ct = default)
    {
        var session = await FindByPathAsync(path, ct);
        if (session == null) return false;
        session.MarkEnded(DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream {Id} → ENDED", session.Id);
        return true;
    }

    public async Task<bool> EndAsync(Guid tenantId, Guid streamId, CancellationToken ct = default)
    {
        var session = await FindOwnedAsync(tenantId, streamId, ct);
        if (session == null) return false;
        session.MarkEnded(DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<string?> RotateKeyAsync(Guid tenantId, Guid streamId, CancellationToken ct = default)
    {
        var session = await FindOwnedAsync(tenantId, streamId, ct);
        if (session == null) return null;
        string plainKey = MintKey();
        session.RotateKey(Hash(plainKey));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream {Id} key rotated", session.Id);
        return plainKey;
    }

    public async Task<bool> UpdatePinnedItemsAsync(
        Guid tenantId, Guid streamId, IReadOnlyList<LivestreamPinnedItem> items, CancellationToken ct = default)
    {
        if (items.Count > LivestreamSessionEntity.MaxPinnedItems)
            throw new ArgumentOutOfRangeException(nameof(items), $"Tối đa {LivestreamSessionEntity.MaxPinnedItems} món ghim.");
        var session = await FindOwnedAsync(tenantId, streamId, ct);
        if (session == null) return false;
        session.SetPinnedItems(items.Count == 0 ? null : JsonSerializer.Serialize(items, JsonOpts));
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<LivestreamHistoryItem>> ListHistoryAsync(
        Guid tenantId, int take, CancellationToken ct = default)
    {
        var tid = new TenantId(tenantId);
        var rows = await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tid)
            .OrderByDescending(x => x.CreatedAt)
            .Take(Math.Clamp(take, 1, 100))
            .ToListAsync(ct);
        return rows.Select(s => new LivestreamHistoryItem(
            s.Id, s.Title, StatusName(s.Status), s.CreatedAt, s.PublishedAt, s.EndedAt, s.ViewerPeak,
            s.PublishedAt.HasValue ? (int)Math.Max(0, ((s.EndedAt ?? DateTime.UtcNow) - s.PublishedAt.Value).TotalMinutes) : null))
            .ToList();
    }

    // ── internals ────────────────────────────────────────────────

    private async Task<LivestreamSessionEntity?> FindByPathAsync(string? path, CancellationToken ct)
    {
        // path dạng "live/{sessionId}" (mediamtx path segments)
        var sessionId = ParseSessionId(path);
        if (sessionId == null) return null;
        return await db.LivestreamSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == sessionId.Value, ct);
    }

    private async Task<LivestreamSessionEntity?> FindOwnedAsync(Guid tenantId, Guid streamId, CancellationToken ct)
    {
        var tid = new TenantId(tenantId);
        return await db.LivestreamSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == streamId && x.TenantId == tid, ct);
    }

    internal static Guid? ParseSessionId(string? path)
    {
        // "live/{guid}" hoặc "{guid}"
        if (string.IsNullOrWhiteSpace(path)) return null;
        var tail = path.Trim('/').Split('/')[^1];
        return Guid.TryParse(tail, out var id) ? id : null;
    }

    internal static string? ExtractSecret(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        foreach (var pair in query.Split('&'))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "secret" && kv[1].StartsWith(KeyPrefix))
                return kv[1];
        }
        return null;
    }

    private static string MintKey()
        => KeyPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    internal static string Hash(string key)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    /// <summary>Constant-time so sánh hash — chống timing probe stream key.</summary>
    private static bool FixedTimeEquals(string a, string b)
        => a.Length == b.Length && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public string PublishUrl(Guid sessionId, string plainKey)
        => $"{options.Value.IngestBaseUrl.TrimEnd('/')}/live/{sessionId}?secret={plainKey}";

    public string PlaybackUrl(Guid sessionId)
        => $"{options.Value.PlaybackBaseUrl.TrimEnd('/')}/hls/{sessionId}/index.m3u8";

    private async Task<LivestreamPublicDto> ToPublicDtoAsync(LivestreamSessionEntity s, CancellationToken ct)
    {
        string? slug = await db.Tenants.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.Id == s.TenantId)
            .Select(t => t.Settings!.Slug)
            .FirstOrDefaultAsync(ct);
        var pinned = string.IsNullOrEmpty(s.PinnedItemsJson)
            ? (IReadOnlyList<LivestreamPinnedItem>)[]
            : JsonSerializer.Deserialize<List<LivestreamPinnedItem>>(s.PinnedItemsJson, JsonOpts) ?? [];
        return new LivestreamPublicDto(
            s.Id, s.TenantId.Value, slug, s.Title, StatusName(s.Status),
            PlaybackUrl(s.Id), pinned, s.ViewerPeak);
    }

    private static string StatusName(int status) => status switch
    {
        LivestreamSessionEntity.StatusLive => "live",
        LivestreamSessionEntity.StatusEnded => "ended",
        _ => "created"
    };
}
