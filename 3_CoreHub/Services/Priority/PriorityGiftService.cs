using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Payments;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>Kết quả tạo gift — Success kèm claim code + checkout URL cho người mua.</summary>
public sealed record GiftCreateResult(
    bool Success, string? Error, string? Code, string? CheckoutUrl, Guid? GiftId)
{
    public static GiftCreateResult Fail(string error) => new(false, error, null, null, null);
}

/// <summary>Kết quả redeem.</summary>
public sealed record GiftRedeemResult(
    bool Success, string? Error, Guid? SubscriptionId, string? PlanNameVi)
{
    public static GiftRedeemResult Fail(string error) => new(false, error, null, null);
}

/// <summary>Thông tin public của gift code — cho claim page (KHÔNG lộ PII người mua/nhận).</summary>
public sealed record GiftInfoView(
    bool Found, string? Status, string? PlanNameVi, int? DurationDays,
    bool Claimable, DateTime? ClaimExpiresAtUtc);

public enum GiftPaymentConfirmResult
{
    Applied = 0,
    AlreadyProcessed = 1,
    PaymentMissing = 2,
    NotGiftPayment = 3,
}

/// <summary>
/// PR6F (SRS v2.1 ONB-4): gift VIP lifecycle — mua tặng qua claim code.
/// Người mua thanh toán (platform-level payment như subscription) → code claimable →
/// người nhận redeem → kích hoạt subscription + credit cho CHÍNH NGƯỜI NHẬN.
/// Anti-abuse: code entropy 50 bits (10 chars × alphabet 32 không nhầm lẫn) + unique index
/// + single-use + claim window 30 ngày + overlap subscription reject như purchase.
/// </summary>
/// <summary>PR6F: abstraction nhỏ để gift service tạo payment link testable — mirror
/// IPriorityPaymentLinkService pattern của subscription. Impl quay lại
/// PaymentGatewayService.CreateGiftLinkAsync.</summary>
public interface IPriorityGiftPaymentLinkService
{
    Task<GatewayPayment> CreateLinkAsync(
        Guid giftCodeId, decimal amountVnd, string description, string? returnUrl = null,
        CancellationToken ct = default);
}

/// <summary>Production adapter — wrap PaymentGatewayService.CreateGiftLinkAsync.</summary>
public sealed class PriorityGiftPaymentLinkService(PaymentGatewayService gateway) : IPriorityGiftPaymentLinkService
{
    public Task<GatewayPayment> CreateLinkAsync(
        Guid giftCodeId, decimal amountVnd, string description, string? returnUrl = null,
        CancellationToken ct = default)
        => gateway.CreateGiftLinkAsync(giftCodeId, amountVnd, description, returnUrl, ct);
}

public interface IPriorityGiftService
{
    Task<GiftCreateResult> CreateGiftAsync(
        Guid purchaserCustomerId, string planCode, string? returnUrl = null,
        DateTime? nowUtc = null, CancellationToken ct = default);

    Task<GiftPaymentConfirmResult> HandlePaymentConfirmedAsync(
        Guid gatewayPaymentId, DateTime? nowUtc = null, CancellationToken ct = default);

    Task<GiftRedeemResult> RedeemAsync(
        string code, Guid customerId, DateTime? nowUtc = null, CancellationToken ct = default);

    Task<GiftInfoView> GetGiftInfoAsync(string code, CancellationToken ct = default);
}

