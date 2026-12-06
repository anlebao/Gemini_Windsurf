using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Tests.Components;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Admin;

/// <summary>
/// Edge-Cell S2-9 (2026-12-06): bUnit tests cho /admin/cells — fleet list render,
/// toggle Activate/Decommission qua Gateway API, health badge.
/// Gateway API stub qua IHttpClientFactory (pattern TenantSignupReviewTests).
/// </summary>
public class CellsPageTests : ComponentTestBase
{
    private static readonly Guid CellId = Guid.Parse("ce11ce11-0000-4000-8000-ce11ce11ce11");

    private void RegisterCellClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient("GatewayClient")).Returns(httpClient);
        Services.AddSingleton(new CellApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<CellApiClient>.Instance));
    }

    private static string CellsJson() => $$"""
        [{
            "id": "{{CellId}}",
            "code": "cell-lab",
            "type": "edge",
            "status": "Provisioning",
            "siteId": "lab-virtual",
            "natsLeafUrl": null,
            "apiBaseUrl": null,
            "ingressRelayRoute": "api-labcell.khachvip.online",
            "healthStatus": "Unknown",
            "lastHealthCheck": null,
            "boundInstances": ["Lab Cell ShopERP"],
            "createdAt": "2026-12-06T00:00:00Z"
        }]
        """;

    private static HttpResponseMessage Json(HttpStatusCode code, string body)
        => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public void Cells_Renders_Fleet_Row()
    {
        RegisterCellClient(req => Json(HttpStatusCode.OK, CellsJson()));
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Markup.Should().Contain("Provisioning");
        cut.Markup.Should().Contain("api-labcell.khachvip.online");
        cut.Markup.Should().Contain("Lab Cell ShopERP");
    }

    [Fact]
    public void Cells_Shows_Empty_State()
    {
        RegisterCellClient(req => Json(HttpStatusCode.OK, "[]"));
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Chưa có cell nào"));
    }

    [Fact]
    public void Cells_Activate_Calls_Gateway_Activate_Endpoint()
    {
        var requests = new List<(string method, string path)>();
        RegisterCellClient(req =>
        {
            requests.Add((req.Method.Method, req.RequestUri!.PathAndQuery));
            return Json(HttpStatusCode.OK, CellsJson());
        });
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Find("[data-testid='btn-activate-cell']").Click();

        cut.WaitForAssertion(() =>
            requests.Should().Contain(r =>
                r.method == "PUT" && r.path == $"/api/v1/cells/{CellId}/activate"));
    }

    [Fact]
    public void Cells_Decommission_Calls_Gateway_Decommission_Endpoint()
    {
        var activeJson = CellsJson().Replace("\"Provisioning\"", "\"Active\"");
        var requests = new List<(string method, string path)>();
        RegisterCellClient(req =>
        {
            requests.Add((req.Method.Method, req.RequestUri!.PathAndQuery));
            return Json(HttpStatusCode.OK, activeJson);
        });
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Find("[data-testid='btn-decommission-cell']").Click();

        cut.WaitForAssertion(() =>
            requests.Should().Contain(r =>
                r.method == "PUT" && r.path == $"/api/v1/cells/{CellId}/decommission"));
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
