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
/// CEE CE-1.1 (2026-12-20): bUnit cho HtxCapital.razor + HtxGovernance.razor.
/// @rendermode InteractiveServer — bUnit render-only + select-change (không click modal).
/// Real ApiClient backed by StubGatewayHandler (pattern CellsPageTests).
/// </summary>
[Trait("Category", "AdminUI")]
public class HtxCapitalGovernancePageTests : ComponentTestBase
{
    private static readonly Guid HtxId = Guid.Parse("aaaa1111-0000-4000-8000-aaaaaaaaaaaa");
    private static readonly Guid MemberId = Guid.Parse("bbbb2222-0000-4000-8000-bbbbbbbbbbbb");
    private static readonly Guid TermId = Guid.Parse("cccc3333-0000-4000-8000-cccccccccccc");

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
        if (path.EndsWith("membership/members"))
            return Json($$"""[{"id":"{{MemberId}}","htxTenantId":"{{HtxId}}","memberCustomerId":null,"memberTenantId":null,"membershipType":"OfficialMember","memberNumber":"MEM-test-000001","status":"Active","joinedAt":"2026-01-01T00:00:00Z","approvedAt":null,"effectiveAt":"2026-01-01T00:00:00Z","terminatedAt":null,"statusReason":null,"capitalContributionAmount":5000000}]""");
        if (path.EndsWith("capital/summary"))
            return Json($$"""[{"memberId":"{{MemberId}}","memberNumber":"MEM-test-000001","totalAmount":5000000,"entryCount":1}]""");
        if (path.EndsWith("capital"))
            return Json($$"""[{"id":"{{Guid.NewGuid()}}","memberId":"{{MemberId}}","memberNumber":"MEM-test-000001","kind":"Contribution","amount":5000000,"assetType":"Cash","effectiveAt":"2026-01-05T00:00:00Z","certificateRef":"GCN-001","note":null,"recordedByUserId":"{{Guid.NewGuid()}}","createdAt":"2026-01-05T00:00:00Z"}]""");
        if (path.EndsWith("governance/terms"))
            return Json($$"""[{"id":"{{TermId}}","name":"Nhiệm kỳ I","startDate":"2026-01-01T00:00:00Z","endDate":null,"resolutionRef":"NQ-01","isClosed":false,"activePositionCount":1}]""");
        if (path.EndsWith("governance/positions"))
            return Json($$"""[{"id":"{{Guid.NewGuid()}}","termId":"{{TermId}}","role":"Chairperson","memberId":"{{MemberId}}","memberNumber":"MEM-test-000001","externalName":null,"appointedAt":"2026-01-10T00:00:00Z","endedAt":null,"endReason":null,"isActive":true}]""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "CE-1.1-BU1: HtxCapital render bộ chọn HTX + ghi bút toán sau khi chọn")]
    public void HtxCapital_Renders_Selector_And_Ledger()
    {
        RegisterClients(DefaultResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxCapital>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test A"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("MEM-test-000001");
            cut.Markup.Should().Contain("5,000,000");
            cut.Markup.Should().Contain("GCN-001");
            cut.Markup.Should().Contain("Góp vốn");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-1.1-BU2: HtxGovernance render nhiệm kỳ + chức danh (thuê ngoài badge)")]
    public void HtxGovernance_Renders_Terms_And_Positions()
    {
        RegisterClients(DefaultResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxGovernance>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test A"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Nhiệm kỳ I");
            cut.Markup.Should().Contain("Chủ tịch HĐQT");
            cut.Markup.Should().Contain("MEM-test-000001");
            cut.Markup.Should().Contain("Đóng nhiệm kỳ");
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