public class PriorityGiftService(
    IVanAnDbContext db,
    IPriorityGiftPaymentLinkService paymentLinks,
    IPriorityCreditWalletService? wallet = null,
    IPriorityMechanismGate? mechanismGate = null,
    INotificationCenterService? notify = null,
    ILogger<PriorityGiftService>? logger = null)
    : IPriorityGiftService
{
    // Alphabet không nhầm lẫn — bỏ 0/O/1/I/L. 32 chars × 10 vị trí = 50 bits entropy.
    private const string CodeAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    private const int CodeLength = 10;

    public async Task<GiftCreateResult> CreateGiftAsync(
        Guid purchaserCustomerId, string planCode, string? returnUrl = null,
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();

        var plan = await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Code == planCode, ct);
        if (plan == null) return GiftCreateResult.Fail("plan_not_found");
        if (!plan.IsActive) return GiftCreateResult.Fail("plan_inactive");
        if (plan.PriceVnd <= 0) return GiftCreateResult.Fail("price_not_configured");

        if (mechanismGate != null)
        {
            var mechanism = plan.Mechanism ?? PriorityMechanism.Subscription;
            if (!await mechanismGate.IsActiveAsync(mechanism, tenantId: null, ct))
                return GiftCreateResult.Fail("mechanism_disabled");
        }

        // Unique code — retry tối đa 5 lần nếu trùng (xác suất negligible nhưng unique index bắt).
        PriorityGiftCode? gift = null;
        for (var attempt = 0; attempt < 5 && gift == null; attempt++)
        {
            var code = GenerateCode();
            var exists = await db.PriorityGiftCodes.IgnoreQueryFilters()
                .AnyAsync(g => g.Code == code, ct);
            if (!exists)
                gift = PriorityGiftCode.Create(code, plan.Code, purchaserCustomerId, now);
        }
        if (gift == null) return GiftCreateResult.Fail("code_generation_failed");

        db.PriorityGiftCodes.Add(gift);

        try
        {
            var description = $"Vanan An Priority gift {plan.NameVi} — PG{gift.Id:N}";
            var gp = await paymentLinks.CreateLinkAsync(gift.Id, plan.PriceVnd, description, returnUrl, ct);
            await db.SaveChangesAsync(ct);
            return new GiftCreateResult(true, null, gift.Code, gp.CheckoutUrl, gift.Id);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Gift payment link creation failed for plan {Plan}", planCode);
            return GiftCreateResult.Fail("payment_link_failed");
        }
    }

    public async Task<GiftPaymentConfirmResult> HandlePaymentConfirmedAsync(
        Guid gatewayPaymentId, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var gp = await db.GatewayPayments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == gatewayPaymentId, ct);
        if (gp == null) return GiftPaymentConfirmResult.PaymentMissing;
        if (!gp.IsGiftPayment) return GiftPaymentConfirmResult.NotGiftPayment;

        var gift = await db.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == gp.ReferenceId, ct);
        if (gift == null) return GiftPaymentConfirmResult.PaymentMissing;
        if (gift.Status != PriorityGiftStatus.PendingPayment)
            return GiftPaymentConfirmResult.AlreadyProcessed; // webhook replay

        gift.MarkClaimable(gp.Id, now);
        await NotifyAsync(gift.PurchaserCustomerId, "Gift VIP đã sẵn sàng",
            $"Mã tặng {gift.Code} đã kích hoạt — gửi mã này cho người bạn muốn tặng. Hạn dùng mã: {gift.ClaimExpiresAtUtc:dd/MM/yyyy}.",
            "priority-gift-claimable", gift.Id, ct);
        await db.SaveChangesAsync(ct);
        return GiftPaymentConfirmResult.Applied;
    }

    public async Task<GiftRedeemResult> RedeemAsync(
        string code, Guid customerId, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return GiftRedeemResult.Fail("code_required");
        if (customerId == Guid.Empty) return GiftRedeemResult.Fail("customer_required");
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var normalized = NormalizeCode(code);

        var gift = await db.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Code == normalized, ct);
        if (gift == null) return GiftRedeemResult.Fail("code_not_found");

        // Lazy expiry — sweep không cần worker riêng ở quy mô pilot.
        gift.ExpireIfOverdue(now);

        if (gift.Status == PriorityGiftStatus.Expired)
        {
            await db.SaveChangesAsync(ct);
            return GiftRedeemResult.Fail("code_expired");
        }
        if (gift.Status == PriorityGiftStatus.Redeemed)
            return GiftRedeemResult.Fail("code_already_redeemed");
        if (gift.Status == PriorityGiftStatus.PendingPayment)
            return GiftRedeemResult.Fail("payment_pending");

        var plan = await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Code == gift.PlanCode, ct);
        if (plan == null) return GiftRedeemResult.Fail("plan_not_found");

        // Activation mirror purchase flow: membership + subscription active + credit grant.
        var membership = await db.PriorityMemberships.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.CustomerId == customerId, ct);
        if (membership == null)
        {
            membership = PriorityMembership.Create(customerId, now);
            db.PriorityMemberships.Add(membership);
        }

        var openSub = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.MembershipId == membership.Id
                && s.Status != PrioritySubscriptionStatus.Expired)
            .FirstOrDefaultAsync(ct);
        if (openSub != null && openSub.Status != PrioritySubscriptionStatus.PendingPayment)
            return GiftRedeemResult.Fail("already_subscribed");
        if (openSub != null)
            openSub.Expire(); // pending link cũ của redeemer — hủy, kích hoạt quà luôn

        var period = !plan.AutoRenew ? SubscriptionPeriod.Ticket
            : plan.DurationDays > 62 ? SubscriptionPeriod.Annual
            : SubscriptionPeriod.Monthly;
        var sub = PrioritySubscription.CreatePending(membership.Id, customerId, period, plan.PriceVnd,
            planCode: plan.Code, durationDays: plan.DurationDays, autoRenew: plan.AutoRenew,
            creditExpiryPolicy: plan.ExpiryPolicy,
            scopedTenantId: plan.TenantId == TenantId.Empty ? null : plan.TenantId.Value);
        db.PrioritySubscriptions.Add(sub);
        sub.Activate(now);

        membership.SetLevel(PriorityMembershipLevel.Premium, now);
        membership.SetStatus(PriorityMembershipStatus.Active, now);

        // Credit grant — idempotency key theo gift payment id: replay-safe.
        if (wallet != null && gift.GatewayPaymentId.HasValue)
        {
            await wallet.GrantPurchaseAsync(
                customerId, plan.Code, plan.PriceVnd,
                plan.ExpiryPolicy, plan.DurationDays, gift.GatewayPaymentId.Value, now, ct,
                attributedTenantId: plan.TenantId == TenantId.Empty ? null : plan.TenantId.Value);
        }

        gift.Redeem(customerId, sub.Id, now);
        await db.SaveChangesAsync(ct);

        await NotifyAsync(customerId, "Bạn đã nhận được gift VIP",
            $"Gói {plan.NameVi} đã kích hoạt — hạn {sub.CurrentPeriodEnd:dd/MM/yyyy}. Chúc bạn trải nghiệm vui!",
            "priority-gift-redeemed", gift.Id, ct);
        await NotifyAsync(gift.PurchaserCustomerId, "Gift VIP đã được nhận",
            $"Mã {gift.Code} vừa được người nhận kích hoạt thành công.",
            "priority-gift-received-notice", gift.Id, ct);
        await db.SaveChangesAsync(ct);

        return new GiftRedeemResult(true, null, sub.Id, plan.NameVi);
    }

    public async Task<GiftInfoView> GetGiftInfoAsync(string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return new GiftInfoView(false, null, null, null, false, null);
        var normalized = NormalizeCode(code);
        var gift = await db.PriorityGiftCodes.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(g => g.Code == normalized, ct);
        if (gift == null) return new GiftInfoView(false, null, null, null, false, null);

        var plan = await db.PriorityPlanCatalogs.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(p => p.Code == gift.PlanCode, ct);

        var now = DateTime.UtcNow;
        var claimable = gift.Status == PriorityGiftStatus.Claimable
            && (!gift.ClaimExpiresAtUtc.HasValue || now <= gift.ClaimExpiresAtUtc.Value);
        return new GiftInfoView(true, gift.Status.ToString(), plan?.NameVi, plan?.DurationDays,
            claimable, gift.ClaimExpiresAtUtc);
    }

    private static string NormalizeCode(string code)
    {
        var flat = code.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
        // Canonical storage form có dash XXXXX-XXXXX — input không dash thì chèn lại.
        return flat.Length == CodeLength ? $"{flat[..5]}-{flat[5..]}" : flat;
    }

    private static string GenerateCode()
    {
        var chars = new char[CodeLength];
        Span<byte> bytes = stackalloc byte[CodeLength];
        RandomNumberGenerator.Fill(bytes);
        for (var i = 0; i < CodeLength; i++)
            chars[i] = CodeAlphabet[bytes[i] % CodeAlphabet.Length];
        // Format XXXXX-XXXXX cho dễ đọc/dictate qua điện thoại.
        return $"{new string(chars[..5])}-{new string(chars[5..])}";
    }

    private async Task NotifyAsync(Guid customerId, string title, string body,
        string referenceType, Guid referenceId, CancellationToken ct)
    {
        if (notify == null) return;
        try
        {
            await notify.CreateForCustomerAsync(customerId, NotificationCategory.Loyalty,
                title, body, actionUrl: null, referenceType: referenceType, referenceId: referenceId, ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Gift notification failed — non-fatal");
        }
    }
}
