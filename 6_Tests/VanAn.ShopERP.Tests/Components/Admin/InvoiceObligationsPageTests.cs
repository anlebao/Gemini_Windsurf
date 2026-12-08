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
/// A2 (2026-12-08): bUnit cho InvoiceObligations.razor —
/// tenant picker + summary chips + checklist grid + status badges.
/// </summary>
[Trait("Category", "AdminUI")]
public class InvoiceObligationsPageTests : ComponentTestBase
{
    private static readonly Guid TenantId = Guid.Parse("aaaa1111-0000-4000-8000-aaaaaaaaaaaa");

    private void RegisterClients(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new ComplianceApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<ComplianceApiClient>.Instance));
        Services.AddSingleton(new TenantApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<TenantApiClient>.Instance));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Responder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.Contains("tenants/paged"))
            return Json($$"""{"items":[{"id":"{{TenantId}}","name":"HTX Đức Nghĩa","businessType":0,"status":0}],"total":1,"page":1,"pageSize":200}""");
        if (path.Contains("invoice-obligations"))
            return Json($$"""
                {
                 "tenantId":"{{TenantId}}","from":"2026-01-01T00:00:00Z","to":"2026-12-31T00:00:00Z",
                 "summary":{"total":4,"missing":2,"present":1,"unknown":1,"notRequired":0},
                 "items":[
                   {"flow":1,"docKind":1,"status":1,"sourceId":"{{Guid.NewGuid()}}","sourceLabel":"Đơn abc12345","legalRef":"NĐ 123/2020","amount":150000},
                   {"flow":6,"docKind":3,"status":1,"sourceId":"{{Guid.NewGuid()}}","sourceLabel":"Rút ví 5,000,000đ","legalRef":"Quy chế nội bộ","amount":5000000},
                   {"flow":6,"docKind":2,"status":2,"sourceId":"{{Guid.NewGuid()}}","sourceLabel":"Khấu trừ TNCN 5,000,000đ","legalRef":"TT 111/2013 Đ25","amount":5000000},
                   {"flow":1,"docKind":1,"status":3,"sourceId":"{{Guid.NewGuid()}}","sourceLabel":"Đơn xyz99999","legalRef":"TT 40/2021","amount":220000}
                 ]}
                """);
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "A2-BU1: Trang checklist render summary + grid + status badges")]
    public void Page_Renders_Summary_And_Grid()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.InvoiceObligations>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Đức Nghĩa"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(TenantId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("obligation-summary");
            cut.Markup.Should().Contain("Đơn abc12345");
            cut.Markup.Should().Contain("Rút ví 5,000,000đ");
            cut.Markup.Should().Contain("THIẾU");
            cut.Markup.Should().Contain("Đã có");
            cut.Markup.Should().Contain("Chưa xác định");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "A2-BU2: Status badge màu đúng per trạng thái")]
    public void Page_Status_Badges_Colored()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.InvoiceObligations>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Đức Nghĩa"), TimeSpan.FromSeconds(5));
        cut.Find("select.vanan-select").Change(TenantId.ToString());

        cut.WaitForAssertion(() =>
        {
            var badges = cut.FindAll("[data-testid='status-badge']");
            badges.Count.Should().Be(4);
            badges.Any(b => b.ClassList.Contains("bg-danger")).Should().BeTrue();   // Missing
            badges.Any(b => b.ClassList.Contains("bg-success")).Should().BeTrue();  // Present
            badges.Any(b => b.ClassList.Contains("bg-warning")).Should().BeTrue();  // Unknown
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
