using System.Net;
using System.Text;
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
/// CEE CE-2.3 (2026-12-21): bUnit cho CoopStatementContent (3 member types + disclaimer)
/// + MyCoopSection (entry-point visibility theo membership).
/// </summary>
public class CoopStatementTests : TestContext
{
    private static readonly Guid MemberId = Guid.Parse("cccc3333-0000-4000-8000-cccccccccccc");

    private void RegisterMembershipClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new MembershipHttpService(
            httpFactory.Object, NullLogger<MembershipHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<ITenantService, StubTenantService>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult("tok-test");
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static Func<HttpRequestMessage, HttpResponseMessage> Responder(string memberType, string statementJson)
        => req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("members/my"))
                return Json($$"""[{"id":"{{MemberId}}","htxTenantId":"{{Guid.NewGuid()}}","membershipType":"{{memberType}}","memberNumber":"MEM-test-000001","status":"Active","joinedAt":"2026-01-01T00:00:00Z","capitalContributionAmount":10000000}]""");
            if (path.EndsWith("/statement"))
                return Json(statementJson);
            if (path.EndsWith("/transactions"))
                return Json("[]");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };

    private const string OfficialStatement =
        """{"memberId":"cccc3333-0000-4000-8000-cccccccccccc","memberNumber":"MEM-test-000001","legalMemberType":"OfficialMember","memberStatus":"Active","htxTenantId":"dddd4444-0000-4000-8000-dddddddddddd","committedCapital":10000000,"contributedCapital":4000000,"remainingCapital":6000000,"usageAmount":20000000,"laborAmount":0,"weightedShare":0.7,"estimatedBenefit":null,"financialsPublished":true,"fundClosingBalance":16000000,"computedAt":"2026-12-21T10:00:00Z","disclaimers":["Số liệu minh họa — chưa quyết toán"]}""";

    private const string LinkedNonCapitalStatement =
        """{"memberId":"cccc3333-0000-4000-8000-cccccccccccc","memberNumber":"MEM-test-000002","legalMemberType":"LinkedNonCapitalMember","memberStatus":"Active","htxTenantId":"dddd4444-0000-4000-8000-dddddddddddd","committedCapital":null,"contributedCapital":0,"remainingCapital":null,"usageAmount":null,"laborAmount":null,"weightedShare":null,"estimatedBenefit":null,"financialsPublished":false,"fundClosingBalance":null,"computedAt":"2026-12-21T10:00:00Z","disclaimers":["Số liệu minh họa — chưa quyết toán"]}""";

    [Fact(DisplayName = "CE-2.3-BU1: Statement official — vốn + pool + disclaimer + fund")]
    public void Statement_Official_Renders_All_Sections()
    {
        RegisterMembershipClient(Responder("OfficialMember", OfficialStatement));
        var cut = RenderComponent<CoopStatementContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Thành viên chính thức");
            cut.Markup.Should().Contain("4,000,000");           // contributed
            cut.Markup.Should().Contain("Còn thiếu 6,000,000");  // remaining
            cut.Markup.Should().Contain("chưa quyết toán");      // disclaimer
            cut.Markup.Should().Contain("Quỹ chung HTX");        // published fund
            cut.Markup.Should().Contain("Sử dụng DV");           // pool card
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.3-BU2: Statement linked non-capital — KHÔNG thấy pool/vốn")]
    public void Statement_LinkedNonCapital_Hides_Pool()
    {
        RegisterMembershipClient(Responder("LinkedNonCapitalMember", LinkedNonCapitalStatement));
        var cut = RenderComponent<CoopStatementContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Liên kết không góp vốn");
            cut.FindAll("[data-testid='coop-capital']").Should().BeEmpty(); // capital card hidden
            cut.FindAll("[data-testid='coop-pool']").Should().BeEmpty();    // pool card hidden
            cut.FindAll("[data-testid='coop-fund']").Should().BeEmpty();    // fund hidden (not published)
            cut.Markup.Should().NotContain("chia lãi");                     // copy rule
        }, TimeSpan.FromSeconds(5));
    }

    private const string OfficialStatementWithStory =
        """{"memberId":"cccc3333-0000-4000-8000-cccccccccccc","memberNumber":"MEM-test-000001","legalMemberType":"OfficialMember","memberStatus":"Active","htxTenantId":"dddd4444-0000-4000-8000-dddddddddddd","committedCapital":10000000,"contributedCapital":4000000,"remainingCapital":6000000,"usageAmount":20000000,"laborAmount":0,"weightedShare":0.7,"estimatedBenefit":4032000,"financialsPublished":true,"fundClosingBalance":16000000,"settledAmount":null,"settledPeriods":[],"moneyStory":{"period":"2026-Q4","runStatus":"Paid","resolutionRef":"NQ-2026-042","totalDistributable":10000000,"fundTrich":2000000,"otherTrich":0,"remainder":8000000,"patronagePool":5600000,"capitalPool":2400000,"undistributed":0,"myPatronageAmount":4032000,"myCapitalAmount":0,"myWithheldAmount":400000,"myNetAmount":3632000,"myWeightedShare":0.72,"myCapitalShare":0},"usageWeight":0.7,"laborWeight":0.3,"totalUsage":28000000,"totalLabor":0,"computedAt":"2026-12-21T10:00:00Z","disclaimers":["Số liệu minh họa — chưa quyết toán"]}""";

    private const string LinkedNonCapitalWithStory =
        """{"memberId":"cccc3333-0000-4000-8000-cccccccccccc","memberNumber":"MEM-test-000002","legalMemberType":"LinkedNonCapitalMember","memberStatus":"Active","htxTenantId":"dddd4444-0000-4000-8000-dddddddddddd","committedCapital":null,"contributedCapital":0,"remainingCapital":null,"usageAmount":null,"laborAmount":null,"weightedShare":null,"estimatedBenefit":null,"financialsPublished":false,"fundClosingBalance":null,"settledAmount":null,"settledPeriods":[],"moneyStory":{"period":"2026-Q4","runStatus":"Paid","resolutionRef":"NQ-2026-042","totalDistributable":10000000,"fundTrich":2000000,"otherTrich":0,"remainder":8000000,"patronagePool":5600000,"capitalPool":2400000,"undistributed":0,"myPatronageAmount":null,"myCapitalAmount":null,"myWithheldAmount":null,"myNetAmount":null,"myWeightedShare":null,"myCapitalShare":null},"usageWeight":null,"laborWeight":null,"totalUsage":null,"totalLabor":null,"computedAt":"2026-12-21T10:00:00Z","disclaimers":["Số liệu minh họa — chưa quyết toán"]}""";

    [Fact(DisplayName = "DashP1-BU6: Money story waterfall — official thấy đủ tầng + TNCN + thực nhận")]
    public void MoneyStory_Official_Renders_Waterfall()
    {
        RegisterMembershipClient(Responder("OfficialMember", OfficialStatementWithStory));
        var cut = RenderComponent<CoopStatementContent>();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='coop-money-story']").Should().HaveCount(1);
            cut.Markup.Should().Contain("Kỳ này bạn được chia");
            cut.Markup.Should().Contain("10,000,000");          // thặng dư
            cut.Markup.Should().Contain("2,000,000");           // trích quỹ
            cut.Markup.Should().Contain("8,000,000");           // phần chia
            cut.Markup.Should().Contain("5,600,000");           // pool đóng góp
            cut.Markup.Should().Contain("2,400,000");           // pool vốn
            cut.Markup.Should().Contain("4,032,000");           // phần của member
            cut.Markup.Should().Contain("Thuế TNCN");           // khấu trừ
            cut.Markup.Should().Contain("3,632,000");           // thực nhận
            cut.Markup.Should().Contain("NQ-2026-042");         // resolution ref
            cut.Markup.Should().Contain("Đã chi");              // badge Paid
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "DashP1-BU7: Money story — linked non-capital KHÔNG render card")]
    public void MoneyStory_LinkedNonCapital_CardHidden()
    {
        RegisterMembershipClient(Responder("LinkedNonCapitalMember", LinkedNonCapitalWithStory));
        var cut = RenderComponent<CoopStatementContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Liên kết không góp vốn");
            cut.FindAll("[data-testid='coop-money-story']").Should().BeEmpty(); // Đ86.3a
            cut.Markup.Should().NotContain("10,000,000");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.3-BU3: Chưa đăng nhập → màn đăng nhập")]
    public void Statement_NotLoggedIn_LoginPrompt()
    {
        var httpClient = new HttpClient(new StubGatewayHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))
        { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new MembershipHttpService(
            httpFactory.Object, NullLogger<MembershipHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<ITenantService, StubTenantService>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult((string?)null);

        var cut = RenderComponent<CoopStatementContent>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Đăng nhập để xem quyền lợi"),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.3-BU4: MyCoopSection hiện khi có membership, ẩn khi không")]
    public void MyCoopSection_Visibility_By_Membership()
    {
        // Có membership → section hiện
        RegisterMembershipClient(_ => Json(
            $$"""[{"id":"{{MemberId}}","htxTenantId":"{{Guid.NewGuid()}}","membershipType":"OfficialMember","memberNumber":"MEM-test-000001","status":"Active","joinedAt":"2026-01-01T00:00:00Z","capitalContributionAmount":null}]"""));
        var cut = RenderComponent<MyCoopSection>();
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Hợp tác xã của tôi");
            cut.Markup.Should().Contain("MEM-test-000001");
        }, TimeSpan.FromSeconds(5));

        // Click "Quyền lợi" → điều hướng tới /coop/statement
        cut.Find("button").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .Uri.Should().EndWith("/coop/statement");
    }

    [Fact(DisplayName = "CE-2.3-BU5: MyCoopSection ẩn khi không phải member")]
    public void MyCoopSection_Hidden_When_No_Membership()
    {
        RegisterMembershipClient(_ => Json("[]"));
        var cut = RenderComponent<MyCoopSection>();
        cut.WaitForAssertion(() => { }, TimeSpan.FromMilliseconds(500));
        cut.Markup.Should().NotContain("Hợp tác xã của tôi");
    }

    private sealed class StubTenantService : ITenantService
    {
        public Guid GetCurrentTenantId() => Guid.NewGuid();
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
