using System.Net;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR7E TDD (SRS v2.3 §6 + task card §2/§4/§5): KhachLink silo UI —
/// picker group theo tenant + badge "Dành riêng cho quán này" + "Chỉ dùng tại {name}",
/// wallet scopedBalance breakdown, membership card silo scope, contract deserialize
/// payload thật (F18 rule: enum string + issuingTenant/scopedBalance/scopedTenant).
/// </summary>
public class PrioritySiloUiTests : TestContext
{
    private static readonly Guid TenantX = Guid.Parse("22000000-0000-0000-0000-0000000000e1");
    private static readonly Guid TenantY = Guid.Parse("22000000-0000-0000-0000-0000000000e2");
    private static readonly Guid CustomerId = Guid.Parse("50000000-0000-0000-0000-0000000000dd");

    /// <summary>Stub gateway: plans (2 platform + silo tenant X/Y), wallet, membership, subscribe-plan capture.</summary>
    private sealed class StubGatewayHandler : HttpMessageHandler
    {
        public string? LastSubscribeBody;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            if (path.Contains("/membership/plans"))
            {
                var plansJson = $$$"""
                    [
                      {"code":"vip-week","nameVi":"Vé VIP tuần","durationDays":7,"priceVnd":50000,
                       "autoRenew":false,"grantsAnnualDiscount":false,"expiryPolicy":"ExpiresWithDuration",
                       "issuingTenant":null},
                      {"code":"vip-yearly","nameVi":"VIP theo năm","durationDays":365,"priceVnd":299000,
                       "autoRenew":true,"grantsAnnualDiscount":true,"expiryPolicy":"NeverExpires",
                       "issuingTenant":null},
                      {"code":"cafex-vip-tuan","nameVi":"VIP Cafe X tuần","durationDays":7,"priceVnd":60000,
                       "autoRenew":false,"grantsAnnualDiscount":false,"expiryPolicy":"ExpiresWithDuration",
                       "issuingTenant":{"id":"{{{TenantX}}}","name":"Cafe X"}},
                      {"code":"cafey-vip-tuan","nameVi":"VIP Cafe Y tuần","durationDays":7,"priceVnd":70000,
                       "autoRenew":false,"grantsAnnualDiscount":false,"expiryPolicy":"ExpiresWithDuration",
                       "issuingTenant":{"id":"{{{TenantY}}}","name":"Cafe Y"}}
                    ]
                    """;
                return Task.FromResult(Json(plansJson));
            }
            if (path.Contains("/membership/subscribe-plan"))
            {
                LastSubscribeBody = request.Content?.ReadAsStringAsync(cancellationToken).Result;
                return Task.FromResult(Json(
                    """{"success":true,"error":null,"membershipId":null,"subscriptionId":null,"gatewayPaymentId":null,"priceVnd":60000,"checkoutUrl":"/pay/checkout/abc"}"""));
            }
            if (path.Contains("/membership/wallet"))
            {
                var walletJson = $$$"""
                    {"hasAccount":true,"balanceVnd":90000,
                     "lots":[{"lotId":"{{{Guid.NewGuid()}}}","planCode":"vip-week","remainingVnd":50000,
                              "purchasedAt":"2026-12-27T10:00:00Z","expiresAt":null,"attributedTenantId":null}],
                     "scopedBalance":{"platform":50000,
                       "byTenant":[{"tenantId":"{{{TenantX}}}","tenantName":"Cafe X","balanceVnd":40000}]}}
                    """;
                return Task.FromResult(Json(walletJson));
            }
            if (path.Contains("/membership/me"))
            {
                var meJson = $$$"""
                    {"membershipId":"{{{Guid.NewGuid()}}}","customerId":"{{{CustomerId}}}",
                     "level":"Premium","status":"Active","startedAt":"2026-12-01T00:00:00Z",
                     "subscriptionId":"{{{Guid.NewGuid()}}}","period":"Ticket","subscriptionStatus":"Active",
                     "priceVnd":60000,"currentPeriodStart":"2026-12-27T00:00:00Z",
                     "currentPeriodEnd":"2027-01-03T00:00:00Z",
                     "autoRenew":false,"graceUntil":null,"cancelledAt":null,"pendingCheckoutUrl":null,
                     "scopedTenant":{"id":"{{{TenantX}}}","name":"Cafe X"}}
                    """;
                return Task.FromResult(Json(meJson));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            };
    }

    private StubGatewayHandler _handler = new();

