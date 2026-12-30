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
/// PR3B T22 (task_pr3b §T22): bUnit cho PriorityMembershipCard —
/// card render level/hạn; cancel modal hiển thị đúng end-of-period date;
/// nút gia hạn ẩn khi đã có pending payment.
/// </summary>
public class PriorityMembershipCardTests : TestContext
{
    private static readonly Guid CustomerId = Guid.Parse("50000000-0000-0000-0000-0000000000aa");
    private static readonly Guid MembershipId = Guid.Parse("60000000-0000-0000-0000-0000000000aa");
    private static readonly Guid SubscriptionId = Guid.Parse("70000000-0000-0000-0000-0000000000aa");

    /// <summary>F12: membership card giờ load plan catalog qua GET /plans —
    /// stub handler trả 1 membership plan (autoRenew=true) để nút subscribe render.</summary>
    private sealed class StubPlansHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath.Contains("/membership/plans") == true)
            {
                const string plansJson = """
                    [{"code":"vip-monthly","nameVi":"Priority tháng","durationDays":30,
                      "priceVnd":99000,"autoRenew":true,"grantsAnnualDiscount":false,"expiryPolicy":"NeverExpires"}]
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(plansJson, System.Text.Encoding.UTF8, "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private void RegisterServices()
    {
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new StubPlansHandler()) { BaseAddress = new Uri("http://localhost") });
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton(new PriorityMembershipHttpService(
            httpFactory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static PriorityMembershipViewModel PremiumActive(
        DateTime? periodEnd = null, string? pendingUrl = null, bool autoRenew = true,
        DateTime? cancelledAt = null)
        => new(MembershipId, CustomerId,
            Level: PriorityMembershipLevelMirror.Premium,
            Status: PriorityMembershipStatusMirror.Active,
            StartedAt: DateTime.UtcNow.AddMonths(-2),
            SubscriptionId, Period: SubscriptionPeriodMirror.Monthly,
            SubscriptionStatus: PrioritySubscriptionStatusMirror.Active,
            PriceVnd: 99_000m,
            CurrentPeriodStart: DateTime.UtcNow.AddDays(-10),
            CurrentPeriodEnd: periodEnd ?? DateTime.UtcNow.AddDays(20),
            AutoRenew: autoRenew,
            GraceUntil: null,
            CancelledAt: cancelledAt,
            PendingCheckoutUrl: pendingUrl);

    private static PriorityMembershipViewModel FreeNoSubscription()
        => new(null, CustomerId, PriorityMembershipLevelMirror.Free, PriorityMembershipStatusMirror.None, null, null, null, null, null, null, null, false, null, null, null);

    [Fact(DisplayName = "T22a: membership card render level Premium + hạn")]
    public void Card_Renders_Level_And_Expiry()
    {
        RegisterServices();
        var end = DateTime.UtcNow.AddDays(20);

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(end))
            .Add(c => c.CustomerToken, "tok"));

        cut.Find("[data-testid='membership-card']").Should().NotBeNull();
        cut.Find("[data-testid='membership-level']").TextContent.Should().Contain("Premium");
        cut.Find("[data-testid='membership-expiry']").TextContent
            .Should().Contain(end.ToLocalTime().ToString("dd/MM/yyyy"));
        // Active + chưa cancel → nút Hủy hiện; không nút subscribe.
        cut.Find("[data-testid='membership-cancel-btn']").Should().NotBeNull();
        Assert.Throws<ElementNotFoundException>(
            () => cut.Find("[data-testid='membership-subscribe-btn']"));
    }

    [Fact(DisplayName = "T22b: cancel modal nói rõ end-of-period date + không hoàn tiền")]
    public void Cancel_Modal_Shows_End_Of_Period_Date()
    {
        RegisterServices();
        var end = DateTime.UtcNow.AddDays(20);

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(end))
            .Add(c => c.CustomerToken, "tok"));

        cut.Find("[data-testid='membership-cancel-btn']").Click();

        var text = cut.Find("[data-testid='membership-cancel-modal-text']").TextContent;
        text.Should().Contain(end.ToLocalTime().ToString("dd/MM/yyyy"));
        text.Should().Contain("không hoàn tiền");
        cut.Find("[data-testid='membership-cancel-confirm']").Should().NotBeNull();
    }

    [Fact(DisplayName = "T22c: pending payment → nút gia hạn ẩn, hiện 'Tiếp tục thanh toán'")]
    public void Pending_Payment_Hides_Renew_Button()
    {
        RegisterServices();

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(pendingUrl: "https://pay.test/abc"))
            .Add(c => c.CustomerToken, "tok"));

        var pay = cut.Find("[data-testid='membership-pay-pending']");
        pay.GetAttribute("href").Should().Be("https://pay.test/abc");
        Assert.Throws<ElementNotFoundException>(
            () => cut.Find("[data-testid='membership-subscribe-btn']"));
        Assert.Throws<ElementNotFoundException>(
            () => cut.Find("[data-testid='membership-renew-btn']"));
    }

    [Fact(DisplayName = "T22d: chưa có subscription → card Free + nút Đăng ký Premium")]
    public void No_Subscription_Shows_Subscribe()
    {
        RegisterServices();

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, FreeNoSubscription())
            .Add(c => c.CustomerToken, "tok"));

        cut.Find("[data-testid='membership-level']").TextContent.Should().Contain("Miễn phí");
        cut.Find("[data-testid='membership-subscribe-btn']").TextContent.Should().Contain("Đăng ký Premium");
        Assert.Throws<ElementNotFoundException>(
            () => cut.Find("[data-testid='membership-cancel-btn']"));
    }

    [Fact(DisplayName = "VIP-days a: hạn còn xa → expiry hiện 'còn N ngày'")]
    public void Expiry_Shows_Days_Left()
    {
        RegisterServices();
        var end = DateTime.UtcNow.AddDays(10);

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(end))
            .Add(c => c.CustomerToken, "tok"));

        var expected = Math.Max(0, (end.ToLocalTime().Date - DateTime.Today).Days);
        cut.Find("[data-testid='membership-days-left']").TextContent
            .Should().Contain($"còn {expected} ngày");
    }

    [Fact(DisplayName = "VIP-days a2: ≤7 ngày → days-left tô màu warning")]
    public void Expiry_Days_Left_Warning_Under_Week()
    {
        RegisterServices();
        var end = DateTime.UtcNow.AddDays(5);

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(end))
            .Add(c => c.CustomerToken, "tok"));

        cut.Find("[data-testid='membership-days-left']").ClassList
            .Should().Contain("text-warning");
    }

    [Fact(DisplayName = "VIP-days b: hết hạn hôm nay → 'hết hạn hôm nay', không 'còn 0 ngày'")]
    public void Expiry_Today_Shows_Het_Han_Hom_Nay()
    {
        RegisterServices();
        var end = DateTime.UtcNow; // cùng ngày local → DaysLeft = 0

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(end))
            .Add(c => c.CustomerToken, "tok"));

        var el = cut.Find("[data-testid='membership-days-left']");
        el.TextContent.Should().Contain("hết hạn hôm nay");
        el.TextContent.Should().NotContain("còn 0 ngày");
    }

    [Fact(DisplayName = "VIP-days c: đã hủy gia hạn → cancelled note hiện '(còn N ngày)'")]
    public void Cancelled_Note_Shows_Days_Left()
    {
        RegisterServices();
        var end = DateTime.UtcNow.AddDays(10);

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, PremiumActive(end, cancelledAt: DateTime.UtcNow.AddDays(-1)))
            .Add(c => c.CustomerToken, "tok"));

        var expected = Math.Max(0, (end.ToLocalTime().Date - DateTime.Today).Days);
        var note = cut.Find("[data-testid='membership-cancelled-note']").TextContent;
        note.Should().Contain(end.ToLocalTime().ToString("dd/MM/yyyy"));
        note.Should().Contain($"còn {expected} ngày");
    }

    [Fact(DisplayName = "T22e: Membership null → card không render (fail-open)")]
    public void Null_Membership_Renders_Nothing()
    {
        RegisterServices();

        var cut = RenderComponent<PriorityMembershipCard>(p => p
            .Add(c => c.Membership, (PriorityMembershipViewModel?)null)
            .Add(c => c.CustomerToken, "tok"));

        Assert.Throws<ElementNotFoundException>(
            () => cut.Find("[data-testid='membership-card']"));
    }
}
