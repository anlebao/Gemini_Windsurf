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
/// ProfileVipSummarySection (/profile) — self-loads membership qua customer_token,
/// fail-open: chưa login / logged_out / không có gói đáng hiển thị / lỗi API → ẩn hẳn.
/// VIP thấy membership card (level + hạn) + ví credit (silo scope) + link Priority Hub.
/// </summary>
public class ProfileVipSummarySectionTests : TestContext
{
    private readonly StubGatewayHandler _gateway = new();

    /// <summary>Stub handler phục vụ 3 endpoint: /me (section), /plans (membership card),
    /// /wallet (wallet card). Đếm số call /me để assert "không token → không gọi API".</summary>
    private sealed class StubGatewayHandler : HttpMessageHandler
    {
        public int MembershipCalls;
        public HttpStatusCode MembershipStatus = HttpStatusCode.OK;
        public string? MembershipJson;
        public string? WalletJson;

        private static Task<HttpResponseMessage> Json(HttpStatusCode code, string? body)
            => Task.FromResult(new HttpResponseMessage(code)
            {
                Content = body is null
                    ? new StringContent(string.Empty)
                    : new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            });

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/membership/me"))
            {
                MembershipCalls++;
                return MembershipStatus == HttpStatusCode.OK
                    ? Json(HttpStatusCode.OK, MembershipJson)
                    : Json(MembershipStatus, null);
            }
            if (path.EndsWith("/membership/plans"))
                return Json(HttpStatusCode.OK, PlansJson);
            if (path.EndsWith("/membership/wallet"))
                return WalletJson is null
                    ? Json(HttpStatusCode.NotFound, null)
                    : Json(HttpStatusCode.OK, WalletJson);
            return Json(HttpStatusCode.NotFound, null);
        }
    }

    /// <summary>Membership Premium + subscription Active — enums phải là string
    /// (Gateway JsonStringEnumConverter, mirror trong PriorityMembershipHttpService).</summary>
    private const string PremiumMembershipJson = """
        {"membershipId":"60000000-0000-0000-0000-0000000000aa",
         "customerId":"50000000-0000-0000-0000-0000000000aa",
         "level":"Premium","status":"Active",
         "startedAt":"2026-01-01T00:00:00Z",
         "subscriptionId":"70000000-0000-0000-0000-0000000000aa",
         "period":"Monthly","subscriptionStatus":"Active",
         "priceVnd":99000,
         "currentPeriodStart":"2026-06-01T00:00:00Z",
         "currentPeriodEnd":"2099-01-01T00:00:00Z",
         "autoRenew":true,"graceUntil":null,"cancelledAt":null,
         "pendingCheckoutUrl":null}
        """;

    /// <summary>Free member không subscription → không có gì đáng hiển thị → ẩn.</summary>
    private const string FreeMembershipJson = """
        {"membershipId":null,
         "customerId":"50000000-0000-0000-0000-0000000000aa",
         "level":"Free","status":"None",
         "startedAt":null,"subscriptionId":null,"period":null,
         "subscriptionStatus":null,"priceVnd":null,
         "currentPeriodStart":null,"currentPeriodEnd":null,
         "autoRenew":false,"graceUntil":null,"cancelledAt":null,
         "pendingCheckoutUrl":null}
        """;

    private const string PlansJson = """
        [{"code":"vip-monthly","nameVi":"Priority tháng","durationDays":30,
          "priceVnd":99000,"autoRenew":true,"grantsAnnualDiscount":false,"expiryPolicy":"NeverExpires"}]
        """;

    /// <summary>Ví có account + 1 lot + scoped breakdown (platform + 1 silo tenant).</summary>
    private const string WalletJson = """
        {"hasAccount":true,"balanceVnd":150000,
         "lots":[{"lotId":"80000000-0000-0000-0000-0000000000aa","planCode":"vip-monthly",
                  "remainingVnd":150000,"purchasedAt":"2026-06-01T00:00:00Z","expiresAt":null}],
         "scopedBalance":{"platform":100000,
            "byTenant":[{"tenantId":"83000000-0000-0000-0000-0000000000a1",
                         "tenantName":"Quán A","balanceVnd":50000}]}}
        """;

    public ProfileVipSummarySectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(_gateway) { BaseAddress = new Uri("http://gateway.test") });
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(new PriorityMembershipHttpService(
            factory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
    }

    private void PrimeAuth(bool loggedOut = false, string? token = "cust-token")
    {
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_logged_out")
            .SetResult(loggedOut ? "1" : null);
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token")
            .SetResult(token);
    }

    private static void WaitForHidden(IRenderedComponent<ProfileVipSummarySection> cut)
        => cut.WaitForAssertion(
            () => cut.Find("[data-testid='vip-summary-hidden']").Should().NotBeNull(),
            TimeSpan.FromSeconds(5));

    [Fact(DisplayName = "Chưa đăng nhập (không customer_token) → ẩn hẳn, không gọi membership API")]
    public void NoToken_Hidden_NoApiCall()
    {
        PrimeAuth(token: null);

        var cut = RenderComponent<ProfileVipSummarySection>();

        WaitForHidden(cut);
        cut.FindAll("[data-testid='profile-vip-summary']").Should().BeEmpty();
        _gateway.MembershipCalls.Should().Be(0, "không token → không gọi membership API");
    }

    [Fact(DisplayName = "Membership Premium active → hiện summary + level Premium + ví credit + hub link")]
    public void PremiumMembership_RendersSummary()
    {
        PrimeAuth(token: "tok-vip");
        _gateway.MembershipJson = PremiumMembershipJson;
        _gateway.WalletJson = WalletJson;

        var cut = RenderComponent<ProfileVipSummarySection>();

        cut.WaitForAssertion(
            () => cut.Find("[data-testid='profile-vip-summary']").Should().NotBeNull(),
            TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='membership-card']").Should().NotBeNull();
        cut.Find("[data-testid='membership-level']").TextContent.Should().Contain("Premium");
        cut.Find("[data-testid='membership-expiry']").Should().NotBeNull();
        cut.Find("[data-testid='vip-summary-hub-link']")
            .GetAttribute("href").Should().Be("/priority");

        // Wallet card self-loads async bên trong — chờ render.
        cut.WaitForAssertion(
            () => cut.Find("[data-testid='wallet-card']").Should().NotBeNull(),
            TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='wallet-scoped-breakdown']").Should().NotBeNull(
            "ví có silo credit → breakdown per-shop phải hiện");
    }

    [Fact(DisplayName = "Membership API 404 → ẩn hẳn, không crash")]
    public void Api404_Hidden_NoCrash()
    {
        PrimeAuth(token: "tok-vip");
        _gateway.MembershipStatus = HttpStatusCode.NotFound;

        var cut = RenderComponent<ProfileVipSummarySection>();

        WaitForHidden(cut);
        cut.FindAll("[data-testid='profile-vip-summary']").Should().BeEmpty();
        _gateway.MembershipCalls.Should().Be(1, "đã gọi API nhưng fail-open → ẩn");
    }

    [Fact(DisplayName = "Free member không subscription → ẩn hẳn (không có gì đáng hiển thị)")]
    public void FreeMembership_Hidden()
    {
        PrimeAuth(token: "tok-free");
        _gateway.MembershipJson = FreeMembershipJson;

        var cut = RenderComponent<ProfileVipSummarySection>();

        WaitForHidden(cut);
        cut.FindAll("[data-testid='profile-vip-summary']").Should().BeEmpty();
    }
}