    private void RegisterServices()
    {
        _handler = new StubGatewayHandler();
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(_handler) { BaseAddress = new Uri("http://localhost") });
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton(new PriorityMembershipHttpService(
            httpFactory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton(new PriorityGiftHttpService(
            httpFactory.Object, NullLogger<PriorityGiftHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    // ── Contract deserialize (F18 rule — payload thật, enum string) ──

    [Fact(DisplayName = "PR7E-C1: /plans payload — issuingTenant {id,name} deserialize đúng")]
    public async Task Contract_Plans_IssuingTenant()
    {
        RegisterServices();
        var http = Services.GetRequiredService<PriorityMembershipHttpService>();

        var plans = await http.GetPlansAsync();

        plans.Should().HaveCount(4);
        plans[0].IssuingTenant.Should().BeNull();
        plans[2].IssuingTenant.Should().NotBeNull();
        plans[2].IssuingTenant!.Id.Should().Be(TenantX);
        plans[2].IssuingTenant.Name.Should().Be("Cafe X");
    }

    [Fact(DisplayName = "PR7E-C2: /wallet payload — scopedBalance {platform,byTenant[]} deserialize đúng")]
    public async Task Contract_Wallet_ScopedBalance()
    {
        RegisterServices();
        var http = Services.GetRequiredService<PriorityMembershipHttpService>();

        var wallet = await http.GetWalletAsync("tok");

        wallet.Should().NotBeNull();
        wallet!.ScopedBalance.Should().NotBeNull();
        wallet.ScopedBalance!.Platform.Should().Be(50_000m);
        wallet.ScopedBalance.ByTenant.Should().ContainSingle();
        wallet.ScopedBalance.ByTenant[0].TenantName.Should().Be("Cafe X");
        wallet.ScopedBalance.ByTenant[0].BalanceVnd.Should().Be(40_000m);
    }

    [Fact(DisplayName = "PR7E-C3: /membership/me payload — scopedTenant deserialize đúng")]
    public async Task Contract_Membership_ScopedTenant()
    {
        RegisterServices();
        var http = Services.GetRequiredService<PriorityMembershipHttpService>();

        var me = await http.GetMyMembershipAsync("tok");

        me.Should().NotBeNull();
        me!.ScopedTenant.Should().NotBeNull();
        me.ScopedTenant!.Id.Should().Be(TenantX);
        me.ScopedTenant.Name.Should().Be("Cafe X");
    }

    // ── Picker grouping ────────────────────────────────────────────

    [Fact(DisplayName = "PR7E-1: picker render nhóm platform trước + nhóm tenant với badge + 'Chỉ dùng tại'")]
    public void Picker_GroupsByTenant()
    {
        RegisterServices();
        var cut = RenderComponent<PriorityPlanPicker>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='plan-picker']").Should().NotBeNull());

        // Platform group trước
        cut.Find($"[data-testid='plan-group-platform']").TextContent.Should().Contain("Vạn An Priority");
        cut.Find($"[data-testid='plan-group-{TenantX}']").TextContent.Should().Contain("Cafe X");
        cut.Find($"[data-testid='plan-group-{TenantY}']").TextContent.Should().Contain("Cafe Y");

        // Badge + scope subline trên silo card
        cut.Find("[data-testid='plan-silo-badge-cafex-vip-tuan']").TextContent
            .Should().Contain("Dành riêng cho quán này");
        cut.Find("[data-testid='plan-scope-cafex-vip-tuan']").TextContent
            .Should().Contain("Chỉ dùng tại Cafe X");
    }

    [Fact(DisplayName = "PR7E-2: ContextTenant → nhóm tenant đó render trước platform")]
    public void Picker_ContextTenantFirst()
    {
        RegisterServices();
        var cut = RenderComponent<PriorityPlanPicker>(p => p
            .Add(x => x.CustomerToken, "tok")
            .Add(x => x.ContextTenant, TenantY));

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid^='plan-group-']").Should().HaveCount(3));

        var groups = cut.FindAll("[data-testid^='plan-group-']").ToList();
        groups[0].GetAttribute("data-testid").Should().Be($"plan-group-{TenantY}");
        groups[1].GetAttribute("data-testid").Should().Be("plan-group-platform");
    }

    [Fact(DisplayName = "PR7E-3: chỉ platform plans → không render group header (zero regression)")]
    public async Task Picker_PlatformOnly_NoGroupHeaders()
    {
        // Handler chỉ trả platform plans
        _handler = new StubGatewayHandler();
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new PlatformOnlyHandler()) { BaseAddress = new Uri("http://localhost") });
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton(new PriorityMembershipHttpService(
            httpFactory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton(new PriorityGiftHttpService(
            httpFactory.Object, NullLogger<PriorityGiftHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = RenderComponent<PriorityPlanPicker>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='plan-picker']").Should().NotBeNull());
        cut.FindAll("[data-testid^='plan-group-']").Should().BeEmpty();
        cut.FindAll("[data-testid^='plan-silo-badge-']").Should().BeEmpty();
    }

    [Fact(DisplayName = "PR7E-4: buy silo plan → subscribe-plan đúng planCode")]
    public async Task Picker_BuySiloPlan_PostsPlanCode()
    {
        RegisterServices();
        var cut = RenderComponent<PriorityPlanPicker>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='plan-buy-cafex-vip-tuan']").Should().NotBeNull());
        await cut.InvokeAsync(() => cut.Find("[data-testid='plan-buy-cafex-vip-tuan']").Click());

        cut.WaitForAssertion(() => _handler.LastSubscribeBody.Should().NotBeNull());
        _handler.LastSubscribeBody.Should().Contain("cafex-vip-tuan");
    }

    // ── Wallet breakdown ───────────────────────────────────────────

    [Fact(DisplayName = "PR7E-5: wallet byTenant non-empty → breakdown block hiện platform + tenant rows")]
    public void Wallet_Breakdown_Visible()
    {
        RegisterServices();
        var cut = RenderComponent<PriorityWalletCard>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='wallet-scoped-breakdown']").Should().NotBeNull());
        cut.Find("[data-testid='wallet-scope-platform']").TextContent.Should().Contain("Dùng chung mọi quán");
        cut.Find($"[data-testid='wallet-scope-{TenantX}']").TextContent.Should().Contain("Cafe X");
        cut.Find($"[data-testid='wallet-scope-{TenantX}']").TextContent.Should().Contain("40,000");
    }

    [Fact(DisplayName = "PR7E-6: wallet byTenant rỗng → breakdown ẩn (zero regression)")]
    public void Wallet_Breakdown_Hidden()
    {
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new PlatformOnlyHandler()) { BaseAddress = new Uri("http://localhost") });
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton(new PriorityMembershipHttpService(
            httpFactory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = RenderComponent<PriorityWalletCard>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='wallet-card']").Should().NotBeNull());
        cut.FindAll("[data-testid='wallet-scoped-breakdown']").Should().BeEmpty();
    }

