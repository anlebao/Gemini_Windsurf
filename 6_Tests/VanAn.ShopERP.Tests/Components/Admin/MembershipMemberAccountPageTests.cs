using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Services;
using Xunit;
namespace VanAn.ShopERP.Tests.Components.Admin;

/// <summary>
/// Member-as-User Phase 2 (task_htx_member_user_accounts — 2026-12-30): bUnit cho
/// MembershipApplications members tab — officer actions Cấp TK / Reset MK / Xem hộ.
/// </summary>
[Trait("Category", "AdminUI")]
public class MembershipMemberAccountPageTests : ComponentTestBase
{
    private static readonly Guid MemberId = Guid.Parse("eeee3333-0000-4000-8000-eeeeeeeeeeee");
    private static readonly Guid LinkedMemberId = Guid.Parse("ffff4444-0000-4000-8000-ffffffffffff");
    private static readonly Guid LinkedUserId = Guid.Parse("55555555-0000-4000-8000-555555555555");

    private void RegisterClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new MembershipApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<MembershipApiClient>.Instance));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string MemberJson(Guid id, string number, Guid? memberUserId) =>
        $$"""{"id":"{{id}}","htxTenantId":"{{Guid.NewGuid()}}","memberCustomerId":"{{Guid.NewGuid()}}","memberTenantId":null,"membershipType":"OfficialMember","memberNumber":"{{number}}","status":"Active","joinedAt":"2026-12-24T00:00:00Z","approvedAt":"2026-12-24T00:00:00Z","effectiveAt":null,"terminatedAt":null,"statusReason":null,"capitalContributionAmount":5000000,"displayName":"Nguyễn Văn B","memberUserId":{{(memberUserId is null ? "null" : $"\"{memberUserId}\"")}}}""";

    private static HttpResponseMessage Responder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("applications") && req.Method == HttpMethod.Get)
            return Json("[]");
        if (path.EndsWith("/members") && req.Method == HttpMethod.Get)
            return Json($"[{MemberJson(MemberId, "HTX-2026-0001", null)},{MemberJson(LinkedMemberId, "HTX-2026-0002", LinkedUserId)}]");
        if (path.EndsWith("/account") && req.Method == HttpMethod.Post)
            return Json($$"""{"memberId":"{{MemberId}}","memberNumber":"HTX-2026-0001","userId":"{{Guid.NewGuid()}}","username":"mem-htx-2026-0001","mustChangePassword":true}""");
        if (path.EndsWith("/statement") && req.Method == HttpMethod.Get)
            return Json($$"""{"memberId":"{{MemberId}}","memberNumber":"HTX-2026-0001","legalMemberType":"OfficialMember","memberStatus":"Active","htxTenantId":"{{Guid.NewGuid()}}","committedCapital":5000000,"contributedCapital":3000000,"remainingCapital":2000000,"usageAmount":30000000,"laborAmount":0,"weightedShare":0.72,"estimatedBenefit":4032000,"financialsPublished":true,"fundClosingBalance":9750000,"settledAmount":4032000,"settledPeriods":["2026-Q4"],"moneyStory":null,"usageWeight":0.7,"laborWeight":0.3,"totalUsage":41700000,"totalLabor":0,"computedAt":"2026-12-30T00:00:00Z","disclaimers":["Số liệu minh họa, chưa quyết toán"]}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static IRenderedComponent<ShopERP.Components.Pages.Admin.MembershipApplications> RenderMembersTab(
        Bunit.TestContext ctx)
    {
        var cut = ctx.RenderComponent<ShopERP.Components.Pages.Admin.MembershipApplications>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Hồ sơ xét duyệt"));
        cut.FindAll("button.nav-link").First(b => b.TextContent.Contains("Sổ đăng ký thành viên")).Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Sổ đăng ký thành viên điện tử"));
        return cut;
    }

    [Fact(DisplayName = "MA-BU1: member chưa cấp TK → nút 'Cấp TK'; đã cấp → nút 'Reset MK'")]
    public void MembersTab_RendersAccountButtons_ByMemberUserId()
    {
        RegisterClient(Responder);
        var cut = RenderMembersTab(this);

        cut.Markup.Should().Contain($"provision-account-{MemberId}");
        cut.Markup.Should().Contain($"reprovision-account-{LinkedMemberId}");
        cut.Markup.Should().Contain($"view-statement-{MemberId}");
    }

    [Fact(DisplayName = "MA-BU2: 'Cấp TK' → modal username default mem-{membernumber} → POST account → hiện kết quả")]
    public void ProvisionAccount_Modal_ShowsGeneratedUsername()
    {
        RegisterClient(Responder);
        var cut = RenderMembersTab(this);

        cut.Find($"[data-testid='provision-account-{MemberId}']").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Cấp tài khoản đăng nhập"));
        cut.Markup.Should().Contain("Demo@2026");

        cut.Find("button.btn-primary").Click(); // confirm
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("mem-htx-2026-0001");
            cut.Markup.Should().Contain("bắt buộc đổi");
        });
    }

    [Fact(DisplayName = "MA-BU3: 'Xem hộ' → statement modal render số liệu thật (positive-data assert)")]
    public void ViewStatement_Modal_RendersStatement()
    {
        RegisterClient(Responder);
        var cut = RenderMembersTab(this);

        cut.Find($"[data-testid='view-statement-{MemberId}']").Click();
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Xem hộ");
            cut.Markup.Should().Contain("4,032,000"); // EstimatedBenefit — khớp mock
            cut.Markup.Should().Contain("3,000,000"); // ContributedCapital
            cut.Markup.Should().Contain("2026-Q4");   // SettledPeriods
        });
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
