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
/// QC #218 (2026-12-25): tạo tenant HTX — form có option "Hợp tác xã", sau khi create tenant
/// phải provision HtxProfile (POST /api/admin/membership/htx-profile) để tenant hiện diện
/// trong các màn HTX (Trước fix: không có UI nào tạo được HTX — onboarding HTX impossible).
/// </summary>
public class TenantManagementHtxCreateTests : ComponentTestBase
{
    private static readonly Guid NewTenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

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

    private sealed class CreateRecordingHandler : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body)> Posts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);

            if (request.Method == HttpMethod.Post)
                Posts.Add((request.Method.Method, path, body));

            // Create tenant → trả tenant mới với id cố định
            if (request.Method == HttpMethod.Post && path.EndsWith("/api/v1/tenants"))
                return Json(HttpStatusCode.OK, $$"""
                    {"id":"{{NewTenantId}}","name":"HTX QC Test","businessType":1,"type":null,"status":1,
                     "shopInstanceId":null,"cellId":null,"accountingPostingEnabled":false,
                     "createdAt":"2026-12-25T00:00:00Z"}
                    """);

            if (request.Method == HttpMethod.Post && path.EndsWith("/api/admin/membership/htx-profile"))
                return Json(HttpStatusCode.OK, "{}");

            if (path.EndsWith("/api/v1/tenants/paged"))
                return Json(HttpStatusCode.OK, "{\"items\":[],\"total\":0,\"page\":1,\"pageSize\":25}");
            if (path.EndsWith("/api/v1/tenants"))
                return Json(HttpStatusCode.OK, "[]");
            return Json(HttpStatusCode.OK, "[]");
        }

        private static HttpResponseMessage Json(HttpStatusCode code, string body)
            => new(code)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
    }

    private (IRenderedComponent<TenantManagement> cut, CreateRecordingHandler stub) Render()
    {
        var stub = new CreateRecordingHandler();
        RegisterServices(stub);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TenantManagement>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Tạo tenant mới"), TimeSpan.FromSeconds(3));
        return (cut, stub);
    }

    [Fact]
    public void CreateForm_Offers_Cooperative_Option()
    {
        var (cut, _) = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Tạo tenant mới")).Click();

        cut.WaitForAssertion(() =>
        {
            var select = cut.Find("#tenant-businesstype");
            select.InnerHtml.Should().Contain("Hợp tác xã");
        }, TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void CreateCooperative_Provisions_HtxProfile_After_Tenant_Create()
    {
        var (cut, stub) = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Tạo tenant mới")).Click();

        cut.WaitForAssertion(() => cut.Find("#tenant-name").Should().NotBeNull(), TimeSpan.FromSeconds(2));
        cut.Find("#tenant-name").Change("HTX QC Test");
        cut.Find("#tenant-businesstype").Change("Cooperative");

        // Submit — nút "Tạo" trong modal (không phải "Tạo tenant mới"/"Tạo Tenant + Onboarding" ngoài toolbar)
        var submitBtn = cut.FindAll("button")
            .First(b => b.TextContent.Trim() == "Tạo");
        submitBtn.Click();

        cut.WaitForAssertion(() =>
        {
            // 1. Tenant được tạo qua Gateway PG
            stub.Posts.Should().Contain(p => p.Path.EndsWith("/api/v1/tenants"));
            // 2. HtxProfile được provision cho đúng tenant vừa tạo — đây là bước #218 bổ sung
            var htxPost = stub.Posts.FirstOrDefault(p => p.Path.EndsWith("/api/admin/membership/htx-profile"));
            htxPost.Should().NotBeNull("HTX tenant phải được provision HtxProfile — nếu không tenant vô hình khỏi mọi màn HTX");
            htxPost.Body.Should().Contain(NewTenantId.ToString());
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void CreateCompany_Does_Not_Provision_HtxProfile()
    {
        var (cut, stub) = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Tạo tenant mới")).Click();

        cut.WaitForAssertion(() => cut.Find("#tenant-name").Should().NotBeNull(), TimeSpan.FromSeconds(2));
        cut.Find("#tenant-name").Change("Công ty thường");
        cut.Find("#tenant-businesstype").Change("Company");

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Tạo");
        submitBtn.Click();

        cut.WaitForAssertion(() =>
            stub.Posts.Should().Contain(p => p.Path.EndsWith("/api/v1/tenants")), TimeSpan.FromSeconds(5));
        // Negative: tenant thường tuyệt đối không được tạo HtxProfile
        stub.Posts.Should().NotContain(p => p.Path.EndsWith("/api/admin/membership/htx-profile"));
    }
}