    // ── Membership card silo scope ─────────────────────────────────

    [Fact(DisplayName = "PR7E-7: membership scopedTenant → card hiện 'Gói Cafe X — chỉ dùng tại quán này'")]
    public void Membership_SiloScope_Visible()
    {
        RegisterServices();
        var membership = new PriorityMembershipViewModel(
            Guid.NewGuid(), CustomerId,
            Level: PriorityMembershipLevelMirror.Premium,
            Status: PriorityMembershipStatusMirror.Active,
            StartedAt: DateTime.UtcNow.AddDays(-7),
            SubscriptionId: Guid.NewGuid(), Period: SubscriptionPeriodMirror.Ticket,
            SubscriptionStatus: PrioritySubscriptionStatusMirror.Active,
            PriceVnd: 60_000m,
            CurrentPeriodStart: DateTime.UtcNow.AddDays(-1),
            CurrentPeriodEnd: DateTime.UtcNow.AddDays(6),
            AutoRenew: false, GraceUntil: null, CancelledAt: null, PendingCheckoutUrl: null,
            ScopedTenant: new PlanIssuingTenantModel(TenantX, "Cafe X"));

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(x => x.Membership, membership)
            .Add(x => x.CustomerToken, "tok"));

        cut.Find("[data-testid='membership-card']").Should().NotBeNull();
        cut.Find("[data-testid='membership-silo-scope']").TextContent.Should().Contain("Cafe X");
    }

    /// <summary>Handler chỉ trả platform data — zero regression paths.</summary>
    private sealed class PlatformOnlyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            if (path.Contains("/membership/plans"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        [{"code":"vip-week","nameVi":"Vé VIP tuần","durationDays":7,"priceVnd":50000,
                          "autoRenew":false,"grantsAnnualDiscount":false,"expiryPolicy":"ExpiresWithDuration",
                          "issuingTenant":null}]
                        """, System.Text.Encoding.UTF8, "application/json")
                });
            }
            if (path.Contains("/membership/wallet"))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$$"""
                        {"hasAccount":true,"balanceVnd":50000,
                         "lots":[{"lotId":"{{{Guid.NewGuid()}}}","planCode":"vip-week","remainingVnd":50000,
                                  "purchasedAt":"2026-12-27T10:00:00Z","expiresAt":null,"attributedTenantId":null}],
                         "scopedBalance":{"platform":50000,"byTenant":[]}}
                        """, System.Text.Encoding.UTF8, "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
