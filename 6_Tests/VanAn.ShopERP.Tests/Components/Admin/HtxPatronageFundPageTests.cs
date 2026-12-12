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
/// CEE CE-2.2 (2026-12-21): bUnit cho HtxPatronage.razor (share grid + minh họa badge + export)
/// và HtxFund.razor (số dư + entries + nguồn Đ84).
/// </summary>
[Trait("Category", "AdminUI")]
public class HtxPatronageFundPageTests : ComponentTestBase
{
    private static readonly Guid HtxId = Guid.Parse("bbbb2222-0000-4000-8000-bbbbbbbbbbbb");

    private void RegisterClients(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new HtxAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<HtxAdminApiClient>.Instance));
        Services.AddSingleton(new MembershipAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<MembershipAdminApiClient>.Instance));
        Services.AddSingleton(new PatronageExportService());
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage PatronageResponder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("htx-profiles"))
            return Json($$"""[{"htxTenantId":"{{HtxId}}","tenantName":"HTX Test A","charterVersion":"v1.0"}]""");
        if (path.EndsWith("patronage"))
            return Json($$"""{"htxTenantId":"{{HtxId}}","from":"2026-10-01T00:00:00Z","to":"2027-01-01T00:00:00Z","computedAt":"2026-12-21T10:00:00Z","usageWeight":0.7,"laborWeight":0.3,"totalUsage":40000000,"totalLabor":40000000,"isEstimate":true,"resolutionRef":"NQ-01","rows":[{"memberId":"{{Guid.NewGuid()}}","memberNumber":"MEM-test-000001","usageAmount":30000000,"usageShare":0.75,"laborAmount":10000000,"laborShare":0.25,"weightedShare":0.6,"estimatedAmount":37800000}]}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage FundResponder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("htx-profiles"))
            return Json($$"""[{"htxTenantId":"{{HtxId}}","tenantName":"HTX Test A","charterVersion":"v1.0"}]""");
        if (path.EndsWith("fund"))
            return Json($$"""{"htxTenantId":"{{HtxId}}","period":"2026-Q4","openingBalance":5000000,"closingBalance":16000000,"dissolutionDisposition":null,"publishFinancials":true,"bySource":[{"source":"InternalIncomeTrich","total":10000000},{"source":"Donation","total":2000000}],"entries":[{"id":"{{Guid.NewGuid()}}","period":"2026-Q4","source":"InternalIncomeTrich","amount":10000000,"basis":"NQ-01","documentRef":null,"createdAt":"2026-12-20T00:00:00Z"},{"id":"{{Guid.NewGuid()}}","period":"2026-Q4","source":"Usage","amount":-1000000,"basis":"PC-01","documentRef":"PC-01","createdAt":"2026-12-20T01:00:00Z"}]}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "CE-2.2-BU1: HtxPatronage render share grid + badge minh họa theo NQ")]
    public void HtxPatronage_Renders_Shares_And_Estimate_Badge()
    {
        RegisterClients(PatronageResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxPatronage>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test A"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("MEM-test-000001");
            cut.Markup.Should().Contain("30,000,000");
            cut.Markup.Should().Contain("37,800,000");        // quyền lợi minh họa
            cut.Markup.Should().Contain("Minh họa theo NQ NQ-01"); // badge chưa quyết toán
            // "P1" format culture-dependent: en-US "75.0 %" vs vi-VN "75.0%" — chỉ assert số.
            cut.Markup.Should().Contain("75.0");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.2-BU2: HtxFund render số dư + nguồn quỹ + entries signed")]
    public void HtxFund_Renders_Balance_Sources_Entries()
    {
        RegisterClients(FundResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxFund>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test A"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("16,000,000");   // closing
            cut.Markup.Should().Contain("5,000,000");    // opening
            cut.Markup.Should().Contain("Trích nội bộ");
            cut.Markup.Should().Contain("-1,000,000");   // chi quỹ âm
            cut.Markup.Should().Contain("Đang công khai"); // publish flag
        }, TimeSpan.FromSeconds(5));
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
