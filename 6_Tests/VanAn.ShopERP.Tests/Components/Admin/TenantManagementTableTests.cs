using System.Net;
using System.Text;
using System.Web;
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
/// Admin tenants đợt-2 (2026-12-07): server-side paging + action dropdown.
/// Page gọi GET /api/v1/tenants/paged với filter params — stub assert querystring,
/// trả {items,total} để render. (đợt-1: cell col, posting badge, search/filter).
/// </summary>
public class TenantManagementTableTests : ComponentTestBase
{
    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CellId = Guid.Parse("ce11ce11-0000-4000-8000-ce11ce11ce11");
    private static readonly Guid ShopInstanceId = Guid.Parse("99999999-8888-7777-6666-555555555555");

    private void RegisterServices(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient("GatewayClient")).Returns(httpClient);
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton(Mock.Of<IJwtTokenService>());
        var authProvider = new TestAuthenticationStateProvider();
        Services.AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(authProvider);
        Services.AddSingleton(Mock.Of<IOcrMenuKnowledgeService>());

        Services.AddSingleton(new TenantClaimApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<TenantClaimApiClient>.Instance));
        Services.AddSingleton(new TenantOnboardingApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<TenantOnboardingApiClient>.Instance));
        Services.AddSingleton(new ShopInstanceApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<ShopInstanceApiClient>.Instance));
        Services.AddSingleton(new TenantApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<TenantApiClient>.Instance));
        Services.AddSingleton(new MembershipAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<MembershipAdminApiClient>.Instance));
        Services.AddSingleton(new OcrOnboardingApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<OcrOnboardingApiClient>.Instance));
        Services.AddSingleton(new CellApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            authProvider, NullLogger<CellApiClient>.Instance));
    }

    private static string TenantAJson() => $$"""
        {
            "id": "{{TenantA}}",
            "name": "Quán Trà Chanh",
            "businessType": 2,
            "type": null,
            "status": 1,
            "shopInstanceId": "{{ShopInstanceId}}",
            "cellId": "{{CellId}}",
            "accountingPostingEnabled": false,
            "contactEmail": "trachanh@example.vn",
            "contactPhone": "0901111222",
            "slug": "tra-chanh",
            "lastOrderAt": "2026-12-05T10:30:00Z",
            "createdAt": "2026-01-01T00:00:00Z"
        }
        """;

    private static string TenantBJson() => $$"""
        {
            "id": "{{TenantB}}",
            "name": "Cafe Sáng Mai",
            "businessType": 1,
            "type": null,
            "status": 2,
            "shopInstanceId": null,
            "cellId": null,
            "accountingPostingEnabled": true,
            "contactEmail": null,
            "contactPhone": null,
            "slug": "cafe-sang-mai",
            "lastOrderAt": null,
            "createdAt": "2026-01-02T00:00:00Z"
        }
        """;

    private static string CellsJson() => $$"""
        [{
            "id": "{{CellId}}",
            "code": "cell-lab",
            "type": "edge",
            "status": "Active",
            "provisionState": "Enrolled",
            "boundInstances": [],
            "boundTenants": [],
            "createdAt": "2026-12-01T00:00:00Z"
        }]
        """;

    private static string ShopInstancesJson() => $$"""
        [{
            "id": "{{ShopInstanceId}}",
            "baseUrl": "https://cell-lab.local",
            "label": "Cell Lab ShopERP",
            "maxTenants": 100,
            "isActive": true,
            "healthStatus": "Healthy",
            "tenantCount": 1,
            "cellId": null,
            "createdAt": "2026-01-01T00:00:00Z"
        }]
        """;

    /// <summary>Stub mô phỏng server-side filter: trả trang tenant khớp querystring.</summary>
    private sealed class PagedStubHandler : HttpMessageHandler
    {
        public List<string> PagedRequests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;

            if (path.EndsWith("/api/v1/tenants/paged"))
            {
                PagedRequests.Add(uri.Query);
                var q = HttpUtility.ParseQueryString(uri.Query);
                var page = int.Parse(q["page"] ?? "1");
                var pageSize = int.Parse(q["pageSize"] ?? "25");
                var search = q["search"];
                var status = q["status"];
                var posting = q["posting"];

                var items = new List<string> { TenantAJson(), TenantBJson() };
                if (!string.IsNullOrEmpty(search))
                {
                    var term = search.ToLower();
                    items = items.Where(j =>
                        j.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
                }
                if (!string.IsNullOrEmpty(status))
                {
                    var statusNum = status switch
                    {
                        "active" => "\"status\": 1",
                        "suspended" => "\"status\": 2",
                        "pending" => "\"status\": 0",
                        "inactive" => "\"status\": 3",
                        _ => null,
                    };
                    if (statusNum is not null)
                        items = items.Where(j => j.Contains(statusNum)).ToList();
                }
                if (posting == "off")
                    items = items.Where(j => j.Contains("\"accountingPostingEnabled\": false")).ToList();
                if (posting == "on")
                    items = items.Where(j => !j.Contains("\"accountingPostingEnabled\": false")).ToList();

                var total = items.Count;
                var paged = items.Skip((page - 1) * pageSize).Take(pageSize);
                return Json(HttpStatusCode.OK,
                    $"{{\"items\":[{string.Join(",", paged)}],\"total\":{total},\"page\":{page},\"pageSize\":{pageSize}}}");
            }

            if (path.EndsWith("/api/v1/tenants"))
                return Json(HttpStatusCode.OK, $"[{TenantAJson()},{TenantBJson()}]");
            // đợt-3: detail page endpoints
            if (path.EndsWith("/accounting-posting"))
                return Json(HttpStatusCode.OK, "{\"enabled\":false}");
            if (path.EndsWith($"/api/v1/tenants/{TenantA}"))
                return Json(HttpStatusCode.OK, TenantAJson());
            if (path.EndsWith($"/api/v1/tenants/{TenantB}"))
                return Json(HttpStatusCode.OK, TenantBJson());
            if (path.EndsWith("/api/v1/shop-instances")) return Json(HttpStatusCode.OK, ShopInstancesJson());
            if (path.EndsWith("/api/v1/cells")) return Json(HttpStatusCode.OK, CellsJson());
            return Json(HttpStatusCode.OK, "[]");
        }

        private static Task<HttpResponseMessage> Json(HttpStatusCode code, string body)
            => Task.FromResult(new HttpResponseMessage(code)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }

    private (IRenderedComponent<TenantManagement> cut, PagedStubHandler stub) Render()
    {
        var stub = new PagedStubHandler();
        RegisterServices(stub);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TenantManagement>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Quán Trà Chanh"));
        return (cut, stub);
    }

    [Fact]
    public void Table_Shows_Cell_Column_With_Linked_Code()
    {
        var (cut, _) = Render();
        cut.Markup.Should().Contain("cell-lab");
        var cellCol = cut.Find("[data-testid='cell-col-" + TenantA + "']");
        cellCol.InnerHtml.Should().Contain("/admin/cells");
    }

    [Fact]
    public void Table_Shows_PostingOff_Badge_For_Disabled_Tenant()
    {
        var (cut, _) = Render();
        cut.Find("[data-testid='posting-off-" + TenantA + "']").Should().NotBeNull();
        cut.FindAll("[data-testid^='posting-off-']").Should().HaveCount(1);
    }

    [Fact]
    public void Search_Sends_Server_Filter_After_Debounce()
    {
        var (cut, stub) = Render();
        cut.Find("#filter-search").Input("tra-chanh");
        // Debounce 350ms → chờ request paged mang search=
        cut.WaitForAssertion(() =>
            stub.PagedRequests.Should().Contain(r => r.Contains("search=tra-chanh")),
            TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Status_Filter_Sends_Status_Param_And_Filters()
    {
        var (cut, stub) = Render();
        cut.Find("#filter-verifystatus").Change("suspended");
        cut.WaitForAssertion(() =>
        {
            stub.PagedRequests.Should().Contain(r => r.Contains("status=suspended"));
            cut.Markup.Should().Contain("Cafe Sáng Mai");
            cut.Markup.Should().NotContain("Quán Trà Chanh");
        });
    }

    [Fact]
    public void Posting_Filter_Sends_Posting_Param()
    {
        var (cut, stub) = Render();
        cut.Find("#filter-postingoff").Change("off");
        cut.WaitForAssertion(() =>
        {
            stub.PagedRequests.Should().Contain(r => r.Contains("posting=off"));
            cut.Markup.Should().Contain("Quán Trà Chanh");
            cut.Markup.Should().NotContain("Cafe Sáng Mai");
        });
    }

    [Fact]
    public void ActionMenu_Opens_On_Dots_Click_And_Shows_Items()
    {
        var (cut, _) = Render();
        cut.Find($"[data-testid='action-menu-btn-{TenantA}'] button").Click();
        var menu = cut.Find($"[data-testid='action-menu-{TenantA}']");
        menu.TextContent.Should().Contain("Khởi tạo nhanh");
        menu.TextContent.Should().Contain("Tạm ngưng");
        menu.TextContent.Should().Contain("Vô hiệu hoá");
        // Click item đầu → menu đóng
        menu.QuerySelector(".action-menu-item")!.Click();
        cut.FindAll($"[data-testid='action-menu-{TenantA}']").Should().BeEmpty();
    }

    private static string TenantsPage(int count)
    {
        var items = string.Join(",", Enumerable.Range(1, count).Select(i => $$"""
            {"id":"{{Guid.NewGuid()}}","name":"Tenant {{i}}","businessType":1,"status":1,"accountingPostingEnabled":true,"createdAt":"2026-01-01T00:00:00Z"}
            """));
        return items;
    }

    [Fact]
    public void Sort_Header_Click_Sends_Sort_Params()
    {
        var (cut, stub) = Render();
        cut.Find("[data-testid='sort-createdat']").Click();
        cut.WaitForAssertion(() =>
            stub.PagedRequests.Should().Contain(r =>
                r.Contains("sort=createdat") && r.Contains("sortDir=asc")));
        // Click lần 2 → desc
        cut.Find("[data-testid='sort-createdat']").Click();
        cut.WaitForAssertion(() =>
            stub.PagedRequests.Should().Contain(r =>
                r.Contains("sort=createdat") && r.Contains("sortDir=desc")));
    }

    [Fact]
    public void LastOrderAt_Column_Renders_Date_Or_Dash()
    {
        var (cut, _) = Render();
        // TenantA có lastOrderAt trong stub JSON → render ngày; TenantB null → "—"
        var tdA = cut.Find($"[data-testid='last-order-{TenantA}']");
        tdA.TextContent.Should().Contain("2026-");
        var tdB = cut.Find($"[data-testid='last-order-{TenantB}']");
        tdB.TextContent.Should().Contain("—");
    }

    [Fact]
    public void Tenant_Name_Links_To_Detail_Page()
    {
        var (cut, _) = Render();
        var link = cut.Find($"[data-testid='tenant-link-{TenantA}']");
        link.GetAttribute("href").Should().Be($"/admin/tenants/{TenantA}");
    }

    [Fact]
    public void Detail_Page_Renders_Tenant_Overview()
    {
        var stub = new PagedStubHandler();
        RegisterServices(stub);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TenantDetail>(p => p.Add(x => x.Id, TenantA));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Quán Trà Chanh"));
        cut.Markup.Should().Contain("trachanh@example.vn"); // email
        cut.Markup.Should().Contain("cell-lab");            // cell code resolve
        cut.Markup.Should().Contain("posting off");         // flag badge (accounting-posting stub=false)
        cut.Markup.Should().Contain("2026-");               // lastOrderAt
    }

    [Fact]
    public void Detail_Page_Shows_NotFound_When_Api_404()
    {
        var stub = new PagedStubHandler();
        RegisterServices(stub);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TenantDetail>(p => p.Add(x => x.Id, Guid.NewGuid()));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Không tìm thấy tenant"));
    }

    [Fact]
    public void Pager_Renders_When_Total_Exceeds_PageSize()
    {
        var stub = new HttpMessageHandlerStub();
        RegisterServices(stub);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TenantManagement>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Tenant 1"));

        cut.Find("[data-testid='tenant-pager']").Should().NotBeNull();
        cut.Markup.Should().Contain("Trang 1/2");
        // Click Sau → request page=2
        cut.FindAll(".tenant-pager button").Last().Click();
        cut.WaitForAssertion(() =>
            stub.Requests.Should().Contain(r => r.Contains("page=2")));
    }

    private sealed class HttpMessageHandlerStub : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/api/v1/tenants/paged"))
            {
                Requests.Add(uri.Query);
                var q = HttpUtility.ParseQueryString(uri.Query);
                var page = int.Parse(q["page"] ?? "1");
                // total=30 > pageSize 25 → 2 trang
                var body = $"{{\"items\":[{TenantsPage(5)}],\"total\":30,\"page\":{page},\"pageSize\":25}}";
                return Json(body);
            }
            if (uri.AbsolutePath.EndsWith("/api/v1/shop-instances")) return Json("[]");
            if (uri.AbsolutePath.EndsWith("/api/v1/cells")) return Json("[]");
            return Json("[]");

            static Task<HttpResponseMessage> Json(string body) => Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
        }
    }
}
