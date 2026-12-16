using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>
/// PR2B (task card §4.3): fan-out sau check-in — KHÔNG nằm trong transaction DB,
/// được gọi AFTER commit bởi PriorityVisitSessionService. B10 fail-open cho
/// notification: lỗi push/SignalR không làm hỏng check-in — mọi nhánh try/catch.
///
/// Luồng: eligibility (shift+role) → SignalR ping group tenant → WebPush tới
/// từng StaffPushSubscription active của eligible staff. 410/404 → deactivate.
/// </summary>
public interface IPriorityStaffNotificationService
{
    Task NotifySessionCreatedAsync(PriorityVisitSession session, CancellationToken ct);
}

public sealed class PriorityStaffNotificationService(
    ShopERPDbContext db,
    IPriorityStaffEligibilityService eligibility,
    IPriorityRealtimeNotifier realtime,
    IStaffPushSender pushSender,
    IShopFeatureSettingsService? featureSettings = null,
    ILogger<PriorityStaffNotificationService>? logger = null) : IPriorityStaffNotificationService
{
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task NotifySessionCreatedAsync(PriorityVisitSession session, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        var tenantId = session.TenantId.Value;

        // Regression guard 1: flag OFF → không fan-out gì cả.
        try
        {
            if (featureSettings is not null
                && !await featureSettings.IsEnabledAsync(tenantId, "Priority_Enabled", ct))
            {
                logger?.LogDebug("Priority fan-out skipped — Priority_Enabled OFF tenant={TenantId}", tenantId);
                return;
            }
        }
        catch (Exception ex)
        {
            // Flag unreadable → skip fan-out (an toàn hơn là bắn nhầm khi flag hỏng).
            logger?.LogWarning(ex, "Priority fan-out skipped — feature flag unreadable tenant={TenantId}", tenantId);
            return;
        }

        // Step 4 (card): SignalR ping cho group tenant — luôn bắn (membership đã auth
        // qua realtime token; không eligible → không ai nghe, ping vô hại).
        try
        {
            await realtime.NotifySessionChangedAsync(
                new PrioritySessionChangedPayload(
                    session.Id, tenantId, session.Status.ToString(), DateTime.UtcNow), ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Priority fan-out: SignalR ping failed session={SessionId}", session.Id);
        }

        // Steps 1–2: active shifts + role Staff/Owner + IsActive.
        IReadOnlyList<EligibleStaffMember> eligible;
        try
        {
            eligible = await eligibility.GetEligibleStaffAsync(tenantId, ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Priority fan-out: eligibility query failed tenant={TenantId}", tenantId);
            return; // không suy diễn eligibility khi query hỏng — skip push (vẫn ping)
        }

        if (eligible.Count == 0)
        {
            logger?.LogDebug("Priority fan-out: no eligible staff on-shift tenant={TenantId}", tenantId);
            return;
        }

        // Step 5: WebPush tới active subscriptions của eligible users — payload không PII.
        var eligibleIds = eligible.Select(e => e.StaffUserId).ToHashSet();
        List<StaffPushSubscription> subs;
        try
        {
            subs = await db.StaffPushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.TenantId == session.TenantId && s.IsActive && !s.IsDeleted)
                .ToListAsync(ct);
            subs = subs.Where(s => eligibleIds.Contains(s.StaffUserId)).ToList();
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Priority fan-out: subscription query failed tenant={TenantId}", tenantId);
            return;
        }

        var payload = JsonSerializer.Serialize(new
        {
            type = "priority_session",
            title = "Khách ưu tiên vừa check-in",
            body = "Mở Priority Inbox để xem thông tin được chia sẻ",
            actionUrl = "/priority/inbox",
            data = new { sessionId = session.Id, actionUrl = "/priority/inbox" }
        }, PayloadJson);

        foreach (var sub in subs)
        {
            try
            {
                var outcome = await pushSender.SendAsync(sub.SubscriptionJson, payload, ct);
                switch (outcome)
                {
                    case StaffPushSendOutcome.Sent:
                        sub.Renew();
                        break;
                    case StaffPushSendOutcome.SubscriptionGone:
                        sub.MarkAsInactive();
                        break;
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Priority fan-out: push send threw for sub={SubId}", sub.Id);
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Priority fan-out: subscription lifecycle save failed");
        }
    }
}
