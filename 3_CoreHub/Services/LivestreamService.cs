using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using VanAn.Shared.Domain.Common;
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

    /// <summary>comms-matrix card #4: exists-check nhẹ cho LiveChatHub.JoinLive — session
    /// tồn tại + global switch ON = viewable (gate giống <see cref="GetPublicAsync"/>: mọi
    /// status kể cả Created/Ended vì trang watch public vẫn render; chặn GUID bịa/enumerate).</summary>
    Task<bool> IsViewableAsync(Guid streamId, CancellationToken ct = default);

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

    /// <summary>Global kill switch (Livestream_GlobalEnabled) — legal gate, OFF = toàn bộ đóng.</summary>
    Task<bool> IsGlobalEnabledAsync(CancellationToken ct = default);

    /// <summary>Admin monitor: tất cả session đang Live (IgnoreQueryFilters, mọi tenant).</summary>
    Task<IReadOnlyList<LivestreamAdminItem>> ListLiveAllAsync(CancellationToken ct = default);

    /// <summary>SystemAdmin force-end: Ended + revoke key + chốt phí + kick mediamtx (abuse lever).</summary>
    Task<bool> ForceEndAsync(Guid streamId, CancellationToken ct = default);

    /// <summary>PU4 (FR-PU4.3): checkout enforce — trả session live-state + map productId→livePrice
    /// cho các món liveOnly. Session không tồn tại → check rỗng (đơn đi tiếp bình thường).
    /// Controller dùng để: reject liveOnly item khi session không Live/sai tenant, và
    /// override UnitPrice = livePrice (server-side, không tin giá client gửi).</summary>
    Task<LiveOrderCheck> CheckLiveOrderAsync(Guid liveSessionId, IEnumerable<Guid> productIds, CancellationToken ct = default);
}

/// <summary>Livestream URLs — ingest (rtmp) + playback (hls) base, inject qua config.</summary>
public class LivestreamOptions
{
    public const string SectionName = "Livestream";
    /// <summary>rtmp://live.timlathay.com — seller publish base.</summary>
    public string IngestBaseUrl { get; set; } = "rtmp://live.timlathay.com";
    /// <summary>https://live.timlathay.com — viewer HLS base.</summary>
    public string PlaybackBaseUrl { get; set; } = "https://live.timlathay.com";
    /// <summary>http://{live-vps-internal}:9997 — mediamtx control API (VPC-internal only,
    /// force-end kick DELETE /v3/paths/delete/live/{id}).</summary>
    public string MediamtxApiUrl { get; set; } = "";
}

