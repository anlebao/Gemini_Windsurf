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
/// CEE CE-2.1 (2026-12-21): bUnit cho HtxClassification.razor — list + badge + reconcile panel.
/// </summary>
[Trait("Category", "AdminUI")]
public class HtxClassificationPageTests : ComponentTestBase
{
    private static readonly Guid HtxId = Guid.Parse("aaaa1111-0000-4000-8000-aaaaaaaaaaaa");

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
        if (path.EndsWith("classification/reconcile"))
            return Json($$"""{"orderCount":2,"classifiedInternalTotal":3000000,"classifiedExternalTotal":2000000,"flagInternalTotal":5000000,"flagExternalTotal":0,"journalInternalTotal":3000000,"journalExternalTotal":2000000,"flagMismatchCount":1,"mismatches":[{"orderId":"{{Guid.NewGuid()}}","orderDate":"2026-12-01T00:00:00Z","amount":2000000,"flagInternal":true,"classifiedLabel":"External","reason":"Buyer là thành viên liên kết — Đ4.1 chỉ tính chính thức."}]}""");
        if (path.EndsWith("classification"))
            return Json($$"""[{"id":"{{Guid.NewGuid()}}","sourceType":"Order","sourceId":"{{Guid.NewGuid()}}","label":"Internal","amount":3000000,"internalAmount":3000000,"externalAmount":0,"buyerCustomerId":"{{Guid.NewGuid()}}","buyerMemberId":"{{Guid.NewGuid()}}","buyerMemberNumber":"MEM-test-000001","agreementRef":"MA:abc123","ruleVersion":"cee-2.1@default","classifiedAt":"2026-12-21T00:00:00Z","isLatest":true,"sourceDate":"2026-12-01T00:00:00Z"}]""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "CE-2.1-BU1: HtxClassification render nhãn nội bộ + reconcile mismatch")]
    public void HtxClassification_Renders_Labels_And_Reconcile()
    {
        RegisterClients(DefaultResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxClassification>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test A"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Nội bộ");
            cut.Markup.Should().Contain("3,000,000");
            cut.Markup.Should().Contain("MEM-test-000001");
            cut.Markup.Should().Contain("cee-2.1@default");
            cut.Markup.Should().Contain("1 đơn lệch");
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
