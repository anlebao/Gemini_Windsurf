using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6C TDD (SRS v2.2 + plan T1-T8): plan-driven purchase — vé 50k/7d, activation duration,
/// credit grant on payment confirm, webhook replay idempotency, mechanism gate, no-grace expiry.
/// </summary>
public class PriorityPlanPurchaseTests
{
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000aa");
    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    private static IConfiguration Config()
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PrioritySubscription:Enabled"] = "true",
            ["PriorityMembership:PendingPaymentTtlHours"] = "72",
            ["PriorityMembership:GraceDays"] = "7",
            ["PriorityMembership:MonthlyPriceVnd"] = "99000",
            ["PriorityMembership:AnnualPriceVnd"] = "990000",
        }).Build();

    private sealed class FakePaymentLinkService(IVanAnDbContext db) : IPriorityPaymentLinkService
    {
        public int Counter;
        public async Task<PriorityPaymentLink> CreateLinkAsync(
            Guid subscriptionId, decimal amountVnd, SubscriptionPeriod period, string? returnUrl = null, CancellationToken ct = default)
        {
            Counter++;
            var url = $"https://pay.test/checkout/{subscriptionId:N}-{Counter}";
            var gp = GatewayPayment.CreateForSubscription(
                TenantId.Empty, subscriptionId, "fake-tingee", $"fake-ref-{Counter}", amountVnd, url);
            db.GatewayPayments.Add(gp);
            await db.SaveChangesAsync(ct);
            return new PriorityPaymentLink(gp.Id, url);
        }
    }

    private static (TestContextScope Scope, PrioritySubscriptionService Svc, FakePaymentLinkService Links,
        PriorityCreditWalletService Wallet, PriorityMechanismGate Gate) CreateSut()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        var tenantSettings = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var gate = new PriorityMechanismGate(scope.Context, tenantSettings, new MemoryCache(new MemoryCacheOptions()));
        var svc = new PrioritySubscriptionService(scope.Context, links, Config(), null, null,
            NullLogger<PrioritySubscriptionService>.Instance, wallet, gate);
        return (scope, svc, links, wallet, gate);
    }

    private static async Task SetMechanismAsync(TestContextScope scope, PriorityMechanism mechanism, bool enabled)
    {
        var key = $"Priority:Global:{mechanism}:Enabled";
        var existing = await scope.Context.SystemSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Key == key);
        if (existing != null)
        {
            existing.Update(enabled ? "true" : "false");
        }
        else
        {
            scope.Context.SystemSettings.Add(new SystemSetting(
                new TenantId(Guid.Empty), key, enabled ? "true" : "false"));
        }
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedPlanAsync(TestContextScope scope, string code, decimal price, int durationDays,
        bool autoRenew, CreditExpiryPolicy expiry, bool grantsDiscount = false,
        PriorityMechanism? mechanism = null, bool isActive = true)
    {
        var plan = new PriorityPlanCatalog(code, code + " name", durationDays, price, autoRenew,
            expiryPolicy: expiry, grantsAnnualDiscount: grantsDiscount, mechanism: mechanism);
        if (!isActive) plan.SetActive(false);
        scope.Context.PriorityPlanCatalogs.Add(plan);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        // Mechanism của plan phải ON mới mua được — test enable tường minh (production: SystemAdmin bật).
        if (mechanism.HasValue)
            await SetMechanismAsync(scope, mechanism.Value, true);
    }

    private static async Task<Guid> SubscribeAndPayAsync(PrioritySubscriptionService svc, TestContextScope scope, string plan)
    {
        var result = await svc.SubscribePlanAsync(CustomerA, plan, null, T0);
        result.Success.Should().BeTrue(result.Error ?? "ok");
        var gp = await scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == result.SubscriptionId);
        await svc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));
        return gp.Id;
    }

    // ── T1: vé purchase activation đúng duration ─────────────────────

    [Fact(DisplayName = "PR6C-plan-T1: subscribe vé → Period=Ticket, AutoRenew=false, snapshot đầy đủ")]
    public async Task SubscribeTicket_SnapshotsPlan()
    {
        var (scope, svc, _, _, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            mechanism: PriorityMechanism.VipTicket);

        var result = await svc.SubscribePlanAsync(CustomerA, "vip-ticket-week", null, T0);

        result.Success.Should().BeTrue(result.Error ?? "ok");
        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.Period.Should().Be(SubscriptionPeriod.Ticket);
        sub.AutoRenew.Should().BeFalse();
        sub.PlanCode.Should().Be("vip-ticket-week");
        sub.DurationDays.Should().Be(7);
        sub.PriceVnd.Should().Be(50_000m);
        sub.CreditExpiryPolicy.Should().Be(CreditExpiryPolicy.ExpiresWithDuration);
    }

    [Fact(DisplayName = "PR6C-plan-T2: payment confirm vé → activate 7 ngày + credit 50k lot expiry 7 ngày")]
    public async Task PayTicket_ActivatesAndGrantsCredit()
    {
        var (scope, svc, _, wallet, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            mechanism: PriorityMechanism.VipTicket);

        await SubscribeAndPayAsync(svc, scope, "vip-ticket-week");

        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.Status.Should().Be(PrioritySubscriptionStatus.Active);
        // DurationDays snapshot — không phải AddMonths/AddYears:
        (sub.CurrentPeriodEnd!.Value - sub.CurrentPeriodStart!.Value).TotalDays.Should().Be(7);

        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(50_000m);
        view.Lots.Should().HaveCount(1);
        view.Lots[0].ExpiresAt.Should().BeCloseTo(T0.AddMinutes(5).AddDays(7), TimeSpan.FromSeconds(5));
    }

    // ── T7: webhook replay idempotency ───────────────────────────────

    [Fact(DisplayName = "PR6C-plan-T3: webhook replay → không double-grant credit")]
    public async Task PayReplay_NoDoubleGrant()
    {
        var (scope, svc, _, wallet, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            mechanism: PriorityMechanism.VipTicket);

        var gpId = await SubscribeAndPayAsync(svc, scope, "vip-ticket-week");
        var replay = await svc.HandlePaymentConfirmedAsync(gpId, T0.AddMinutes(6));

        replay.Should().Be(PaymentConfirmResult.AlreadyProcessed);
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(50_000m);
    }

    // ── T5: inactive plan reject ─────────────────────────────────────

    [Fact(DisplayName = "PR6C-plan-T4: plan inactive → plan_inactive")]
    public async Task InactivePlan_Rejected()
    {
        var (scope, svc, _, _, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            isActive: false);

        var result = await svc.SubscribePlanAsync(CustomerA, "vip-ticket-week", null, T0);
        result.Success.Should().BeFalse();
        result.Error.Should().Be("plan_inactive");
    }

    // ── T6: mechanism OFF → reject ───────────────────────────────────

    [Fact(DisplayName = "PR6C-plan-T5: mechanism VipTicket global OFF → mechanism_disabled")]
    public async Task MechanismOff_Rejected()
    {
        var (scope, svc, _, _, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            mechanism: PriorityMechanism.VipTicket);
        // Tắt lại sau khi seed đã enable — upsert qua helper đúng 1 row.
        await SetMechanismAsync(scope, PriorityMechanism.VipTicket, false);

        var result = await svc.SubscribePlanAsync(CustomerA, "vip-ticket-week", null, T0);
        result.Success.Should().BeFalse();
        result.Error.Should().Be("mechanism_disabled");
    }

    // ── T8: vé quá hạn → expire ngay không grace ─────────────────────

    [Fact(DisplayName = "PR6C-plan-T6: vé quá hạn → Expired ngay, KHÔNG grace")]
    public async Task TicketExpiry_NoGrace()
    {
        var (scope, svc, links, _, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            mechanism: PriorityMechanism.VipTicket);
        await SubscribeAndPayAsync(svc, scope, "vip-ticket-week");

        var renewal = new PrioritySubscriptionRenewalService(scope.Context, links, Config(), null, null,
            NullLogger<PrioritySubscriptionRenewalService>.Instance);
        // Quá 7 ngày — vé hết hạn:
        await renewal.RunCycleAsync(T0.AddDays(8));

        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.Status.Should().Be(PrioritySubscriptionStatus.Expired, "vé không có grace — expire ngay");
        sub.GraceUntil.Should().BeNull();
    }

    // ── annual membership — credit never expires, period 365d ────────

    [Fact(DisplayName = "PR6C-plan-T7: annual plan → period 365 ngày, credit không hết hạn")]
    public async Task AnnualPlan_NeverExpiresCredit()
    {
        var (scope, svc, _, wallet, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-member-annual", 1_900_000m, 365, true, CreditExpiryPolicy.NeverExpires,
            grantsDiscount: true, mechanism: PriorityMechanism.Subscription);

        await SubscribeAndPayAsync(svc, scope, "vip-member-annual");

        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.Period.Should().Be(SubscriptionPeriod.Annual);
        (sub.CurrentPeriodEnd!.Value - sub.CurrentPeriodStart!.Value).TotalDays.Should().Be(365);

        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(1_900_000m);
        view.Lots[0].ExpiresAt.Should().BeNull("membership credit không hết hạn");
    }

    // ── T4: overlap reject ───────────────────────────────────────────

    [Fact(DisplayName = "PR6C-plan-T8: đang active vé → mua plan khác bị already_subscribed (pilot rule)")]
    public async Task ActiveOverlap_Rejected()
    {
        var (scope, svc, _, _, _) = CreateSut();
        await SeedPlanAsync(scope, "vip-ticket-week", 50_000m, 7, false, CreditExpiryPolicy.ExpiresWithDuration,
            mechanism: PriorityMechanism.VipTicket);
        await SeedPlanAsync(scope, "vip-member-monthly", 300_000m, 30, true, CreditExpiryPolicy.NeverExpires,
            mechanism: PriorityMechanism.Subscription);
        await SubscribeAndPayAsync(svc, scope, "vip-ticket-week");

        var result = await svc.SubscribePlanAsync(CustomerA, "vip-member-monthly", null, T0.AddDays(1));
        result.Success.Should().BeFalse();
        result.Error.Should().Be("already_subscribed");
    }

    // ── T3 regression: monthly legacy flow không đổi ─────────────────

    [Fact(DisplayName = "PR6C-plan-T9: SubscribeAsync(period) = catalog adapter — resolve plan đúng period + grant credit")]
    public async Task LegacySubscribe_Unchanged()
    {
        var (scope, svc, _, wallet, _) = CreateSut();
        // C4: period-path map sang catalog plan (single price source) → qua uniform
        // SubscribePlanAsync, cần plan + mechanism ON như mọi plan purchase.
        await SeedPlanAsync(scope, "vip-monthly", 99_000m, 30, autoRenew: true,
            CreditExpiryPolicy.NeverExpires, mechanism: PriorityMechanism.Subscription);
        var result = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, null, T0);
        result.Success.Should().BeTrue(result.Error ?? "ok");

        var gp = await scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == result.SubscriptionId);
        await svc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));

        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.Status.Should().Be(PrioritySubscriptionStatus.Active);
        sub.PlanCode.Should().Be("vip-monthly", "C4: period-path giờ resolve sang catalog plan");
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.HasAccount.Should().BeTrue("uniform path → credit grant như plan purchase");
    }
}
