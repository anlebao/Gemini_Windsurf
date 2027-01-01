using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR6D (SRS v2.1 ONB-3): owner grant VIP tặng cho khách — credit + membership trial.
/// User decision 2026-12-23: grant = credit (default 50k/30d) + membership trial 30d;
/// quota 20 lượt/tenant/tháng (chống gian lận nội bộ); OQ-3: grant = chi phí marketing
/// tenant, không qua sổ platform — platform chỉ ghi audit.
/// Entities global (TenantId.Empty) → mọi query IgnoreQueryFilters + filter tay.
/// </summary>
public interface IPriorityGrantService
{
    Task<PriorityGrantResult> GrantAsync(
        Guid tenantId, Guid staffUserId, Guid customerId, string reason,
        DateTime? nowUtc = null, CancellationToken ct = default);

    /// <summary>Quota usage tháng hiện tại — cho UI hiển thị "còn X/20 lượt".</summary>
    Task<(int Used, int Quota)> GetQuotaUsageAsync(Guid tenantId, DateTime? nowUtc = null, CancellationToken ct = default);

    /// <summary>Audit: grants của tenant (owner view) hoặc cross-tenant (SystemAdmin, tenantId=null).</summary>
    Task<IReadOnlyList<PriorityGrantAuditRow>> ListGrantsAsync(
        Guid? tenantId, int take = 50, CancellationToken ct = default);
}

public sealed record PriorityGrantResult(
    bool Success,
    string? Error,
    Guid? SubscriptionId,
    decimal CreditGrantedVnd,
    DateTime? MembershipEndsAt,
    int QuotaUsed,
    int QuotaLimit)
{
    public static PriorityGrantResult Fail(string error, int used, int quota)
        => new(false, error, null, 0m, null, used, quota);
}

public sealed record PriorityGrantAuditRow(
    Guid SubscriptionId,
    Guid CustomerId,
    Guid GrantedByUserId,
    Guid GrantedTenantId,
    string Reason,
    DateTime CreatedAtUtc,
    DateTime MembershipEndsAtUtc);

