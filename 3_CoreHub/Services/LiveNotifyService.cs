using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services;

/// <summary>PU2: trigger "đang live" → push cho khách tenant đã opt-in (FR-PU2).</summary>
public interface ILiveNotifyService
{
    /// <summary>Fire-and-forget từ OnPublishAsync — KHÔNG bao giờ throw (NFR-3 fail-open).</summary>
    Task NotifyLiveAsync(Guid tenantId, Guid streamId, string? sessionTitle, CancellationToken ct = default);
}

/// <summary>
/// PU2: khách opt-in nhận push "🔴 {Shop} đang live" khi session publish.
/// - Flag per-tenant: <c>Livestream_PushNotify</c> (FR-PU2.4)
/// - Rate-cap: tối đa 1 push / 6h / tenant — stamp SystemSettings key "livepush:last:{tenantId}"
///   (riêng khỏi ShopFeatureSettings vì bảng đó sync SQLite→PG — cột trên đó sẽ bị overwrite).
/// - Scope riêng qua IServiceProvider: webhook gọi fire-and-forget, DbContext của request
///   đã dispose → phải tạo scope mới (FR-PU2.1).
/// </summary>
public class LiveNotifyService(IServiceProvider services, ILogger<LiveNotifyService> logger) : ILiveNotifyService
{
    /// <summary>Rate-cap: tối đa 1 push "đang live" mỗi 6h / tenant (FR-PU2.2).</summary>
    public static readonly TimeSpan RateCapWindow = TimeSpan.FromHours(6);
    private static string RateCapKey(Guid tenantId) => $"livepush:last:{tenantId}";

    public async Task NotifyLiveAsync(Guid tenantId, Guid streamId, string? sessionTitle, CancellationToken ct = default)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
            var featureSettings = scope.ServiceProvider.GetRequiredService<IShopFeatureSettingsService>();
            var push = scope.ServiceProvider.GetService<PushNotificationService>(); // null nếu VAPID chưa cấu hình
            await NotifyCoreAsync(db, featureSettings, push, tenantId, streamId, sessionTitle, logger, ct);
        }
        catch (Exception ex)
        {
            // NFR-3 fail-open: notify lỗi KHÔNG được ảnh hưởng publish webhook.
            logger.LogError(ex, "LiveNotify failed for stream {StreamId} (tenant {TenantId})", streamId, tenantId);
        }
    }

    /// <summary>Core logic — internal static cho test trực tiếp (không cần scope giả).</summary>
    internal static async Task NotifyCoreAsync(
        IVanAnDbContext db,
        IShopFeatureSettingsService featureSettings,
        PushNotificationService? push,
        Guid tenantId,
        Guid streamId,
        string? sessionTitle,
        ILogger logger,
        CancellationToken ct = default)
    {
        try
        {
            // FR-PU2.4: flag per-tenant OFF → skip.
            if (!await featureSettings.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Livestream_PushNotify), ct))
            {
                logger.LogInformation("LiveNotify: tenant {TenantId} flag OFF — skip", tenantId);
                return;
            }

            // FR-PU2.2: rate-cap 6h — SystemSettings (không nằm trên bảng sync SQLite→PG).
            var capKey = RateCapKey(tenantId);
            var capRow = await db.SystemSettings.IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.Key == capKey && s.TenantId == new TenantId(tenantId), ct);
            if (capRow != null
                && DateTime.TryParse(capRow.Value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastAt)
                && DateTime.UtcNow - lastAt < RateCapWindow)
            {
                logger.LogInformation("LiveNotify: tenant {TenantId} rate-capped (last {LastAt:O})", tenantId, lastAt);
                return;
            }

            // Chỉ khách tenant này có active push subscription (webhook context → IgnoreQueryFilters).
            var customerIds = await db.PushSubscriptions.IgnoreQueryFilters()
                .Where(s => s.TenantId == new TenantId(tenantId) && s.IsActive)
                .Select(s => s.CustomerId)
                .Distinct()
                .ToListAsync(ct);

            if (customerIds.Count == 0)
            {
                logger.LogInformation("LiveNotify: tenant {TenantId} không có subscriber", tenantId);
                return; // không gửi → không stamp (lần live sau có sub vẫn gửi được)
            }

            var shopName = await db.Tenants.IgnoreQueryFilters()
                .Where(t => t.Id == new TenantId(tenantId))
                .Select(t => t.Name)
                .FirstOrDefaultAsync(ct) ?? "Shop";

            if (push == null)
            {
                logger.LogWarning("LiveNotify: PushNotificationService chưa đăng ký (VAPID?) — skip tenant {TenantId}", tenantId);
                return;
            }

            var title = $"🔴 {shopName} đang live";
            var body = string.IsNullOrWhiteSpace(sessionTitle) ? "Vào xem ngay — deal chỉ có trong live!" : $"{sessionTitle} — vào xem ngay";
            var actionUrl = $"/live/{streamId}";
            var (sent, failed) = await push.SendBulkNotificationAsync(
                customerIds, title, body, actionUrl,
                referenceType: "livestream", referenceId: streamId);

            logger.LogInformation("LiveNotify: stream {StreamId} → sent={Sent} failed={Failed} subs={Subs}",
                streamId, sent, failed, customerIds.Count);

            // Stamp rate-cap sau khi gửi thành công (kể cả sent=0 — đã attempt).
            if (capRow == null)
                db.SystemSettings.Add(new SystemSetting(new TenantId(tenantId), capKey, DateTime.UtcNow.ToString("O")));
            else
                capRow.Update(DateTime.UtcNow.ToString("O"));
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "LiveNotify core failed for stream {StreamId}", streamId);
        }
    }
}
