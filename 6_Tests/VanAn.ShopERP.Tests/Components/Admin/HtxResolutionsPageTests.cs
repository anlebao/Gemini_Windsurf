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
/// CEE CE-1.2 (2026-12-21): bUnit cho HtxResolutions.razor — list nghị quyết + config Điều lệ.
/// Real ApiClient backed by StubGatewayHandler (pattern HtxCapitalGovernancePageTests).
/// </summary>
[Trait("Category", "AdminUI")]
public class HtxResolutionsPageTests : ComponentTestBase
{
    private static readonly Guid HtxId = Guid.Parse("aaaa1111-0000-4000-8000-aaaaaaaaaaaa");
    private static readonly Guid ResolutionId = Guid.Parse("dddd4444-0000-4000-8000-dddddddddddd");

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
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage DefaultResponder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("htx-profiles"))
            return Json($$"""[{"htxTenantId":"{{HtxId}}","tenantName":"HTX Test A","charterVersion":"v1.0"}]""");
        if (path.EndsWith("resolutions/config"))
            return Json("""{"patronagePoolMinPct":0.51,"fundMinPctExternal":0.05,"usageWeight":0.7,"laborWeight":0.3,"effectiveFrom":null,"isCustom":false}""");
        if (path.EndsWith("resolutions"))
            return Json($$"""[{"id":"{{ResolutionId}}","period":"2026-Q4","totalDistributable":120000000,"fundAllocationPct":0.05,"otherFundPct":0,"patronagePoolPct":0.6,"capitalPoolPct":0.4,"resolutionRef":"NQ-05/2026","effectiveDate":"2026-12-31T00:00:00Z","quorumPct":0.72,"approvalPct":0.85,"minutesRef":"BB-05","status":"Draft","enteredByUserId":"{{Guid.NewGuid()}}","approvedByUserId":null,"approvedAt":null,"createdAt":"2026-12-20T00:00:00Z"}]""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "CE-1.2-BU1: HtxResolutions render danh sách nghị quyết + config mặc định")]
    public void HtxResolutions_Renders_List_And_Default_Config()
    {
        RegisterClients(DefaultResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxResolutions>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test A"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("2026-Q4");
            cut.Markup.Should().Contain("120,000,000");
            cut.Markup.Should().Contain("NQ-05/2026");
            cut.Markup.Should().Contain("Nháp");
            cut.Markup.Should().Contain("Mặc định luật/BOM");
            cut.Markup.Should().Contain("Phê duyệt");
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
