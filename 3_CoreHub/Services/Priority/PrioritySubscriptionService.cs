using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>Kết quả subscribe — Success kèm checkout URL (link mới hoặc link đang chờ).</summary>
public sealed record PrioritySubscribeResult(
    bool Success,
    string? Error,
    Guid? MembershipId,
    Guid? SubscriptionId,
    Guid? GatewayPaymentId,
    decimal? PriceVnd,
    string? CheckoutUrl)
{
    public static PrioritySubscribeResult Fail(string error)
        => new(false, error, null, null, null, null, null);
}

/// <summary>View cho KhachLink membership card — level + hạn + trạng thái gia hạn.</summary>
public sealed record PriorityMembershipView(
    Guid? MembershipId,
    Guid CustomerId,
    PriorityMembershipLevel Level,
    PriorityMembershipStatus Status,
    DateTime? StartedAt,
    Guid? SubscriptionId,
    SubscriptionPeriod? Period,
    PrioritySubscriptionStatus? SubscriptionStatus,
    decimal? PriceVnd,
    DateTime? CurrentPeriodStart,
    DateTime? CurrentPeriodEnd,
    bool AutoRenew,
    DateTime? GraceUntil,
    DateTime? CancelledAt,
    string? PendingCheckoutUrl,
    PlanIssuingTenant? ScopedTenant = null);

/// <summary>Kết quả xử lý payment confirm cho subscription.</summary>
public enum PaymentConfirmResult
{
    /// <summary>Đã activate/gia hạn thành công.</summary>
    Applied = 0,
    /// <summary>Webhook replay — payment đã xử lý trước đó, no-op.</summary>
    AlreadyProcessed = 1,
    /// <summary>Payment không tồn tại / không phải của subscription nào.</summary>
    PaymentMissing = 2,
    /// <summary>Payment tồn tại nhưng không phải loại priority-subscription.</summary>
    NotSubscriptionPayment = 3,
}

/// <summary>
/// PR3B: abstraction nhỏ để subscription service tạo payment link mà không nắm
/// PaymentGatewayService nguyên cục (testable + tách dep). Impl quay lại
/// PaymentGatewayService.CreateSubscriptionLinkAsync.
/// </summary>
public interface IPriorityPaymentLinkService
{
    Task<PriorityPaymentLink> CreateLinkAsync(
        Guid subscriptionId, decimal amountVnd, SubscriptionPeriod period, string? returnUrl = null, CancellationToken ct = default);
}

public sealed record PriorityPaymentLink(Guid GatewayPaymentId, string CheckoutUrl);

/// <summary>PR3B: subscription lifecycle surface — customer-facing (X-Customer-Token boundary).</summary>
public interface IPrioritySubscriptionService
{
    Task<PriorityMembershipView> GetMyMembershipAsync(
        Guid customerId, DateTime? nowUtc = null, CancellationToken ct = default);
    Task<PrioritySubscribeResult> SubscribeAsync(
        Guid customerId, SubscriptionPeriod period, string? returnUrl = null,
        DateTime? nowUtc = null, CancellationToken ct = default);
    Task<bool> CancelAsync(
        Guid customerId, string? reason, DateTime? nowUtc = null, CancellationToken ct = default);
    Task<PaymentConfirmResult> HandlePaymentConfirmedAsync(
        Guid gatewayPaymentId, DateTime? nowUtc = null, CancellationToken ct = default);

    /// <summary>PR6C (SRS v2.2): mua theo plan catalog — vé VIP / membership unified.
    /// Payment confirm → activate + grant credit vào ví (burn-down economics).</summary>
    Task<PrioritySubscribeResult> SubscribePlanAsync(
        Guid customerId, string planCode, string? returnUrl = null,
        DateTime? nowUtc = null, CancellationToken ct = default);

    /// <summary>PR6C: catalog plans đang bán — cho plan picker UI.</summary>
    Task<IReadOnlyList<PriorityPlanView>> GetActivePlansAsync(CancellationToken ct = default);
}

/// <summary>View plan cho picker — giá/thời hạn/quyền lợi snapshot từ catalog.</summary>
public sealed record PriorityPlanView(
    string Code, string NameVi, int DurationDays, decimal PriceVnd,
    bool AutoRenew, bool GrantsAnnualDiscount, CreditExpiryPolicy ExpiryPolicy,
    PlanIssuingTenant? IssuingTenant = null);

