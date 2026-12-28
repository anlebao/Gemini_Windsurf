using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

public enum RenewalCycleResult { Disabled = 0, Ran = 1 }

/// <summary>
/// PR3B (task card §4.3): renewal cycle — sweep mỗi lần job tick (1h):
///   1. PendingPayment quá TTL → Expired (lazy-expiry sweep).
///   2. Active + AutoRenew + chưa có pending link + sắp hết hạn → phát payment link
///      renewal + nhắc T-7/T-3/T-1 (dedupe per milestone per kỳ).
///   3. Active quá CurrentPeriodEnd → Grace + GraceUntil.
///   4. Grace quá GraceUntil / Cancelled quá period end → Expired + membership downgrade.
/// Idempotent: PendingGatewayPaymentId guard chặn double-link khi job chạy trùng (T9).
/// </summary>
public class PrioritySubscriptionRenewalService(
    IVanAnDbContext db,
    IPriorityPaymentLinkService paymentLinks,
    IConfiguration config,
    INotificationCenterService? notify = null,
    IOutboxRepository? outbox = null,
    ILogger<PrioritySubscriptionRenewalService>? logger = null)
{
    public async Task<RenewalCycleResult> RunCycleAsync(
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        if (string.Equals(config["PrioritySubscription:RenewalJobEnabled"], "false",
                StringComparison.OrdinalIgnoreCase))
            return RenewalCycleResult.Disabled;

        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var ttlHours = PendingTtlHours();
        var graceDays = GraceDays();
        var offsets = ReminderOffsets();
        var maxOffset = offsets.Length > 0 ? offsets.Max() : 7;

        // Global rows — subscriptions là customer-global (TenantId.Empty), mọi query
        // IgnoreQueryFilters + scope theo CustomerId/MembershipId (master plan §2.7).
        var subs = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.Status != PrioritySubscriptionStatus.Expired)
            .ToListAsync(ct);
        if (subs.Count == 0) return RenewalCycleResult.Ran;

        var memberships = await db.PriorityMemberships.IgnoreQueryFilters()
            .Where(m => subs.Select(s => s.MembershipId).Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, ct);

        foreach (var sub in subs)
        {
            try
            {
                await ProcessAsync(sub, memberships, now, ttlHours, graceDays, offsets, maxOffset, ct);
            }
            catch (Exception ex)
            {
                // catch-per-item: 1 subscription lỗi không được kéo chết cả job (pattern NatsSyncWorker).
                logger?.LogError(ex, "Priority renewal cycle: subscription {Id} failed", sub.Id);
            }
        }
        await db.SaveChangesAsync(ct);
        return RenewalCycleResult.Ran;
    }

    private async Task ProcessAsync(
        PrioritySubscription sub,
        Dictionary<Guid, PriorityMembership> memberships,
        DateTime now, int ttlHours, int graceDays, int[] offsets, int maxOffset,
        CancellationToken ct)
    {
        memberships.TryGetValue(sub.MembershipId, out var membership);

        // 1. PendingPayment quá TTL → Expired (sweep-side của lazy expiry).
        if (sub.IsPendingExpired(now, ttlHours))
        {
            sub.Expire();
            return;
        }
        if (sub.Status == PrioritySubscriptionStatus.PendingPayment)
            return;

        // 2. Cancelled quá period end → Expired + downgrade.
        if (sub.Status == PrioritySubscriptionStatus.Cancelled)
        {
            if (sub.CurrentPeriodEnd.HasValue && now > sub.CurrentPeriodEnd.Value)
            {
                sub.Expire();
                await ExpireMembershipAsync(membership, sub, now, ct);
            }
            return; // Cancelled → KHÔNG phát link, KHÔNG nhắc.
        }

        // 3. Grace quá GraceUntil → Expired + downgrade.
        if (sub.Status == PrioritySubscriptionStatus.Grace)
        {
            if (sub.GraceUntil.HasValue && now > sub.GraceUntil.Value)
            {
                sub.Expire();
                await ExpireMembershipAsync(membership, sub, now, ct);
            }
            return;
        }

        // ── Active ──
        if (!sub.CurrentPeriodEnd.HasValue) return;
        var periodEnd = sub.CurrentPeriodEnd.Value;

        if (now > periodEnd)
        {
            // SRS v2.2 (PR6C): vé ngắn hạn non-renewable — KHÔNG grace, hết hạn expire ngay.
            if (sub.Period == SubscriptionPeriod.Ticket)
            {
                sub.Expire();
                await ExpireMembershipAsync(membership, sub, now, ct);
                return;
            }
            // Quá hạn chưa trả → Grace.
            sub.StartGrace(graceDays);
            membership?.SetStatus(PriorityMembershipStatus.Grace, now);
            await NotifyCustomerAsync(sub.CustomerId,
                "Gói Vạn An Priority đã quá hạn",
                $"Gói của bạn đã quá hạn ngày {periodEnd:dd/MM/yyyy}. Thanh toán trong "
                + $"{graceDays} ngày (đến {sub.GraceUntil:dd/MM/yyyy}) để không mất quyền lợi Premium.",
                $"priority-grace-{periodEnd:yyyyMMdd}", sub.Id, ct);
            return;
        }

        if (!sub.AutoRenew) return;

        var daysLeft = (periodEnd - now).TotalDays;
        if (daysLeft > maxOffset) return;

        // Phát link renewal 1 lần duy nhất (PendingGatewayPaymentId guard — T9).
        if (!sub.PendingGatewayPaymentId.HasValue)
        {
            var link = await paymentLinks.CreateLinkAsync(sub.Id, sub.PriceVnd, sub.Period, ct: ct);
            sub.AttachPendingPayment(link.GatewayPaymentId, link.CheckoutUrl);
        }

        // Nhắc tại các mốc đã qua — dedupe theo (refType d{offset}-yyyyMMdd, subId) ở
        // notification-center, job chạy lại không spam (T13).
        foreach (var offset in offsets.Where(o => daysLeft <= o))
        {
            await NotifyCustomerAsync(sub.CustomerId,
                "Vạn An Priority sắp hết hạn",
                $"Gói Priority của bạn hết hạn ngày {periodEnd:dd/MM/yyyy} — "
                + $"gia hạn {sub.PriceVnd.ToString("N0", new CultureInfo("vi-VN"))}đ "
                + $"/{(sub.Period == SubscriptionPeriod.Annual ? "năm" : "tháng")} để giữ quyền lợi Premium.",
                $"priority-renewal-d{offset}-{periodEnd:yyyyMMdd}", sub.Id, ct);
            sub.MarkReminderSent(now);
        }
    }

    private async Task ExpireMembershipAsync(
        PriorityMembership? membership, PrioritySubscription sub, DateTime now, CancellationToken ct)
    {
        if (membership == null) return;
        var oldLevel = membership.Level;
        membership.SetLevel(PriorityMembershipLevel.Free, now);
        membership.SetStatus(PriorityMembershipStatus.Expired, now);
        if (oldLevel != membership.Level)
        {
            await PrioritySubscriptionService.EmitMembershipChangedAsync(outbox, membership, oldLevel, now, ct);
            await NotifyCustomerAsync(sub.CustomerId,
                "Gói Vạn An Priority đã hết hạn",
                "Gói Premium của bạn đã hết hạn sau thời gian gia hạn — tài khoản về gói miễn phí.",
                $"priority-expired-{sub.Id:N}", sub.Id, ct);
        }
    }

    private async Task NotifyCustomerAsync(Guid customerId, string title, string body,
        string referenceType, Guid referenceId, CancellationToken ct)
    {
        if (notify == null) return;
        try
        {
            await notify.CreateForCustomerAsync(customerId, NotificationCategory.Loyalty,
                title, body, actionUrl: "/profile",
                referenceType: referenceType, referenceId: referenceId, ct: ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Priority renewal notification failed for customer {CustomerId}", customerId);
        }
    }

    private int PendingTtlHours()
        => int.TryParse(config["PriorityMembership:PendingPaymentTtlHours"], out var h) && h > 0 ? h : 72;

    private int GraceDays()
        => int.TryParse(config["PriorityMembership:GraceDays"], out var d) && d > 0 ? d : 7;

    private int[] ReminderOffsets()
    {
        var raw = config["PriorityMembership:ReminderOffsetsDays"] ?? "7,3,1";
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var v) ? v : 0)
            .Where(v => v > 0).OrderByDescending(v => v).ToArray();
    }
}
