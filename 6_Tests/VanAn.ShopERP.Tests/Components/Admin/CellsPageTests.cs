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
            "boundTenants": [
                { "tenantId": "11111111-1111-1111-1111-111111111111", "name": "Quán Trà", "shopInstanceId": "22222222-2222-2222-2222-222222222222" },
                { "tenantId": "33333333-3333-3333-3333-333333333333", "name": "Cafe Sáng", "shopInstanceId": null }
            ],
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
    public void Cells_Renders_Bound_Tenants()
    {
        RegisterCellClient(req => Json(HttpStatusCode.OK, CellsJson()));
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Markup.Should().Contain("Quán Trà");
        cut.Markup.Should().Contain("Cafe Sáng");
        cut.Markup.Should().Contain("chưa gán instance");
        cut.Find("[data-testid='cell-tenants-cell-lab']").Should().NotBeNull();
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

    // ── PA-4: pending device approval UI ──

    private static readonly Guid PendingId = Guid.Parse("aa11aa11-0000-4000-8000-aa11aa11aa11");

    private static string PendingJson() => $$"""
        [{
            "id": "{{PendingId}}",
            "code": "pending-abc123",
            "type": "edge",
            "status": "Provisioning",
            "siteId": null,
            "provisionState": "Pending",
            "deviceFingerprint": "fp-aaaa1111bbbb2222cccc3333",
            "imageVersion": "cell-img-1.2.3",
            "announcedAt": "2026-12-06T08:00:00Z",
            "healthStatus": "Unknown",
            "boundInstances": [],
            "createdAt": "2026-12-06T00:00:00Z"
        }]
        """;

    [Fact]
    public void Cells_Renders_Pending_Device_Card()
    {
        RegisterCellClient(req => Json(HttpStatusCode.OK, PendingJson()));
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Thiết bị chờ duyệt (1)"));
        cut.Markup.Should().Contain("cell-img-1.2.3");
        // Pending device must NOT also appear as a fleet row
        cut.FindAll("[data-testid='btn-health-cell']").Should().BeEmpty();
    }

    [Fact]
    public void Cells_Approve_Calls_Gateway_Approve_Endpoint()
    {
        var requests = new List<(string method, string path, string? body)>();
        RegisterCellClient(req =>
        {
            var body = req.Content?.ReadAsStringAsync().Result;
            requests.Add((req.Method.Method, req.RequestUri!.PathAndQuery, body));
            return req.RequestUri!.PathAndQuery.EndsWith("/approve")
                ? Json(HttpStatusCode.OK, PendingJson().Replace("\"Pending\"", "\"Approved\""))
                : Json(HttpStatusCode.OK, PendingJson());
        });
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Thiết bị chờ duyệt"));
        cut.Find("[data-testid='approve-code']").Change("cell-shop-a");
        cut.Find("[data-testid='btn-approve-device']").Click();

        cut.WaitForAssertion(() =>
            requests.Should().Contain(r =>
                r.method == "POST" && r.path == $"/api/v1/cells/{PendingId}/approve"
                && r.body != null && r.body.Contains("cell-shop-a")));
    }

    [Fact]
    public void Cells_Reject_Calls_Gateway_Reject_Endpoint()
    {
        var requests = new List<(string method, string path)>();
        RegisterCellClient(req =>
        {
            requests.Add((req.Method.Method, req.RequestUri!.PathAndQuery));
            return req.RequestUri!.PathAndQuery.EndsWith("/reject")
                ? Json(HttpStatusCode.OK, PendingJson().Replace("\"Pending\"", "\"Rejected\""))
                : Json(HttpStatusCode.OK, PendingJson());
        });
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Thiết bị chờ duyệt"));
        cut.Find("[data-testid='btn-reject-device']").Click();

        cut.WaitForAssertion(() =>
            requests.Should().Contain(r =>
                r.method == "POST" && r.path == $"/api/v1/cells/{PendingId}/reject"));
    }

    // ── PA-10 UI: receipt↔voucher reconcile per cell ──

    private static string ReceiptsJson() => """
        {
            "cellCode": "cell-lab",
            "totalReceipts": 2,
            "linkedCount": 1,
            "pendingCount": 1,
            "rows": [
                {
                    "localReceiptNumber": "RC-CELL-LAB-000001",
                    "orderId": "44444444-4444-4444-4444-444444444444",
                    "issuedAt": "2026-12-07T10:00:00Z",
                    "accountingEntryId": "55555555-5555-5555-5555-555555555555",
                    "voucherNumber": "PT-2026-00042"
                },
                {
                    "localReceiptNumber": "RC-CELL-LAB-000002",
                    "orderId": "66666666-6666-6666-6666-666666666666",
                    "issuedAt": "2026-12-07T10:05:00Z",
                    "accountingEntryId": null,
                    "voucherNumber": null
                }
            ]
        }
        """;

    private HttpResponseMessage CellDispatcher(HttpRequestMessage req)
        => req.RequestUri!.PathAndQuery.EndsWith("/receipts")
            ? Json(HttpStatusCode.OK, ReceiptsJson())
            : Json(HttpStatusCode.OK, CellsJson());

    [Fact]
    public void Cells_Receipts_Button_Loads_Reconcile_Report()
    {
        var requests = new List<(string method, string path)>();
        RegisterCellClient(req =>
        {
            requests.Add((req.Method.Method, req.RequestUri!.PathAndQuery));
            return CellDispatcher(req);
        });
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Find("[data-testid='btn-receipts-cell']").Click();

        cut.WaitForAssertion(() =>
            requests.Should().Contain(r =>
                r.method == "GET" && r.path == "/api/v1/cells/cell-lab/receipts"));
        cut.Markup.Should().Contain("RC-CELL-LAB-000001");
        cut.Markup.Should().Contain("PT-2026-00042");
    }

    [Fact]
    public void Cells_Receipts_Report_Shows_Linked_And_Pending_Counts()
    {
        RegisterCellClient(CellDispatcher);
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Find("[data-testid='btn-receipts-cell']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("RC-CELL-LAB-000002"));
        // Summary counts rendered (1 linked / 1 pending of 2)
        cut.Markup.Should().Contain("2");
        cut.Markup.Should().Contain("pending");
    }

    [Fact]
    public void Cells_Receipts_Empty_Report_Shows_Empty_State()
    {
        RegisterCellClient(req =>
            req.RequestUri!.PathAndQuery.EndsWith("/receipts")
                ? Json(HttpStatusCode.OK, """{"cellCode":"cell-lab","totalReceipts":0,"linkedCount":0,"pendingCount":0,"rows":[]}""")
                : Json(HttpStatusCode.OK, CellsJson()));
        var cut = RenderComponent<Cells>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cell-lab"));
        cut.Find("[data-testid='btn-receipts-cell']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Chưa có biên lai"));
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
