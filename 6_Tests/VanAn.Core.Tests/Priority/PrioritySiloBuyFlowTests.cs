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
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR7C TDD (SRS v2.3 §5.1 + task card §3): silo buy flow — gate theo sales mode,
/// stamp ScopedTenantId/AttributedTenantId qua purchase→webhook→lot, plans API
/// issuingTenant + lọc tenant silo-off, wallet scopedBalance breakdown.
/// </summary>
public class PrioritySiloBuyFlowTests
{
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000cc");
    private static readonly Guid TenantX = Guid.Parse("22000000-0000-0000-0000-0000000000d3");
    private static readonly Guid TenantY = Guid.Parse("22000000-0000-0000-0000-0000000000d4");
    private static readonly DateTime T0 = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

    private static IConfiguration Config()
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PrioritySubscription:Enabled"] = "true",
            ["PriorityMembership:PendingPaymentTtlHours"] = "72",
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

    private static (TestContextScope Scope, PrioritySubscriptionService Svc,
        PriorityCreditWalletService Wallet) CreateSut()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        var tenantSettings = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var gate = new PriorityMechanismGate(scope.Context, tenantSettings, new MemoryCache(new MemoryCacheOptions()));
        var resolver = new PrioritySalesModeResolver(scope.Context);
        var svc = new PrioritySubscriptionService(scope.Context, links, Config(), null, null,
            NullLogger<PrioritySubscriptionService>.Instance, wallet, gate, resolver);
        return (scope, svc, wallet);
    }

    private static async Task SetMechanismAsync(TestContextScope scope, PriorityMechanism mechanism, bool enabled)
    {
        var key = $"Priority:Global:{mechanism}:Enabled";
        var existing = await scope.Context.SystemSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Key == key);
        if (existing != null)
            existing.Update(enabled ? "true" : "false");
        else
            scope.Context.SystemSettings.Add(new SystemSetting(
                new TenantId(Guid.Empty), key, enabled ? "true" : "false"));
        await scope.Context.SaveChangesAsync();
    }

    private static async Task SeedTenantAsync(TestContextScope scope, Guid tenantId, string name)
    {
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(tenantId)))
        {
            scope.Context.Tenants.Add(Tenant.CreateCompany(new TenantId(tenantId), name));
            await scope.Context.SaveChangesAsync();
            scope.Context.ChangeTracker.Clear();
        }
    }

    private static async Task SeedSiloConfigAsync(TestContextScope scope, Guid tenantId, bool enabled)
    {
        var cfg = TenantPriorityConfig.Create(
            new TenantId(tenantId), ServiceFeeMode.None, null, null, T0.AddDays(-1), 1, "test", null);
        cfg.SetVipSilo(enabled, 70m);
        scope.Context.TenantPriorityConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedPlatformPlanAsync(TestContextScope scope, string code, decimal price = 50_000m)
    {
        scope.Context.PriorityPlanCatalogs.Add(new PriorityPlanCatalog(
            code, code + " name", 7, price, false, expiryPolicy: CreditExpiryPolicy.ExpiresWithDuration));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedSiloPlanAsync(TestContextScope scope, Guid tenantId, string code, decimal price = 60_000m)
    {
        scope.Context.PriorityPlanCatalogs.Add(PriorityPlanCatalog.CreateSiloPlan(
            new TenantId(tenantId), code, code + " name", 7, price));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    // ── SubscribePlanAsync: silo gate + scoped stamp ───────────────

    [Fact(DisplayName = "PR7C-1: silo plan + tenant silo-on → subscribe OK, sub.ScopedTenantId = shop")]
    public async Task SubscribeSiloPlan_ScopesSubscription()
    {
        var (scope, svc, _) = CreateSut();
        await SeedTenantAsync(scope, TenantX, "Cafe X");
        await SeedSiloConfigAsync(scope, TenantX, true);
        await SeedSiloPlanAsync(scope, TenantX, "cafex-vip-tuan");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);

        var result = await svc.SubscribePlanAsync(CustomerA, "cafex-vip-tuan", null, T0);

        result.Success.Should().BeTrue(result.Error ?? "ok");
        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.ScopedTenantId.Should().Be(TenantX);
        sub.PlanCode.Should().Be("cafex-vip-tuan");
    }

    [Fact(DisplayName = "PR7C-2: silo plan + tenant silo-off → silo_not_enabled, không tạo sub")]
    public async Task SubscribeSiloPlan_TenantOff_Fails()
    {
        var (scope, svc, _) = CreateSut();
        await SeedTenantAsync(scope, TenantX, "Cafe X");
        await SeedSiloConfigAsync(scope, TenantX, false);
        await SeedSiloPlanAsync(scope, TenantX, "cafex-vip-tuan");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);

        var result = await svc.SubscribePlanAsync(CustomerA, "cafex-vip-tuan", null, T0);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("silo_not_enabled");
        (await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "PR7C-3: platform plan regression → ScopedTenantId null")]
    public async Task SubscribePlatformPlan_ScopedNull()
    {
        var (scope, svc, _) = CreateSut();
        await SeedPlatformPlanAsync(scope, "vip-week");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);

        var result = await svc.SubscribePlanAsync(CustomerA, "vip-week", null, T0);

        result.Success.Should().BeTrue(result.Error ?? "ok");
        var sub = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().FirstAsync();
        sub.ScopedTenantId.Should().BeNull();
    }

    // ── Payment confirm → lot attribution ──────────────────────────

    [Fact(DisplayName = "PR7C-4: mua silo plan → webhook → lot.AttributedTenantId = shop")]
    public async Task PaySiloPlan_LotAttributed()
    {
        var (scope, svc, wallet) = CreateSut();
        await SeedTenantAsync(scope, TenantX, "Cafe X");
        await SeedSiloConfigAsync(scope, TenantX, true);
        await SeedSiloPlanAsync(scope, TenantX, "cafex-vip-tuan");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);

        var result = await svc.SubscribePlanAsync(CustomerA, "cafex-vip-tuan", null, T0);
        result.Success.Should().BeTrue(result.Error ?? "ok");
        var gp = await scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == result.SubscriptionId);
        await svc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));

        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(60_000m);
        view.Lots.Should().HaveCount(1);
        var lot = await scope.Context.PriorityCreditLots.IgnoreQueryFilters().FirstAsync();
        lot.AttributedTenantId.Should().Be(TenantX);
    }

    [Fact(DisplayName = "PR7C-5: mua platform plan → lot.AttributedTenantId null (regression)")]
    public async Task PayPlatformPlan_LotNull()
    {
        var (scope, svc, _) = CreateSut();
        await SeedPlatformPlanAsync(scope, "vip-week");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);

        var result = await svc.SubscribePlanAsync(CustomerA, "vip-week", null, T0);
        result.Success.Should().BeTrue(result.Error ?? "ok");
        var gp = await scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == result.SubscriptionId);
        await svc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));

        var lot = await scope.Context.PriorityCreditLots.IgnoreQueryFilters().FirstAsync();
        lot.AttributedTenantId.Should().BeNull();
    }

    // ── Wallet scopedBalance ───────────────────────────────────────

    [Fact(DisplayName = "PR7C-6: scopedBalance — platform + byTenant group đúng, tên tenant resolve")]
    public async Task Wallet_ScopedBalance()
    {
        var (scope, _, wallet) = CreateSut();
        await SeedTenantAsync(scope, TenantX, "Cafe X");

        await wallet.GrantPurchaseAsync(CustomerA, "vip-week", 50_000m,
            CreditExpiryPolicy.ExpiresWithDuration, 7, Guid.NewGuid(), T0);
        await wallet.GrantPurchaseAsync(CustomerA, "cafex-vip-tuan", 30_000m,
            CreditExpiryPolicy.ExpiresWithDuration, 7, Guid.NewGuid(), T0,
            attributedTenantId: TenantX);

        var view = await wallet.GetMyWalletAsync(CustomerA);

        view.BalanceVnd.Should().Be(80_000m);
        view.ScopedBalance.Platform.Should().Be(50_000m);
        view.ScopedBalance.ByTenant.Should().ContainSingle();
        view.ScopedBalance.ByTenant[0].TenantId.Should().Be(TenantX);
        view.ScopedBalance.ByTenant[0].TenantName.Should().Be("Cafe X");
        view.ScopedBalance.ByTenant[0].BalanceVnd.Should().Be(30_000m);
    }

    [Fact(DisplayName = "PR7C-7: chỉ platform lots → byTenant rỗng, platform = balance")]
    public async Task Wallet_PlatformOnly()
    {
        var (scope, _, wallet) = CreateSut();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-week", 50_000m,
            CreditExpiryPolicy.ExpiresWithDuration, 7, Guid.NewGuid(), T0);

        var view = await wallet.GetMyWalletAsync(CustomerA);

        view.ScopedBalance.Platform.Should().Be(50_000m);
        view.ScopedBalance.ByTenant.Should().BeEmpty();
    }

    // ── Membership view: scopedTenant (PR7E — membership card label) ──

    [Fact(DisplayName = "PR7E-S1: silo sub → membership view ScopedTenant {id,name} resolve từ Tenants")]
    public async Task MembershipView_ScopedTenant()
    {
        var (scope, svc, _) = CreateSut();
        await SeedTenantAsync(scope, TenantX, "Cafe X");
        await SeedSiloConfigAsync(scope, TenantX, true);
        await SeedSiloPlanAsync(scope, TenantX, "cafex-vip-tuan");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);
        var result = await svc.SubscribePlanAsync(CustomerA, "cafex-vip-tuan", null, T0);
        result.Success.Should().BeTrue(result.Error ?? "ok");

        var view = await svc.GetMyMembershipAsync(CustomerA, T0);

        view.ScopedTenant.Should().NotBeNull();
        view.ScopedTenant!.Id.Should().Be(TenantX);
        view.ScopedTenant.Name.Should().Be("Cafe X");
    }

    [Fact(DisplayName = "PR7E-S2: platform sub → membership view ScopedTenant null (regression)")]
    public async Task MembershipView_Platform_NullScoped()
    {
        var (scope, svc, _) = CreateSut();
        await SeedPlatformPlanAsync(scope, "vip-week");
        await SetMechanismAsync(scope, PriorityMechanism.Subscription, true);
        var result = await svc.SubscribePlanAsync(CustomerA, "vip-week", null, T0);
        result.Success.Should().BeTrue(result.Error ?? "ok");

        var view = await svc.GetMyMembershipAsync(CustomerA, T0);

        view.ScopedTenant.Should().BeNull();
    }

    // ── Plans API: issuingTenant + filter ──────────────────────────

    [Fact(DisplayName = "PR7C-8: GET plans — silo plan trả issuingTenant; tenant silo-off bị lọc")]
    public async Task Plans_IssuingTenantAndFilter()
    {
        var (scope, svc, _) = CreateSut();
        await SeedTenantAsync(scope, TenantX, "Cafe X");
        await SeedTenantAsync(scope, TenantY, "Cafe Y");
        await SeedSiloConfigAsync(scope, TenantX, true);
        await SeedSiloConfigAsync(scope, TenantY, false);
        await SeedPlatformPlanAsync(scope, "vip-week");
        await SeedSiloPlanAsync(scope, TenantX, "cafex-vip-tuan");
        await SeedSiloPlanAsync(scope, TenantY, "cafey-vip-tuan");

        var plans = await svc.GetActivePlansAsync();

        plans.Should().HaveCount(2);
        var platform = plans.Single(p => p.Code == "vip-week");
        platform.IssuingTenant.Should().BeNull();
        var silo = plans.Single(p => p.Code == "cafex-vip-tuan");
        silo.IssuingTenant.Should().NotBeNull();
        silo.IssuingTenant!.Id.Should().Be(TenantX);
        silo.IssuingTenant.Name.Should().Be("Cafe X");
        plans.Should().NotContain(p => p.Code == "cafey-vip-tuan");
    }

    [Fact(DisplayName = "PR7C-9: contract — JSON serialize trả issuingTenant/scopedBalance camelCase (F18 guard)")]
    public void Contract_JsonShape()
    {
        var options = new System.Text.Json.JsonSerializerOptions(
            System.Text.Json.JsonSerializerDefaults.Web);
        var plan = new PriorityPlanView("cafex-vip-tuan", "VIP Cafe X", 7, 60_000m,
            false, false, CreditExpiryPolicy.ExpiresWithDuration,
            new PlanIssuingTenant(TenantX, "Cafe X"));
        var planJson = System.Text.Json.JsonSerializer.Serialize(plan, options);
        planJson.Should().Contain("\"issuingTenant\":{\"id\":\"" + TenantX + "\",\"name\":\"Cafe X\"}");

        var wallet = new CreditWalletView(true, 80_000m, Array.Empty<CreditLotView>(),
            new CreditScopedBalance(50_000m,
                new[] { new TenantCreditBalance(TenantX, "Cafe X", 30_000m) }));
        var walletJson = System.Text.Json.JsonSerializer.Serialize(wallet, options);
        walletJson.Should().Contain("\"scopedBalance\":");
        walletJson.Should().Contain("\"platform\":50000");
        walletJson.Should().Contain("\"byTenant\":");
        walletJson.Should().Contain("\"tenantName\":\"Cafe X\"");
    }
}
