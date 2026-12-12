using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Admin;

/// <summary>
/// B4 (2026-12-08): bUnit cho HtxDocuments.razor — thư viện mẫu + điền params
/// + render → preview + bảng văn bản đã sinh.
/// </summary>
[Trait("Category", "AdminUI")]
public class HtxDocumentsPageTests : ComponentTestBase
{
    private static readonly Guid TenantId = Guid.Parse("bbbb2222-0000-4000-8000-bbbbbbbbbbbb");
    private static readonly Guid TemplateId = Guid.Parse("cccc3333-0000-4000-8000-cccccccccccc");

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
        Services.AddSingleton(Mock.Of<IJSRuntime>());
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Responder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.Contains("htx-profiles"))
            return Json($$"""[{"htxTenantId":"{{TenantId}}","tenantName":"HTX Đức Nghĩa","status":0}]""");
        if (path.Contains("document-templates") && req.Method == HttpMethod.Get)
            return Json($$"""
                {"platform":[{"id":"{{TemplateId}}","code":"dieu-le-htx","name":"Điều lệ HTX (khung chung)",
                 "kind":"DieuLe","version":1,"effectiveFrom":"2026-01-01T00:00:00Z","sector":"Common","parentCode":null,
                 "bodyMarkdown":"Tên: [P.1]","paramSchemaJson":"[{\"key\":\"P.1\",\"label\":\"Tên HTX\",\"required\":true}]",
                 "isPlatformDefault":true,"isActive":true}],"clones":[]}
                """);
        if (path.Contains("/render") && req.Method == HttpMethod.Post)
            return Json($$"""
                {"id":"{{Guid.NewGuid()}}","templateId":"{{TemplateId}}","templateVersion":1,
                 "title":"Điều lệ HTX (khung chung)","paramsJson":"{}","sourceRef":null,
                 "renderedMarkdown":"Tên: HTX Đức Nghĩa","renderedHash":"abc123abc123abc123abc123abc123abc123abc123abc123abc123abc123abc123ab",
                 "generatedByUserId":"{{Guid.NewGuid()}}","generatedAt":"2026-12-08T10:00:00Z"}
                """);
        if (path.Contains("htx/documents"))
            return Json("[]");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "B4-BU1: Thư viện mẫu hiển thị + chọn mẫu → form params")]
    public void Page_Renders_Templates_And_ParamForm()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxDocuments>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Đức Nghĩa"), TimeSpan.FromSeconds(5));
        cut.Find("select.vanan-select[data-testid='htx-picker']").Change(TenantId.ToString());

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Điều lệ HTX (khung chung)"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='pick-template']").Click();

        cut.Markup.Should().Contain("P.1 — Tên HTX");
        cut.Find("[data-testid='param-P.1']").Should().NotBeNull();
    }

    [Fact(DisplayName = "B4-BU2: Render → preview markdown + nút tải docx")]
    public void Render_Shows_Preview_And_Download()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxDocuments>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Đức Nghĩa"), TimeSpan.FromSeconds(5));
        cut.Find("select.vanan-select[data-testid='htx-picker']").Change(TenantId.ToString());
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Điều lệ HTX"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='pick-template']").Click();
        cut.Find("[data-testid='render-btn']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Tên: HTX Đức Nghĩa");
            cut.Find("[data-testid='download-docx']").Should().NotBeNull();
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
