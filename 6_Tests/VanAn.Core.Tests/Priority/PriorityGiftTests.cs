using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6F TDD (SRS v2.1 ONB-4): gift VIP — mua tặng qua claim code. Purchase → payment confirm
/// → claimable → người nhận redeem kích hoạt subscription+credit cho CHÍNH MÌNH.
/// Anti-abuse: single-use, expiry 30d, overlap reject, mechanism gate.
/// </summary>
public class PriorityGiftTests
{
    private static readonly Guid Purchaser = Guid.Parse("50000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Redeemer = Guid.Parse("50000000-0000-0000-0000-0000000000a2");
    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FakeGiftLinkService(IVanAnDbContext db) : IPriorityGiftPaymentLinkService
    {
        public int Counter;
        public async Task<GatewayPayment> CreateLinkAsync(
            Guid giftCodeId, decimal amountVnd, string description, string? returnUrl = null,
            CancellationToken ct = default)
        {
            Counter++;
            var url = $"https://pay.test/gift/{giftCodeId:N}-{Counter}";
            var gp = GatewayPayment.CreateForGift(
                TenantId.Empty, giftCodeId, "fake-tingee", $"PG{giftCodeId:N}", amountVnd, url);
            db.GatewayPayments.Add(gp);
            await db.SaveChangesAsync(ct);
            return gp;
        }
    }

    private static (TestContextScope Scope, PriorityGiftService Svc, FakeGiftLinkService Links,
        PriorityCreditWalletService Wallet) CreateSut(bool mechanismOn = true)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var links = new FakeGiftLinkService(scope.Context);
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        var tenantSettings = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var gate = new PriorityMechanismGate(scope.Context, tenantSettings, new MemoryCache(new MemoryCacheOptions()));
        var svc = new PriorityGiftService(scope.Context, links, wallet, gate, null,
            NullLogger<PriorityGiftService>.Instance);
        return (scope, svc, links, wallet);
    }

    private static async Task SetMechanismAsync(TestContextScope scope, PriorityMechanism mechanism, bool enabled)
    {
        var key = $"Priority:Global:{mechanism}:Enabled";
        var existing = await scope.Context.SystemSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Key == key);
        if (existing != null) existing.Update(enabled ? "true" : "false");
        else scope.Context.SystemSettings.Add(new SystemSetting(new TenantId(Guid.Empty), key, enabled ? "true" : "false"));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedPlanAsync(TestContextScope scope, string code = "vip-ticket-week",
        decimal price = 50000, int durationDays = 7, bool autoRenew = false,
        CreditExpiryPolicy expiry = CreditExpiryPolicy.ExpiresWithDuration,
        PriorityMechanism mechanism = PriorityMechanism.VipTicket)
    {
        var plan = new PriorityPlanCatalog(code, code + " name", durationDays, price, autoRenew,
            expiryPolicy: expiry, mechanism: mechanism);
        scope.Context.PriorityPlanCatalogs.Add(plan);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        await SetMechanismAsync(scope, mechanism, true);
    }

