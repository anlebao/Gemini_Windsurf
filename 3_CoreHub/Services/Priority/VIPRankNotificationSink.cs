using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR2E (SRS §6): VIPRankChanged rank-UP notification — tái dùng channel hiện có
/// (NotificationCenterService in-app + PushNotificationService web push), không xây
/// channel mới. Chỉ gọi khi rank TĂNG (OQ-2: rank giảm do refund → không push).
/// Fail-open: lỗi notify không làm hỏng recompute (caller bọc thêm try/catch).
/// </summary>
public sealed class VIPRankNotificationSink(
    INotificationCenterService? notificationCenter = null,
    PushNotificationService? push = null,
    ILogger<VIPRankNotificationSink>? logger = null) : IVIPRankNotificationSink
{
    public async Task NotifyRankUpAsync(
        TenantId tenantId, Guid customerId, VIPRank newRank, string tenantName, CancellationToken ct = default)
    {
        var rankName = newRank.ToString();
        var title = "Chúc mừng! Bạn vừa đạt hạng " + rankName;
        var body = $"Bạn vừa đạt hạng {rankName} tại {tenantName}. Cảm ơn bạn đã đồng hành!";

        try
        {
            if (notificationCenter is not null)
            {
                await notificationCenter.CreateForCustomerAsync(
                    customerId, NotificationCategory.Loyalty, title, body,
                    actionUrl: "/profile",
                    referenceType: "vip-rank", referenceId: null, ct);
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "VIP rank notification-center failed for customer {CustomerId}", customerId);
        }

        try
        {
            if (push is not null)
            {
                await push.SendPromoNotificationAsync(customerId, title, body, "/profile");
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "VIP rank push failed for customer {CustomerId}", customerId);
        }
    }
}