public class PriorityGrantService(
    IVanAnDbContext db,
    IPriorityCreditWalletService wallet,
    INotificationCenterService? notify = null,
    IOutboxRepository? outbox = null,
    ILogger<PriorityGrantService>? logger = null)
    : IPriorityGrantService
{
    // Defaults theo user decision 2026-12-23 — SystemSetting override được (SystemAdmin).
    private const int DefaultMonthlyQuota = 20;
    private const decimal DefaultCreditVnd = 50_000m;
    private const int DefaultCreditDays = 30;
    private const int DefaultMembershipDays = 30;

    private async Task<int> ReadIntSettingAsync(string key, int fallback, CancellationToken ct)
    {
        var row = await db.SystemSettings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct);
        return row is not null && int.TryParse(row.Value, out var v) && v > 0 ? v : fallback;
    }

    private async Task<decimal> ReadDecimalSettingAsync(string key, decimal fallback, CancellationToken ct)
    {
        var row = await db.SystemSettings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct);
        return row is not null && decimal.TryParse(row.Value, out var v) && v > 0 ? v : fallback;
    }

    public async Task<(int Used, int Quota)> GetQuotaUsageAsync(
        Guid tenantId, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var quota = await ReadIntSettingAsync("priority.grant.monthly_quota", DefaultMonthlyQuota, ct);
        var used = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .CountAsync(s => s.GrantedTenantId == tenantId
                && (s.CurrentPeriodStart ?? s.CreatedAt) >= monthStart, ct);
        return (used, quota);
    }

    public async Task<PriorityGrantResult> GrantAsync(
        Guid tenantId, Guid staffUserId, Guid customerId, string reason,
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 10)
        {
            var (u0, q0) = await GetQuotaUsageAsync(tenantId, now, ct);
            return PriorityGrantResult.Fail("reason_min_length", u0, q0);
        }

        var (used, quota) = await GetQuotaUsageAsync(tenantId, now, ct);
        if (used >= quota)
            return PriorityGrantResult.Fail("quota_exceeded", used, quota);

        // Abuse guard: khách đang có subscription hiệu lực → không grant chồng.
        var hasActive = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .AnyAsync(s => s.CustomerId == customerId
                && s.Status != PrioritySubscriptionStatus.Expired
                && s.Status != PrioritySubscriptionStatus.PendingPayment, ct);
        if (hasActive)
            return PriorityGrantResult.Fail("already_active", used, quota);

        // Grant gần nhất còn hiệu lực → chặn grant lặp cùng khách trong tháng.
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var grantedThisMonth = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .AnyAsync(s => s.CustomerId == customerId && s.GrantedByUserId != null
                && (s.CurrentPeriodStart ?? s.CreatedAt) >= monthStart, ct);
        if (grantedThisMonth)
            return PriorityGrantResult.Fail("already_granted_this_month", used, quota);

        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.CustomerId == customerId, ct);
        if (membership == null)
        {
            membership = PriorityMembership.Create(customerId, now);
            db.PriorityMemberships.Add(membership);
        }

        var membershipDays = await ReadIntSettingAsync("priority.grant.membership_days", DefaultMembershipDays, ct);
        var creditVnd = await ReadDecimalSettingAsync("priority.grant.credit_vnd", DefaultCreditVnd, ct);
        var creditDays = await ReadIntSettingAsync("priority.grant.credit_days", DefaultCreditDays, ct);

        var sub = PrioritySubscription.CreateGrant(
            membership.Id, customerId, membershipDays, staffUserId, tenantId, reason, now);
        db.PrioritySubscriptions.Add(sub);

        var oldLevel = membership.Level;
        membership.SetLevel(PriorityMembershipLevel.Premium, now);
        membership.SetStatus(PriorityMembershipStatus.Active, now);
        if (oldLevel != PriorityMembershipLevel.Premium)
            await PrioritySubscriptionService.EmitMembershipChangedAsync(outbox, membership, oldLevel, now, ct);

        // Credit grant — idempotent theo subscription Id (grant key).
        await wallet.GrantPromotionalAsync(
            customerId, creditVnd, creditDays, sub.Id,
            $"Credit tặng từ cửa hàng — {reason.Trim()[..Math.Min(80, reason.Trim().Length)]}",
            now, ct);

        await NotifyAsync(customerId, "Bạn được tặng Vạn An Priority",
            $"Cửa hàng tặng bạn gói VIP {membershipDays} ngày kèm {creditVnd:N0}đ credit — hạn dùng {now.AddDays(creditDays):dd/MM/yyyy}.",
            "priority-membership-granted", sub.Id, ct);

        await db.SaveChangesAsync(ct);
        logger?.LogInformation(
            "Priority grant: tenant {TenantId} staff {StaffId} → customer {CustomerId} sub {SubId} credit {Credit}đ",
            tenantId, staffUserId, customerId, sub.Id, creditVnd);
        return new PriorityGrantResult(true, null, sub.Id, creditVnd, sub.CurrentPeriodEnd, used + 1, quota);
    }

    public async Task<IReadOnlyList<PriorityGrantAuditRow>> ListGrantsAsync(
        Guid? tenantId, int take = 50, CancellationToken ct = default)
    {
        var query = db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.GrantedByUserId != null);
        if (tenantId is not null)
            query = query.Where(s => s.GrantedTenantId == tenantId);
        return await query
            .OrderByDescending(s => s.CreatedAt)
            .Take(Math.Clamp(take, 1, 200))
            .Select(s => new PriorityGrantAuditRow(
                s.Id, s.CustomerId, s.GrantedByUserId!.Value, s.GrantedTenantId!.Value,
                s.GrantReason ?? "", s.CreatedAt, s.CurrentPeriodEnd ?? s.CreatedAt))
            .ToListAsync(ct);
    }

    private async Task NotifyAsync(Guid customerId, string title, string body,
        string type, Guid refId, CancellationToken ct)
    {
        if (notify is null) return;
        try
        {
            await notify.CreateForCustomerAsync(customerId, NotificationCategory.Loyalty,
                title, body, actionUrl: "/priority",
                referenceType: type, referenceId: refId, ct: ct);
        }
        catch (Exception ex) { logger?.LogWarning(ex, "Grant notification failed — non-blocking"); }
    }
}