public class LivestreamService(
    IVanAnDbContext db,
    IShopFeatureSettingsService featureSettings,
    IOptions<LivestreamOptions> options,
    ILogger<LivestreamService> logger,
    IMeteringClient? metering = null,
    IMeteringTenantAttributeResolver? attrResolver = null,
    IAuditTrailService? audit = null,
    ILiveChatService? chat = null,
    IFeatureFlagService? featureFlags = null,
    IHttpClientFactory? httpFactory = null,
    ILiveNotifyService? liveNotify = null) : ILivestreamService
{
    private const string KeyPrefix = "sk_";
    /// <summary>W4: rate-card code — phút phát sóng, charge seller (D7).</summary>
    public const string MeteringServiceCode = "live.minutes";

    /// <summary>D10 — free quota: 100 phút phát sóng/tháng miễn phí, vượt → trừ ví.</summary>
    public const int FreeMonthlyMinutes = 100;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Global kill switch — legal gate (FeatureFlag "Livestream_GlobalEnabled",
    /// default OFF). Null dep = host không wire flag (test) → treat as ON.</summary>
    private Task<bool> GlobalOnAsync(CancellationToken ct)
        => featureFlags == null
            ? Task.FromResult(true)
            : featureFlags.IsEnabledAsync("Livestream_GlobalEnabled", false, ct);

    public Task<bool> IsGlobalEnabledAsync(CancellationToken ct = default) => GlobalOnAsync(ct);

    public async Task<(LivestreamSessionEntity Session, string PlainKey)> CreateAsync(
        Guid tenantId, string? title, CancellationToken ct = default)
    {
        if (!await GlobalOnAsync(ct))
            throw new InvalidOperationException("Livestream đang tạm đóng trên toàn hệ thống.");
        if (!await featureSettings.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Livestream_Enabled), ct))
            throw new InvalidOperationException("Livestream_Enabled chưa được cấp — liên hệ quản trị nền tảng.");

        string plainKey = MintKey();
        var session = new LivestreamSessionEntity(
            new TenantId(tenantId), Hash(plainKey),
            string.IsNullOrWhiteSpace(title) ? "Livestream" : title.Trim()[..Math.Min(200, title.Trim().Length)]);
        db.LivestreamSessions.Add(session);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream session {Id} created for tenant {TenantId}", session.Id, tenantId);
        _ = AuditAsync($"livestream.key-minted session={session.Id}");
        return (session, plainKey);
    }

    public async Task<LivestreamPublicDto?> GetPublicAsync(Guid streamId, CancellationToken ct = default)
    {
        if (!await GlobalOnAsync(ct)) return null; // global OFF → playback đóng
        var s = await db.LivestreamSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == streamId, ct);
        return s == null ? null : await ToPublicDtoAsync(s, ct);
    }

    public async Task<bool> IsViewableAsync(Guid streamId, CancellationToken ct = default)
    {
        if (!await GlobalOnAsync(ct)) return false; // global OFF → playback đóng
        return await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(x => x.Id == streamId, ct);
    }

    public async Task<LivestreamPublicDto?> GetLiveByTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await GlobalOnAsync(ct)) return null; // badge tắt theo kill switch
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

        if (!await GlobalOnAsync(ct))
            return (false, session.Id, "feature disabled");
        if (!await featureSettings.IsEnabledAsync(session.TenantId.Value, nameof(ShopFeatureSettingsDto.Livestream_Enabled), ct))
        {
            _ = AuditAsync($"livestream.publish-denied session={session.Id} reason=flag-off");
            return (false, session.Id, "flag off");
        }

        // W4 (D7/D10): wallet deny-gate — ví cạn + rate card Deny → reject publish.
        // Fail-open khi metering chưa wire (null) hoặc check lỗi (null result).
        // D10 free quota: chưa dùng hết 100 phút/tháng → không gate ví.
        if (metering != null && await MonthUsedMinutesAsync(session.TenantId, DateTime.UtcNow, ct) >= FreeMonthlyMinutes)
        {
            var attrs = attrResolver != null
                ? await attrResolver.ResolveAsync(session.TenantId.Value, ct)
                : null;
            var check = await metering.CheckBalanceAsync(session.TenantId.Value, MeteringServiceCode, attrs, ct);
            if (check?.Deny == true)
            {
                _ = AuditAsync($"livestream.publish-denied session={session.Id} reason=wallet-empty balance={check.Balance}");
                return (false, session.Id, "Ví phí nền tảng đã hết — nạp thêm để phát live.");
            }
        }

        return (true, session.Id, "ok");
    }

    public async Task<bool> OnPublishAsync(string? path, CancellationToken ct = default)
    {
        var session = await FindByPathAsync(path, ct);
        if (session == null) return false;
        session.MarkLive(DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream {Id} → LIVE", session.Id);
        _ = AuditAsync($"livestream.publish-started session={session.Id}");
        // PU2: fire-and-forget push "đang live" cho subscriber — KHÔNG block webhook
        // (mediamtx đang chờ); notify tự tạo scope riêng + fail-open.
        if (liveNotify != null)
            _ = liveNotify.NotifyLiveAsync(session.TenantId.Value, session.Id, session.Title);
        return true;
    }

    public async Task<bool> OnUnpublishAsync(string? path, CancellationToken ct = default)
    {
        var session = await FindByPathAsync(path, ct);
        if (session == null) return false;
        // D4-resume: KHÔNG end ngay — publisher rớt 4G vài phút là chuyện thường;
        // Larix auto-reconnect → publish hook → MarkLive resume. Watchdog chốt
        // Ended + accrue sau ReconnectGrace nếu không ai quay lại.
        session.MarkInterrupted(DateTime.UtcNow);
        // W5: chốt viewer peak tại lúc interrupt (hub counter track peak lũy theo phiên).
        if (chat != null) session.ReportViewerPeak(chat.GetViewerPeak(session.Id));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream {Id} → INTERRUPTED (grace resume window)", session.Id);
        _ = AuditAsync($"livestream.publish-interrupted session={session.Id}");
        return true;
    }

    public async Task<bool> EndAsync(Guid tenantId, Guid streamId, CancellationToken ct = default)
    {
        var session = await FindOwnedAsync(tenantId, streamId, ct);
        if (session == null) return false;
        // Billing end = InterruptedAt nếu đang offline (phút thật có tín hiệu), else now.
        session.MarkEnded(session.InterruptedAt ?? DateTime.UtcNow);
        if (chat != null) session.ReportViewerPeak(chat.GetViewerPeak(session.Id));
        await db.SaveChangesAsync(ct);
        await AccrueMinutesAsync(session, ct);
        // Cắt publisher zombie — RTMP có thể vẫn chạy dù session đã Ended.
        _ = KickMediamtxAsync(session.Id);
        return true;
    }

    public async Task<string?> RotateKeyAsync(Guid tenantId, Guid streamId, CancellationToken ct = default)
    {
        if (!await GlobalOnAsync(ct)) return null;
        var session = await FindOwnedAsync(tenantId, streamId, ct);
        if (session == null) return null;
        string plainKey = MintKey();
        session.RotateKey(Hash(plainKey));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Livestream {Id} key rotated", session.Id);
        _ = AuditAsync($"livestream.key-revoked session={session.Id}");
        return plainKey;
    }

    public async Task<bool> UpdatePinnedItemsAsync(
        Guid tenantId, Guid streamId, IReadOnlyList<LivestreamPinnedItem> items, CancellationToken ct = default)
    {
        if (items.Count > LivestreamSessionEntity.MaxPinnedItems)
            throw new ArgumentOutOfRangeException(nameof(items), $"Tối đa {LivestreamSessionEntity.MaxPinnedItems} món ghim.");
        // PU4: giá live phải thấp hơn giá gốc — null = chỉ giới hạn availability.
        if (items.Any(i => i.LivePrice.HasValue && i.LivePrice.Value >= i.Price))
            throw new ArgumentException("Giá live phải thấp hơn giá gốc.", nameof(items));
        if (!await GlobalOnAsync(ct)) return false;
        var session = await FindOwnedAsync(tenantId, streamId, ct);
        if (session == null) return false;
        session.SetPinnedItems(items.Count == 0 ? null : JsonSerializer.Serialize(items, JsonOpts));
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<LiveOrderCheck> CheckLiveOrderAsync(
        Guid liveSessionId, IEnumerable<Guid> productIds, CancellationToken ct = default)
    {
        var session = await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == liveSessionId, ct);
        if (session == null)
            return new LiveOrderCheck(false, Guid.Empty, new Dictionary<Guid, decimal?>());

        var liveOnly = new Dictionary<Guid, decimal?>();
        if (!string.IsNullOrEmpty(session.PinnedItemsJson))
        {
            var pinned = JsonSerializer.Deserialize<List<LivestreamPinnedItem>>(session.PinnedItemsJson, JsonOpts) ?? [];
            var wanted = productIds.ToHashSet();
            foreach (var p in pinned.Where(p => p.LiveOnly && wanted.Contains(p.ProductId)))
                liveOnly[p.ProductId] = p.LivePrice;
        }
        return new LiveOrderCheck(
            session.Status == LivestreamSessionEntity.StatusLive,
            session.TenantId.Value,
            liveOnly);
    }

    // ── Admin (SystemAdmin) — monitor + enforcement ──────────────

    public async Task<IReadOnlyList<LivestreamAdminItem>> ListLiveAllAsync(CancellationToken ct = default)
    {
        var rows = await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Status == LivestreamSessionEntity.StatusLive)
            .OrderByDescending(x => x.PublishedAt)
            .Take(200)
            .ToListAsync(ct);
        var now = DateTime.UtcNow;
        return rows.Select(s => new LivestreamAdminItem(
            s.Id, s.TenantId.Value, s.Title, StatusName(s.Status),
            s.CreatedAt, s.PublishedAt, s.ViewerPeak,
            s.PublishedAt.HasValue ? (int)Math.Max(0, (now - s.PublishedAt.Value).TotalMinutes) : null))
            .ToList();
    }

    public async Task<bool> ForceEndAsync(Guid streamId, CancellationToken ct = default)
    {
        var session = await db.LivestreamSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == streamId, ct);
        if (session == null) return false;
        var wasLive = session.Status == LivestreamSessionEntity.StatusLive;
        session.MarkEnded(session.InterruptedAt ?? DateTime.UtcNow);
        // Revoke key — publisher không reconnect được sau khi bị cắt.
        session.RotateKey(Hash(MintKey()));
        if (chat != null) session.ReportViewerPeak(chat.GetViewerPeak(session.Id));
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Livestream {Id} FORCE-ENDED by admin (wasLive={WasLive})", session.Id, wasLive);
        _ = AuditAsync($"livestream.force-end session={session.Id} tenant={session.TenantId.Value}");
        if (wasLive) await AccrueMinutesAsync(session, ct);
        // Kick mediamtx path — cắt publisher + tất cả readers ngay lập tức.
        // Fail-open: DB đã Ended; kick lỗi chỉ log (stream tự chết khi publisher ngắt).
        _ = KickMediamtxAsync(session.Id);
        return true;
    }

    /// <summary>mediamtx control API: DELETE /v3/paths/delete/{name} — kill path =
    /// ngắt RTMP publisher + mọi HLS reader. Chỉ chạy khi có MediamtxApiUrl cấu hình
    /// (VPC-internal). Không chặn luồng chính — fire-and-forget có log.</summary>
    private async Task KickMediamtxAsync(Guid sessionId)
    {
        var baseUrl = options.Value.MediamtxApiUrl;
        if (httpFactory == null || string.IsNullOrEmpty(baseUrl)) return;
        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/v3/paths/delete/{Uri.EscapeDataString($"live/{sessionId}")}";
            using var resp = await httpFactory.CreateClient().DeleteAsync(url);
            logger.LogInformation("mediamtx kick live/{Id} → {Status}", sessionId, (int)resp.StatusCode);
        }
        catch (Exception ex) { logger.LogWarning(ex, "mediamtx kick failed live/{Id}", sessionId); }
    }

    public async Task<IReadOnlyList<LivestreamHistoryItem>> ListHistoryAsync(
        Guid tenantId, int take, CancellationToken ct = default)
    {
        if (!await GlobalOnAsync(ct)) return [];
        var tid = new TenantId(tenantId);
        var rows = await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tid)
            .OrderByDescending(x => x.CreatedAt)
            .Take(Math.Clamp(take, 1, 100))
            .ToListAsync(ct);
        return rows.Select(s => new LivestreamHistoryItem(
            s.Id, s.Title, StatusName(s.Status), s.CreatedAt, s.PublishedAt, s.EndedAt, s.ViewerPeak,
            s.PublishedAt.HasValue ? (int)Math.Max(0, ((s.EndedAt ?? DateTime.UtcNow) - s.PublishedAt.Value).TotalMinutes) : null,
            s.InterruptedAt))
            .ToList();
    }

    // ── W4: metering accrual + security audit ────────────────────

    /// <summary>Chốt phút phát sóng → live.minutes usage event (fire-safe — metering
    /// lỗi chỉ log, không chặn webhook; reconcile bù sau). Quantity = phút thực tế.</summary>
    internal async Task AccrueMinutesAsync(LivestreamSessionEntity session, CancellationToken ct)
    {
        if (metering == null || !session.PublishedAt.HasValue) return;
        var end = session.EndedAt ?? DateTime.UtcNow;
        var minutes = (decimal)Math.Max(0, (end - session.PublishedAt.Value).TotalMinutes);
        if (minutes <= 0) return;
        // D10 free quota: chỉ charge phần vượt FreeMonthlyMinutes trong tháng.
        // Total đã gồm session hiện tại → billable = min(minutes, total − quota).
        var totalThisMonth = await MonthUsedMinutesAsync(session.TenantId, session.PublishedAt.Value, ct);
        var billable = Math.Min(minutes, Math.Max(0m, totalThisMonth - FreeMonthlyMinutes));
        if (billable <= 0) return;
        try
        {
            var attrs = attrResolver != null
                ? await attrResolver.ResolveAsync(session.TenantId.Value, ct)
                : null;
            var ok = await metering.RecordUsageAsync(new MeteringUsageEvent(
                session.TenantId.Value, MeteringServiceCode, billable, "minute",
                end, $"livestream:{session.Id}:minutes",
                TaskRef: session.Id.ToString()), attrs, ct);
            if (!ok)
                logger.LogWarning("live.minutes accrual FAILED for session {Id} ({Min}m) — reconcile cần bù", session.Id, billable);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "live.minutes accrual error session {Id} — fire-safe", session.Id);
        }
    }

    /// <summary>D10 — tổng phút đã phát trong tháng UTC chứa <paramref name="asOfUtc"/>
    /// (session đang live tính đến now). Nguồn truth = livestream_sessions, không query
    /// metering — quota là policy caller-side (rate-card không có field free-quota).</summary>
    internal async Task<decimal> MonthUsedMinutesAsync(TenantId tenantId, DateTime asOfUtc, CancellationToken ct)
    {
        var monthStart = new DateTime(asOfUtc.Year, asOfUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = await db.LivestreamSessions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.PublishedAt != null && x.PublishedAt >= monthStart)
            .Select(x => new { x.PublishedAt, x.EndedAt })
            .ToListAsync(ct);
        var now = DateTime.UtcNow;
        return rows.Sum(r => (decimal)Math.Max(0, ((r.EndedAt ?? now) - r.PublishedAt!.Value).TotalMinutes));
    }

    /// <summary>SecurityEvent audit — best-effort (AuditLog queue, toggle-gated).
    /// TenantContext trống ở webhook context là chấp nhận được (audit còn description+session id).</summary>
    private async Task AuditAsync(string description)
    {
        if (audit == null) return;
        try { await audit.LogSecurityEventAsync(AuditActionType.SecurityAlert, description); }
        catch (Exception ex) { logger.LogWarning(ex, "livestream audit write failed"); }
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

    // mediamtx path = "live/{sessionId}" (xem mediamtx.yml paths '~^live/') → HLS manifest
    // phục vụ tại /live/{id}/index.m3u8. nginx live.timlathay.com proxy root → mediamtx:8888,
    // không có /hls/ prefix rewrite — RV fix 2026-12-01 (viewer quay vòng vì 404 manifest).
    public string PlaybackUrl(Guid sessionId)
        => $"{options.Value.PlaybackBaseUrl.TrimEnd('/')}/live/{sessionId}/index.m3u8";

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
            PlaybackUrl(s.Id), pinned, s.ViewerPeak, s.InterruptedAt);
    }

    private static string StatusName(int status) => status switch
    {
        LivestreamSessionEntity.StatusLive => "live",
        LivestreamSessionEntity.StatusEnded => "ended",
        _ => "created"
    };
}