    /// <summary>Tạo gift + simulate payment confirm → claimable. Trả (code, paymentId).</summary>
    private static async Task<(string Code, Guid PaymentId)> CreateAndPayGiftAsync(
        PriorityGiftService svc, TestContextScope scope, string planCode = "vip-ticket-week")
    {
        var created = await svc.CreateGiftAsync(Purchaser, planCode, nowUtc: T0);
        created.Success.Should().BeTrue($"setup gift phải tạo được — {created.Error}");
        var gp = await scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == created.GiftId);
        gp.MarkPaid(null);
        await scope.Context.SaveChangesAsync();
        var confirm = await svc.HandlePaymentConfirmedAsync(gp.Id, nowUtc: T0);
        confirm.Should().Be(GiftPaymentConfirmResult.Applied);
        scope.Context.ChangeTracker.Clear();
        return (created.Code!, gp.Id);
    }

    [Fact]
    public async Task T1_CreateGift_PendingWithCodeAndCheckout()
    {
        var (scope, svc, links, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);

        var result = await svc.CreateGiftAsync(Purchaser, "vip-ticket-week", nowUtc: T0);

        result.Success.Should().BeTrue();
        result.Code.Should().MatchRegex("^[2-9A-HJKMNP-Z]{5}-[2-9A-HJKMNP-Z]{5}$",
            "format XXXXX-XXXXX alphabet không nhầm lẫn");
        result.CheckoutUrl.Should().StartWith("https://pay.test/");
        links.Counter.Should().Be(1);

        var gift = await scope.Context.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstAsync(g => g.Code == result.Code);
        gift.Status.Should().Be(PriorityGiftStatus.PendingPayment);
        gift.PurchaserCustomerId.Should().Be(Purchaser);
        gift.PlanCode.Should().Be("vip-ticket-week");
    }

    [Fact]
    public async Task T2_PaymentConfirm_Claimable_ReplaysSafe()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);

        var (code, _) = await CreateAndPayGiftAsync(svc, scope);
        var gift = await scope.Context.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstAsync(g => g.Code == code);
        gift.Status.Should().Be(PriorityGiftStatus.Claimable);
        gift.ClaimExpiresAtUtc.Should().BeCloseTo(T0.AddDays(30), TimeSpan.FromSeconds(5));
        gift.GatewayPaymentId.Should().NotBeNull();

        // Webhook replay — không double transition.
        var replay = await svc.HandlePaymentConfirmedAsync(gift.GatewayPaymentId!.Value, nowUtc: T0);
        replay.Should().Be(GiftPaymentConfirmResult.AlreadyProcessed);
    }

    [Fact]
    public async Task T3_Redeem_HappyPath_ActivatesSubscriptionAndCredit()
    {
        var (scope, svc, _, wallet) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        var (code, paymentId) = await CreateAndPayGiftAsync(svc, scope);

        var result = await svc.RedeemAsync(code, Redeemer, nowUtc: T0.AddDays(1));

        result.Success.Should().BeTrue($"redeem phải thành công — {result.Error}");
        result.SubscriptionId.Should().NotBeNull();

        // Subscription active cho REDEEMER (không phải purchaser).
        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == result.SubscriptionId);
        sub.CustomerId.Should().Be(Redeemer);
        sub.Status.Should().Be(PrioritySubscriptionStatus.Active);
        sub.CurrentPeriodEnd.Should().BeCloseTo(T0.AddDays(1).AddDays(7), TimeSpan.FromMinutes(2),
            "vé tuần — 7 ngày từ lúc redeem");

        // Membership premium.
        var membership = await scope.Context.PriorityMemberships.IgnoreQueryFilters()
            .FirstAsync(m => m.CustomerId == Redeemer);
        membership.Level.Should().Be(PriorityMembershipLevel.Premium);
        membership.Status.Should().Be(PriorityMembershipStatus.Active);

        // Credit grant vào ví redeemer — idempotency key = gift payment.
        var lots = await scope.Context.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.Status == CreditLotStatus.Open).ToListAsync();
        lots.Should().HaveCount(1);
        lots[0].GrantedVnd.Should().Be(50000);

        // Gift marked redeemed — trace đầy đủ.
        scope.Context.ChangeTracker.Clear();
        var gift = await scope.Context.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstAsync(g => g.Code == code);
        gift.Status.Should().Be(PriorityGiftStatus.Redeemed);
        gift.RedeemedByCustomerId.Should().Be(Redeemer);
        gift.RedeemedSubscriptionId.Should().Be(sub.Id);
    }

    [Fact]
    public async Task T4_Redeem_WrongCode_NotFound()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        await CreateAndPayGiftAsync(svc, scope);

        var result = await svc.RedeemAsync("XXXXX-XXXXX", Redeemer, nowUtc: T0);
        result.Success.Should().BeFalse();
        result.Error.Should().Be("code_not_found");
    }

    [Fact]
    public async Task T5_Redeem_Twice_Rejected()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        var (code, _) = await CreateAndPayGiftAsync(svc, scope);

        var first = await svc.RedeemAsync(code, Redeemer, nowUtc: T0.AddDays(1));
        first.Success.Should().BeTrue();
        var second = await svc.RedeemAsync(code, Redeemer, nowUtc: T0.AddDays(2));
        second.Success.Should().BeFalse();
        second.Error.Should().Be("code_already_redeemed");
    }

    [Fact]
    public async Task T6_Redeem_Expired_Rejected()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        var (code, _) = await CreateAndPayGiftAsync(svc, scope);

        // Redeem sau 31 ngày — quá claim window 30d.
        var result = await svc.RedeemAsync(code, Redeemer, nowUtc: T0.AddDays(31));
        result.Success.Should().BeFalse();
        result.Error.Should().Be("code_expired");

        var gift = await scope.Context.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstAsync(g => g.Code == code);
        gift.Status.Should().Be(PriorityGiftStatus.Expired, "lazy expiry phải transition");
    }

    [Fact]
    public async Task T7_Redeem_PendingPayment_Rejected()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        var created = await svc.CreateGiftAsync(Purchaser, "vip-ticket-week", nowUtc: T0);

        // Chưa thanh toán — redeem phải bị từ chối (chống claim trước trả tiền).
        var result = await svc.RedeemAsync(created.Code!, Redeemer, nowUtc: T0);
        result.Success.Should().BeFalse();
        result.Error.Should().Be("payment_pending");
    }

    [Fact]
    public async Task T8_Redeem_ActiveSubscription_Rejected()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        var (code, _) = await CreateAndPayGiftAsync(svc, scope);

        // Redeemer đã có subscription active → reject (consistent với purchase overlap).
        var membership = PriorityMembership.Create(Redeemer, T0);
        scope.Context.PriorityMemberships.Add(membership);
        await scope.Context.SaveChangesAsync();
        var existingSub = PrioritySubscription.CreatePending(membership.Id, Redeemer,
            SubscriptionPeriod.Ticket, 50000, planCode: "vip-ticket-week", durationDays: 7);
        scope.Context.PrioritySubscriptions.Add(existingSub);
        existingSub.Activate(T0);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        var result = await svc.RedeemAsync(code, Redeemer, nowUtc: T0.AddDays(1));
        result.Success.Should().BeFalse();
        result.Error.Should().Be("already_subscribed");

        // Gift vẫn claimable — redeemer có thể redeem sau khi gói hiện tại hết hạn.
        var gift = await scope.Context.PriorityGiftCodes.IgnoreQueryFilters()
            .FirstAsync(g => g.Code == code);
        gift.Status.Should().Be(PriorityGiftStatus.Claimable);
    }

    [Fact]
    public async Task T9_CreateGift_MechanismOff_Rejected()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        // Seed plan nhưng KHÔNG enable mechanism — gate default OFF.
        var plan = new PriorityPlanCatalog("vip-ticket-week", "Vé tuần", 7, 50000, false,
            expiryPolicy: CreditExpiryPolicy.ExpiresWithDuration, mechanism: PriorityMechanism.VipTicket);
        scope.Context.PriorityPlanCatalogs.Add(plan);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        var result = await svc.CreateGiftAsync(Purchaser, "vip-ticket-week", nowUtc: T0);
        result.Success.Should().BeFalse();
        result.Error.Should().Be("mechanism_disabled");
    }

    [Fact]
    public async Task T10_GetGiftInfo_NoPiiLeak()
    {
        var (scope, svc, _, _) = CreateSut();
        using var _ = scope;
        await SeedPlanAsync(scope);
        var (code, _) = await CreateAndPayGiftAsync(svc, scope);

        var info = await svc.GetGiftInfoAsync(code);
        info.Found.Should().BeTrue();
        info.Claimable.Should().BeTrue();
        info.PlanNameVi.Should().NotBeNullOrEmpty();
        info.DurationDays.Should().Be(7);

        // Normalize: không dash + lowercase vẫn tra được.
        var flat = code.Replace("-", "").ToLowerInvariant();
        var info2 = await svc.GetGiftInfoAsync(flat);
        info2.Found.Should().BeTrue("lookup phải normalize mọi format input");

        var missing = await svc.GetGiftInfoAsync("ZZZZZ-ZZZZZ");
        missing.Found.Should().BeFalse();
    }
}
