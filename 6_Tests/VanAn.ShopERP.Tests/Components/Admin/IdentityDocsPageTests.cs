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
/// DV-1 (2026-12-12): bUnit cho IdentityDocs.razor (/admin/identity-docs) —
/// SysAdmin review queue Customer Document Vault: filter + verify + reject-with-reason.
/// @rendermode InteractiveServer — bUnit render-only + click buttons.
/// Real ApiClient backed by StubGatewayHandler (pattern HtxCapitalGovernancePageTests).
/// </summary>
[Trait("Category", "AdminUI")]
public class IdentityDocsPageTests : ComponentTestBase
{
    private static readonly Guid DocPending = Guid.Parse("dddd1111-0000-4000-8000-dddddddddddd");
    private static readonly Guid DocVerified = Guid.Parse("eeee2222-0000-4000-8000-eeeeeeeeeeee");
    private static readonly Guid CustomerId = Guid.Parse("cccc3333-0000-4000-8000-cccccccccccc");

    private void RegisterClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new IdentityDocsAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<IdentityDocsAdminApiClient>.Instance));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string DocJson(Guid id, string status, string docType = "BusinessLicense") =>
        $$"""{"id":"{{id}}","customerId":"{{CustomerId}}","docType":"{{docType}}","status":"{{status}}","r2Key":"identity-docs/{{id}}.png","url":"https://r2.example/{{id}}.png?sig=x","sha256":"abc123","sourceFlow":"membership","sourceRefId":null,"reviewNote":null,"verifiedAt":{{(status == "Verified" ? "\"2026-12-11T00:00:00Z\"" : "null")}},"fileName":"gpkd.png","createdAt":"2026-12-10T08:00:00Z"}""";

    private static HttpResponseMessage DefaultResponder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path == "/api/v1/admin/identity-docs" && req.Method == HttpMethod.Get)
            return Json($"[{DocJson(DocPending, "Pending")},{DocJson(DocVerified, "Verified", "IdCardFront")}]");
        if (path.EndsWith("/verify") && req.Method == HttpMethod.Post)
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        if (path.EndsWith("/reject") && req.Method == HttpMethod.Post)
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "DV-1-RV1: render queue — Pending có nút Xác minh/Từ chối, Verified chỉ có nút xem")]
    public void List_Renders_StatusBadges_AndPendingActions()
    {
        RegisterClient(DefaultResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.IdentityDocs>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Giấy phép kinh doanh");
            cut.Markup.Should().Contain("CCCD/CMND mặt trước");
            cut.Markup.Should().Contain("Chờ xác minh");
            cut.Markup.Should().Contain("Đã xác minh");
            cut.Find($"[data-testid='verify-{DocPending}']");
            cut.Find($"[data-testid='reject-{DocPending}']");
            // Verified → không có nút verify/reject
            cut.Markup.Should().NotContain($"verify-{DocVerified}");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "DV-1-RV2: filter status — gửi ?status=Pending lên Gateway")]
    public void Filter_SendsStatusQueryParam()
    {
        var requestedUris = new List<string>();
        RegisterClient(req =>
        {
            requestedUris.Add(req.RequestUri!.ToString());
            return Json("[]");
        });
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.IdentityDocs>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Không có giấy tờ"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='filter-status']").Change("Rejected");
        cut.Find("[data-testid='filter-apply']").Click();

        cut.WaitForAssertion(() =>
            requestedUris.Should().Contain(u => u.Contains("status=Rejected")), TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "DV-1-RV3: click Xác minh → POST /verify → reload queue")]
    public void Verify_PostsToGateway_AndReloads()
    {
        var postedPaths = new List<string>();
        RegisterClient(req =>
        {
            if (req.Method == HttpMethod.Post)
            {
                postedPaths.Add(req.RequestUri!.AbsolutePath);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return Json($"[{DocJson(DocPending, "Pending")}]");
        });
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.IdentityDocs>();
        cut.WaitForAssertion(() => cut.Find($"[data-testid='verify-{DocPending}']"), TimeSpan.FromSeconds(5));

        cut.Find($"[data-testid='verify-{DocPending}']").Click();

        cut.WaitForAssertion(() =>
        {
            postedPaths.Should().Contain(p => p.EndsWith($"/identity-docs/{DocPending}/verify"));
            cut.Markup.Should().Contain("Đã xác minh — giấy tờ tái sử dụng");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "DV-1-RV4: Từ chối → dialog bắt buộc lý do → POST /reject với reason")]
    public void Reject_RequiresReason_AndPostsReason()
    {
        string? capturedBody = null;
        RegisterClient(req =>
        {
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/reject"))
            {
                capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (req.Method == HttpMethod.Post)
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            return Json($"[{DocJson(DocPending, "Pending")}]");
        });
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.IdentityDocs>();
        cut.WaitForAssertion(() => cut.Find($"[data-testid='reject-{DocPending}']"), TimeSpan.FromSeconds(5));

        cut.Find($"[data-testid='reject-{DocPending}']").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid='reject-reason']"), TimeSpan.FromSeconds(5));

        // Không nhập lý do → không gửi request, hiện cảnh báo
        cut.Find("[data-testid='reject-confirm']").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("nhập lý do"), TimeSpan.FromSeconds(5));
        capturedBody.Should().BeNull();

        // Nhập lý do → POST với reason
        cut.Find("[data-testid='reject-reason']").Change("Ảnh mờ, không đọc được số CCCD");
        cut.Find("[data-testid='reject-confirm']").Click();
        cut.WaitForAssertion(() =>
        {
            capturedBody.Should().NotBeNull();
            using var doc = System.Text.Json.JsonDocument.Parse(capturedBody!);
            doc.RootElement.GetProperty("reason").GetString().Should().Be("Ảnh mờ, không đọc được số CCCD");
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
