using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// M1 (SRS v2.1 ONB-A5): T-2h vé expiry notification — quét lots Open sắp hết hạn trong
/// window (now, now+horizon], nhắc khách dùng nốt credit qua in-app + push.
/// Idempotent: pre-check referenceType "credit-expiry-notice" + referenceId lot.Id
/// (NotificationCenter cũng dedupe built-in làm defense-in-depth) — scan interval ngắn
/// hơn window không bao giờ gửi trùng. Fail-open per-lot.
/// </summary>
public class PriorityCreditExpiryNoticeService(
    IVanAnDbContext db,
    INotificationCenterService? notificationCenter = null,
    PushNotificationService? push = null,
    ILogger<PriorityCreditExpiryNoticeService>? logger = null)
{
    public const string ReferenceType = "credit-expiry-notice";

    /// <summary>Quét + notify. Trả về số lot đã gửi nhắc trong cycle này.</summary>
    public async Task<int> NotifyExpiringLotsAsync(
        TimeSpan? horizon = null, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var window = horizon ?? TimeSpan.FromHours(2);
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var limit = now.Add(window);

        var dueSoon = await db.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.Status == CreditLotStatus.Open
                        && l.ExpiresAt != null
                        && l.ExpiresAt > now
                        && l.ExpiresAt <= limit
                        && l.RemainingVnd > 0)
            .ToListAsync(ct);
        if (dueSoon.Count == 0) return 0;

        var accountIds = dueSoon.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.PriorityCreditAccounts.IgnoreQueryFilters()
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.CustomerId, ct);

        var lotIds = dueSoon.Select(l => l.Id).ToList();
        var alreadyNotified = (await db.PushNotificationDeliveries.IgnoreQueryFilters()
                .Where(d => d.ReferenceType == ReferenceType && lotIds.Contains(d.ReferenceId ?? Guid.Empty))
                .Select(d => d.ReferenceId)
                .ToListAsync(ct))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToHashSet();

        var notified = 0;
        foreach (var lot in dueSoon)
        {
            if (alreadyNotified.Contains(lot.Id)) continue;
            if (!accounts.TryGetValue(lot.AccountId, out var customerId)) continue;
            try
            {
                var expiryLocal = lot.ExpiresAt!.Value.ToLocalTime();
                var title = "Credit vé VIP sắp hết hạn";
                var body = $"Bạn còn {lot.RemainingVnd:N0}đ credit vé — hết hạn lúc {expiryLocal:HH:mm dd/MM}. Ghé quán dùng nốt nhé!";
                if (notificationCenter is not null)
                {
                    await notificationCenter.CreateForCustomerAsync(
                        customerId, NotificationCategory.Loyalty, title, body,
                        actionUrl: "/priority/wallet",
                        referenceType: ReferenceType, referenceId: lot.Id, ct);
                }
                if (push is not null)
                {
                    await push.SendPromoNotificationAsync(customerId, title, body, "/priority/wallet");
                }
                notified++;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Expiry notice failed for lot {LotId} — skip", lot.Id);
            }
        }
        return notified;
    }
}