/// <summary>PR7C (SRS v2.3 §6.1): tenant phát hành của silo plan — null = plan platform.</summary>
public sealed record PlanIssuingTenant(Guid Id, string Name);

/// <summary>
/// PR3B (task card §4.2): subscription lifecycle — subscribe/cancel/payment-confirm/read.
/// KHÔNG auto-charge: mọi kỳ đều qua payment link; webhook confirm → activate/gia hạn.
/// Entities global (TenantId.Empty) nên mọi query dùng IgnoreQueryFilters + filter
/// CustomerId (just-in-code comment per master plan §2.7). Privacy features không bao
/// giờ gate theo Level (SRS §11.3) — Level chỉ cho quyền lợi platform.
/// </summary>
public class PrioritySubscriptionService(
    IVanAnDbContext db,
    IPriorityPaymentLinkService paymentLinks,
    IConfiguration config,
    INotificationCenterService? notify = null,
    IOutboxRepository? outbox = null,
    ILogger<PrioritySubscriptionService>? logger = null,
    IPriorityCreditWalletService? wallet = null,
    IPriorityMechanismGate? mechanismGate = null,
    IPrioritySalesModeResolver? salesModeResolver = null)
    : IPrioritySubscriptionService
{
    public async Task<PrioritySubscribeResult> SubscribeAsync(
        Guid customerId, SubscriptionPeriod period, string? returnUrl = null,
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        if (!IsEnabled())
            return PrioritySubscribeResult.Fail("membership_disabled");
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var price = PriceFor(period);
        if (price <= 0)
            return PrioritySubscribeResult.Fail("price_not_configured");

        // Global rows — CustomerId-scoped query (membership là customer-global, không theo tenant).
        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.CustomerId == customerId, ct);
        if (membership == null)
        {
            membership = PriorityMembership.Create(customerId, now);
            db.PriorityMemberships.Add(membership);
        }

        var open = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.MembershipId == membership.Id
                && s.Status != PrioritySubscriptionStatus.Expired)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (open != null)
        {
            if (open.Status == PrioritySubscriptionStatus.PendingPayment)
            {
                if (open.IsPendingExpired(now, PendingTtlHours()))
                {
                    open.Expire();
                }
                else
                {
                    // Re-subscribe khi đang chờ → trả lại link hiện có (T1c).
                    await db.SaveChangesAsync(ct);
                    return new PrioritySubscribeResult(true, null, membership.Id, open.Id,
                        open.PendingGatewayPaymentId, open.PriceVnd, open.PendingCheckoutUrl);
                }
            }
            else if (open.Status == PrioritySubscriptionStatus.Cancelled)
            {
                // Cancelled-in-window: đã trả kỳ này → re-subscribe tạo kỳ mới sau khi hết hạn.
                if (open.IsEffectiveAt(now))
                    return PrioritySubscribeResult.Fail("already_subscribed");
                open.Expire();
            }
            else
            {
                return PrioritySubscribeResult.Fail("already_subscribed");
            }
        }

        var sub = PrioritySubscription.CreatePending(membership.Id, customerId, period, price);
        db.PrioritySubscriptions.Add(sub);
        try
        {
            var link = await paymentLinks.CreateLinkAsync(sub.Id, price, period, returnUrl, ct);
            sub.AttachPendingPayment(link.GatewayPaymentId, link.CheckoutUrl);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Priority subscribe: payment link failed for customer {CustomerId}", customerId);
            return PrioritySubscribeResult.Fail("payment_link_failed");
        }
        await db.SaveChangesAsync(ct);
        return new PrioritySubscribeResult(true, null, membership.Id, sub.Id,
            sub.PendingGatewayPaymentId, price, sub.PendingCheckoutUrl);
    }

    public async Task<PaymentConfirmResult> HandlePaymentConfirmedAsync(
        Guid gatewayPaymentId, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var gp = await db.GatewayPayments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == gatewayPaymentId, ct);
        if (gp == null) return PaymentConfirmResult.PaymentMissing;
        if (!gp.IsSubscriptionPayment) return PaymentConfirmResult.NotSubscriptionPayment;

        var sub = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == gp.ReferenceId, ct);
        if (sub == null) return PaymentConfirmResult.PaymentMissing;

        // Replay: sub đã Active và không còn pending → webhook trước đã xử lý (T8).
        if (gp.Status == GatewayPaymentStatus.Paid && sub.PendingGatewayPaymentId != gp.Id)
            return PaymentConfirmResult.AlreadyProcessed;
        if (sub.PendingGatewayPaymentId != gp.Id)
            return PaymentConfirmResult.AlreadyProcessed; // link cũ của kỳ khác — bỏ qua

        if (gp.Status == GatewayPaymentStatus.Pending)
            gp.MarkPaid(providerReference: null);

        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == sub.MembershipId, ct);
        if (membership == null)
        {
            logger?.LogError("Priority subscription {Id} references missing membership {Mid}", sub.Id, sub.MembershipId);
            return PaymentConfirmResult.PaymentMissing;
        }

        var oldLevel = membership.Level;
        if (sub.Status == PrioritySubscriptionStatus.PendingPayment)
            sub.Activate(now);
        else if (sub.Status is PrioritySubscriptionStatus.Active
            or PrioritySubscriptionStatus.Grace
            or PrioritySubscriptionStatus.Cancelled)
            // Trả link sau cancel = paid-for value — gia hạn bình thường (AutoRenew vẫn giữ false).
            sub.Renew(now);
        else
            return PaymentConfirmResult.AlreadyProcessed;

        membership.SetLevel(PriorityMembershipLevel.Premium, now);
        membership.SetStatus(PriorityMembershipStatus.Active, now);

        // PR6C (SRS v2.2): plan-driven purchase → grant credit vào ví. Idempotent theo paymentId —
        // webhook replay không double-grant (wallet tự dedupe). Credit amount = giá đã trả snapshot.
        if (wallet != null && sub.PlanCode != null)
        {
            await wallet.GrantPurchaseAsync(
                sub.CustomerId, sub.PlanCode, sub.PriceVnd,
                sub.CreditExpiryPolicy ?? CreditExpiryPolicy.ExpiresWithDuration,
                sub.DurationDays ?? 30, gp.Id, now, ct,
                attributedTenantId: sub.ScopedTenantId);
        }
        await EmitPaidAsync(sub, gp, now, ct);
        if (oldLevel != PriorityMembershipLevel.Premium)
            await EmitMembershipChangedAsync(outbox, membership, oldLevel, now, ct);
        await NotifyAsync(sub.CustomerId, "Thanh toán Vạn An Priority thành công",
            $"Gói {(sub.Period == SubscriptionPeriod.Annual ? "năm" : "tháng")} đã kích hoạt — hạn {sub.CurrentPeriodEnd:dd/MM/yyyy}.",
            "priority-subscription-paid", sub.Id, ct);
        await db.SaveChangesAsync(ct);
        return PaymentConfirmResult.Applied;
    }

    public async Task<IReadOnlyList<PriorityPlanView>> GetActivePlansAsync(CancellationToken ct = default)
    {
        var plans = (await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .Where(p => p.IsActive)
            .ToListAsync(ct))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.PriceVnd).ToList();

        // PR7C (SRS v2.3 §6.1): silo plans só aparecem enquanto o tenant mantém VipSiloEnabled
        // (linha de versão corrente: EffectiveTo null, maior Version — mesmo critério do resolver).
        var siloTenantIds = plans.Where(p => p.TenantId != TenantId.Empty)
            .Select(p => p.TenantId).Distinct().ToList();
        var enabledTenantIds = new HashSet<TenantId>();
        var tenantNames = new Dictionary<TenantId, string>();
        if (siloTenantIds.Count > 0)
        {
            enabledTenantIds = (await db.TenantPriorityConfigs.IgnoreQueryFilters()
                    .Where(c => siloTenantIds.Contains(c.TenantId) && c.EffectiveTo == null)
                    .ToListAsync(ct))
                .GroupBy(c => c.TenantId)
                .Select(g => g.OrderByDescending(c => c.Version).First())
                .Where(c => c.VipSiloEnabled)
                .Select(c => c.TenantId)
                .ToHashSet();
            tenantNames = await db.Tenants.IgnoreQueryFilters()
                .Where(t => siloTenantIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        }

        return plans
            .Where(p => p.TenantId == TenantId.Empty || enabledTenantIds.Contains(p.TenantId))
            .Select(p => new PriorityPlanView(
                p.Code, p.NameVi, p.DurationDays, p.PriceVnd,
                p.AutoRenew, p.GrantsAnnualDiscount, p.ExpiryPolicy,
                p.TenantId == TenantId.Empty ? null
                    : new PlanIssuingTenant(p.TenantId.Value, tenantNames.GetValueOrDefault(p.TenantId, string.Empty))))
            .ToList();
    }

    public async Task<PrioritySubscribeResult> SubscribePlanAsync(
        Guid customerId, string planCode, string? returnUrl = null,
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        if (!IsEnabled())
            return PrioritySubscribeResult.Fail("membership_disabled");
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();

        var plan = await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Code == planCode, ct);
        if (plan == null) return PrioritySubscribeResult.Fail("plan_not_found");
        if (!plan.IsActive) return PrioritySubscribeResult.Fail("plan_inactive");
        if (plan.PriceVnd <= 0) return PrioritySubscribeResult.Fail("price_not_configured");

        // PR7C (SRS v2.3 §5.1): plan silo só pode ser comprado enquanto o tenant mantém VipSiloEnabled.
        if (plan.TenantId != TenantId.Empty && salesModeResolver != null)
        {
            var mode = await salesModeResolver.GetEffectiveModeAsync(plan.TenantId.Value, ct);
            if (mode != PrioritySalesMode.Silo)
                return PrioritySubscribeResult.Fail("silo_not_enabled");
        }

        // Mechanism gate (SRS v2.1): vé → VipTicket, membership → Subscription — global-level.
        if (mechanismGate != null)
        {
            var mechanism = plan.Mechanism ?? PriorityMechanism.Subscription;
            if (!await mechanismGate.IsActiveAsync(mechanism, tenantId: null, ct))
                return PrioritySubscribeResult.Fail("mechanism_disabled");
        }

        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.CustomerId == customerId, ct);
        if (membership == null)
        {
            membership = PriorityMembership.Create(customerId, now);
            db.PriorityMemberships.Add(membership);
        }

        var open = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.MembershipId == membership.Id
                && s.Status != PrioritySubscriptionStatus.Expired)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (open != null)
        {
            if (open.Status == PrioritySubscriptionStatus.PendingPayment)
            {
                if (open.IsPendingExpired(now, PendingTtlHours()))
                {
                    open.Expire();
                }
                else if (open.PlanCode == plan.Code)
                {
                    // Re-subscribe cùng plan khi đang chờ → trả lại link hiện có (idempotent UX).
                    await db.SaveChangesAsync(ct);
                    return new PrioritySubscribeResult(true, null, membership.Id, open.Id,
                        open.PendingGatewayPaymentId, open.PriceVnd, open.PendingCheckoutUrl);
                }
                else
                {
                    // Pending plan khác → expire link cũ, tạo mới theo plan khách chọn.
                    open.Expire();
                }
            }
            else if (open.Status == PrioritySubscriptionStatus.Cancelled)
            {
                if (open.IsEffectiveAt(now))
                    return PrioritySubscribeResult.Fail("already_subscribed");
                open.Expire();
            }
            else
            {
                // Pilot limitation: 1 open sub tại một thời điểm — vé active chưa mua được membership.
                return PrioritySubscribeResult.Fail("already_subscribed");
            }
        }

        var period = !plan.AutoRenew ? SubscriptionPeriod.Ticket
            : plan.DurationDays > 62 ? SubscriptionPeriod.Annual
            : SubscriptionPeriod.Monthly;
        var sub = PrioritySubscription.CreatePending(membership.Id, customerId, period, plan.PriceVnd,
            planCode: plan.Code, durationDays: plan.DurationDays, autoRenew: plan.AutoRenew,
            creditExpiryPolicy: plan.ExpiryPolicy,
            scopedTenantId: plan.TenantId == TenantId.Empty ? null : plan.TenantId.Value);
        db.PrioritySubscriptions.Add(sub);
        try
        {
            var link = await paymentLinks.CreateLinkAsync(sub.Id, plan.PriceVnd, period, returnUrl, ct);
            sub.AttachPendingPayment(link.GatewayPaymentId, link.CheckoutUrl);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Priority subscribe-plan: payment link failed for customer {CustomerId}", customerId);
            return PrioritySubscribeResult.Fail("payment_link_failed");
        }
        await db.SaveChangesAsync(ct);
        return new PrioritySubscribeResult(true, null, membership.Id, sub.Id,
            sub.PendingGatewayPaymentId, plan.PriceVnd, sub.PendingCheckoutUrl);
    }

    public async Task<bool> CancelAsync(
        Guid customerId, string? reason, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var sub = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.CustomerId == customerId
                && s.Status != PrioritySubscriptionStatus.Expired)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (sub == null) return false;

        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == sub.MembershipId, ct);

        if (sub.Status == PrioritySubscriptionStatus.PendingPayment)
        {
            sub.Expire(); // chưa trả → hủy hẳn, không có period để giữ hiệu lực
        }
        else
        {
            sub.Cancel(now, reason); // idempotent ở entity
            membership?.SetStatus(PriorityMembershipStatus.Cancelled, now);
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PriorityMembershipView> GetMyMembershipAsync(
        Guid customerId, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.CustomerId == customerId, ct);
        if (membership == null)
        {
            return new PriorityMembershipView(null, customerId, PriorityMembershipLevel.Free,
                PriorityMembershipStatus.None, null, null, null, null, null, null, null,
                false, null, null, null);
        }

        var sub = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.MembershipId == membership.Id)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (sub != null && sub.IsPendingExpired(now, PendingTtlHours()))
        {
            sub.Expire(); // lazy expiry — T4
            await db.SaveChangesAsync(ct);
        }

        PlanIssuingTenant? scopedTenant = null;
        if (sub?.ScopedTenantId is { } scopedId && scopedId != Guid.Empty)
        {
            var name = await db.Tenants.IgnoreQueryFilters()
                .Where(t => t.Id == new TenantId(scopedId))
                .Select(t => t.Name)
                .FirstOrDefaultAsync(ct);
            scopedTenant = new PlanIssuingTenant(scopedId, name ?? string.Empty);
        }

        return new PriorityMembershipView(membership.Id, customerId, membership.Level,
            membership.Status, membership.StartedAt, sub?.Id, sub?.Period, sub?.Status,
            sub?.PriceVnd, sub?.CurrentPeriodStart, sub?.CurrentPeriodEnd,
            sub?.AutoRenew ?? false, sub?.GraceUntil, sub?.CancelledAt, sub?.PendingCheckoutUrl,
            scopedTenant);
    }

    // ── internals ───────────────────────────────────────────────────────────

    private async Task EmitPaidAsync(PrioritySubscription sub, GatewayPayment gp, DateTime now, CancellationToken ct)
    {
        if (outbox == null) return;
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId = sub.CustomerId,
            subscriptionId = sub.Id,
            gatewayPaymentId = gp.Id,
            amountVnd = gp.Amount,
            period = sub.Period.ToString(),
            occurredAtUtc = now,
        });
        // Hook point cho e-invoice obligation (D-LEGAL.4/OQ-4) + audit/notify consumers.
        await outbox.EnqueueAsync(new OutboxEvent(
            TenantId.Empty, new ElectronicInvoiceId(Guid.Empty),
            EventTypes.PrioritySubscriptionPaid, payload, correlationId: sub.Id), ct);
    }

    internal static async Task EmitMembershipChangedAsync(
        IOutboxRepository? outbox, PriorityMembership m, PriorityMembershipLevel oldLevel,
        DateTime now, CancellationToken ct)
    {
        if (outbox == null) return;
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId = m.CustomerId,
            membershipId = m.Id,
            oldLevel = oldLevel.ToString(),
            newLevel = m.Level.ToString(),
            status = m.Status.ToString(),
            occurredAtUtc = now,
        });
        await outbox.EnqueueAsync(new OutboxEvent(
            TenantId.Empty, new ElectronicInvoiceId(Guid.Empty),
            EventTypes.PriorityMembershipChanged, payload, correlationId: m.Id), ct);
    }

    private async Task NotifyAsync(Guid customerId, string title, string body,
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
            // Notify fail không được làm giao dịch subscription fail (pattern PaymentGatewayService).
            logger?.LogWarning(ex, "Priority membership notification failed for customer {CustomerId}", customerId);
        }
    }

    private bool IsEnabled()
        // Card §kill-switch: PrioritySubscription:Enabled=false → subscribe disabled,
        // membership display ẩn; subscription active vẫn honored đến hết kỳ (OQ-1:
        // deploy flag OFF chờ product validation — chỉ subscribe mới bị chặn).
        => !string.Equals(config["PrioritySubscription:Enabled"], "false", StringComparison.OrdinalIgnoreCase);

    private int PendingTtlHours()
        => int.TryParse(config["PriorityMembership:PendingPaymentTtlHours"], out var h) && h > 0 ? h : 72;

    private decimal PriceFor(SubscriptionPeriod period)
        => decimal.TryParse(
            config[period == SubscriptionPeriod.Annual
                ? "PriorityMembership:AnnualPriceVnd" : "PriorityMembership:MonthlyPriceVnd"],
            out var p) ? p : 0m;
}
