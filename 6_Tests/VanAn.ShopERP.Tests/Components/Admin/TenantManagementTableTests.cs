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
/// Admin tenants upgrade đợt-1 (2026-12-07): cột Cell (Tenant.CellId/ShopInstance.CellId
/// → link /admin/cells), badge "posting off" (PA-11), search mở rộng slug/email/phone,
/// filter theo status cụ thể + filter "Đang tắt posting". Gateway stub qua IHttpClientFactory
/// (pattern TenantSignupReviewTests).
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

    private static string TenantsJson() => $$"""
        [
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
                "createdAt": "2026-01-01T00:00:00Z"
            },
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
                "createdAt": "2026-01-02T00:00:00Z"
            }
        ]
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

    private HttpResponseMessage Dispatcher(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/api/v1/tenants")) return Json(HttpStatusCode.OK, TenantsJson());
        if (path.EndsWith("/api/v1/shop-instances")) return Json(HttpStatusCode.OK, ShopInstancesJson());
        if (path.EndsWith("/api/v1/cells")) return Json(HttpStatusCode.OK, CellsJson());
        return Json(HttpStatusCode.OK, "[]");
    }

    private IRenderedComponent<TenantManagement> Render()
    {
        RegisterServices(new StubGatewayHandler(Dispatcher));
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TenantManagement>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Quán Trà Chanh"));
        return cut;
    }

    [Fact]
    public void Table_Shows_Cell_Column_With_Linked_Code()
    {
        var cut = Render();
        // TenantA bound trực tiếp vào CellId → hiện cell code + link /admin/cells
        cut.Markup.Should().Contain("cell-lab");
        var cellCol = cut.Find("[data-testid='cell-col-" + TenantA + "']");
        cellCol.InnerHtml.Should().Contain("/admin/cells");
        // TenantB không bound → "—"
        cut.Markup.Should().NotContain("cell-col-" + TenantB + "\">cell-lab");
    }

    [Fact]
    public void Table_Shows_PostingOff_Badge_For_Disabled_Tenant()
    {
        var cut = Render();
        cut.Find("[data-testid='posting-off-" + TenantA + "']").Should().NotBeNull();
        cut.FindAll("[data-testid^='posting-off-']").Should().HaveCount(1); // TenantB (enabled) không có
    }

    [Fact]
    public void Search_By_Slug_Email_Phone_Filters()
    {
        var cut = Render();
        var search = cut.Find("#filter-search");

        search.Change("tra-chanh"); // slug
        cut.Markup.Should().Contain("Quán Trà Chanh");
        cut.Markup.Should().NotContain("Cafe Sáng Mai");

        search.Change("trachanh@example"); // email
        cut.Markup.Should().Contain("Quán Trà Chanh");
        cut.Markup.Should().NotContain("Cafe Sáng Mai");

        search.Change("0901111222"); // phone
        cut.Markup.Should().Contain("Quán Trà Chanh");
        cut.Markup.Should().NotContain("Cafe Sáng Mai");
    }

    [Fact]
    public void Status_Filter_Suspended_Shows_Only_Suspended()
    {
        var cut = Render();
        cut.Find("#filter-verifystatus").Change("suspended");
        // TenantB status=2 (Suspended); TenantA status=1 (Active)
        cut.Markup.Should().Contain("Cafe Sáng Mai");
        cut.Markup.Should().NotContain("Quán Trà Chanh");
    }

    [Fact]
    public void Posting_Filter_Off_Shows_Only_Disabled_Tenants()
    {
        var cut = Render();
        cut.Find("#filter-postingoff").Change("off");
        cut.Markup.Should().Contain("Quán Trà Chanh");
        cut.Markup.Should().NotContain("Cafe Sáng Mai");
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body)
        => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
