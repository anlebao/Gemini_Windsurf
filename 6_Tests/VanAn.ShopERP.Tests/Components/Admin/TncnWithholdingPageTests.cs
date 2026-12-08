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
/// A1 TNCN (2026-12-08): bUnit cho TncnWithholding.razor —
/// tenant picker + config panel + report grid + tổng kết.
/// </summary>
[Trait("Category", "AdminUI")]
public class TncnWithholdingPageTests : ComponentTestBase
{
    private static readonly Guid TenantId = Guid.Parse("cccc3333-0000-4000-8000-cccccccccccc");
    private static readonly Guid PayeeId = Guid.Parse("dddd4444-0000-4000-8000-dddddddddddd");

    private void RegisterClients(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new TncnWithholdingApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<TncnWithholdingApiClient>.Instance));
        Services.AddSingleton(new TenantApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<TenantApiClient>.Instance));
        Services.AddSingleton(new TncnWithholdingExportService());
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Responder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.Contains("tenants/paged"))
            return Json($$"""{"items":[{"id":"{{TenantId}}","name":"HTX Vạn An","businessType":0,"status":0}],"total":1,"page":1,"pageSize":200}""");
        if (path.EndsWith("tncn-withholding/config"))
            return Json("""{"enabled":true,"rate":0.10,"threshold":2000000}""");
        if (path.EndsWith("tncn-withholding/report"))
            return Json($$"""{"items":[{"id":"{{Guid.NewGuid()}}","withdrawalRequestId":"{{Guid.NewGuid()}}","payeeCustomerId":"{{PayeeId}}","payeeName":"Nguyễn Văn A","grossAmount":5000000,"withheldAmount":500000,"netAmount":4500000,"rate":0.10,"createdAt":"2026-12-08T10:00:00Z"}],"totalGross":5000000,"totalWithheld":500000,"totalNet":4500000}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "A1-BU1: Trang TNCN render config + report grid + tổng kết")]
    public void TncnPage_Renders_Config_And_Report()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.TncnWithholding>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Vạn An"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(TenantId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Nguyễn Văn A");
            cut.Markup.Should().Contain("5,000,000");   // gross
            cut.Markup.Should().Contain("500,000");     // withheld
            cut.Markup.Should().Contain("4,500,000");   // net
            cut.Markup.Should().Contain("config-panel");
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
