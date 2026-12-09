using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// CE-2.4 (2026-12-30): bUnit cho MyApplicationsContent (tracking hồ sơ gia nhập HTX —
/// status theo lifecycle + resubmit NeedInfo + submit Draft + re-apply Rejected)
/// + MyCoopApplicationsSection (entry-point visibility trên Profile).
/// </summary>
public class MyApplicationsTests : TestContext
{
    private static readonly Guid AppId = Guid.Parse("aaaa1111-0000-4000-8000-aaaaaaaaaaaa");
    private static readonly Guid HtxId = Guid.Parse("bbbb2222-0000-4000-8000-bbbbbbbbbbbb");

    private void RegisterClients(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new MembershipHttpService(
            httpFactory.Object, NullLogger<MembershipHttpService>.Instance));
        Services.AddSingleton(new CooperativeHttpService(
            httpFactory.Object, JSInterop.JSRuntime, NullLogger<CooperativeHttpService>.Instance));
        Services.AddSingleton(new ImageUploadService(
            httpFactory.Object, NullLogger<ImageUploadService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<ITenantService, StubTenantService>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult("tok-test");
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string AppJson(string status, string? needInfoReason = null, string? rejectionReason = null)
    {
        var needInfo = needInfoReason is null ? "null" : $"\"{needInfoReason}\"";
        var rejection = rejectionReason is null ? "null" : $"\"{rejectionReason}\"";
        return
            $$"""[{"id":"{{AppId}}","htxTenantId":"{{HtxId}}","applicantCustomerId":"{{Guid.NewGuid()}}","businessTenantId":null,"membershipType":"OfficialMember","status":"{{status}}","fullName":"Nguyen Van A","phoneNumber":"0901234567","email":null,"region":"Quan 1","expectedRole":"Seller","identityVerificationLevel":"Level1Otp","consentVersion":"v1","charterVersion":"v1","capitalFeeStatus":"None","submittedAt":"2026-12-01T00:00:00Z","reviewedByUserId":null,"reviewedAt":null,"rejectionReason":{{rejection}},"needInfoReason":{{needInfo}},"createdAt":"2026-11-30T00:00:00Z"}]""";
    }

    private const string CooperativesJson =
        """[{"tenantId":"bbbb2222-0000-4000-8000-bbbbbbbbbbbb","name":"HTX Đức Nghĩa","slug":null,"logoUrl":null,"memberCount":2,"khachLinkDomain":null,"aiChatEnabled":false,"voiceCallEnabled":false}]""";

    private static Func<HttpRequestMessage, HttpResponseMessage> Responder(Func<string, HttpMethod, (bool, string?)> appBody)
        => req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("applications/my") && req.Method == HttpMethod.Get)
            {
                var (found, body) = appBody(path, req.Method);
                return found ? Json(body!) : Json("[]");
            }
            if (path.EndsWith("api/cooperatives") || path.EndsWith("/cooperatives"))
                return Json(CooperativesJson);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };

    private static Func<HttpRequestMessage, HttpResponseMessage> StaticResponder(string appListJson)
        => Responder((_, _) => (true, appListJson));

    [Fact(DisplayName = "CE-2.4-BU1: Render list — status vi labels + tên HTX resolve từ cooperatives")]
    public void List_Renders_Status_And_HtxName()
    {
        RegisterClients(StaticResponder(AppJson("Submitted")));
        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("HTX Đức Nghĩa");           // tên HTX từ /api/cooperatives
            cut.Markup.Should().Contain("Đang chờ duyệt");          // status vi
            cut.Markup.Should().Contain("Thành viên chính thức");   // membership type vi
            cut.Markup.Should().Contain("Người bán");               // role vi
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.4-BU2: NeedInfo — hiện lý do + click Nộp lại → POST resubmit + reload")]
    public void NeedInfo_Shows_Reason_And_Resubmit_Posts()
    {
        var status = "NeedInfo";
        var resubmitPosted = false;
        RegisterClients(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("applications/my") && req.Method == HttpMethod.Get)
                return Json(AppJson(status, needInfoReason: "Thiếu ảnh CCCD mặt trước"));
            if (path.EndsWith("/resubmit") && req.Method == HttpMethod.Post)
            {
                resubmitPosted = true;
                status = "Submitted"; // sau resubmit backend chuyển trạng thái
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (path.EndsWith("/cooperatives"))
                return Json(CooperativesJson);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Cần bổ sung");
            cut.Markup.Should().Contain("Thiếu ảnh CCCD mặt trước");
        }, TimeSpan.FromSeconds(5));

        cut.Find("[data-testid^='myapp-resubmit-']").Click();

        cut.WaitForAssertion(() =>
        {
            resubmitPosted.Should().BeTrue("click Nộp lại phải POST resubmit endpoint");
            cut.Markup.Should().Contain("Đang chờ duyệt"); // reload sau resubmit
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.4-BU3: Draft — hiện nút Nộp hồ sơ → POST submit")]
    public void Draft_Submit_Button_Posts()
    {
        var status = "Draft";
        var submitPosted = false;
        RegisterClients(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("applications/my") && req.Method == HttpMethod.Get)
                return Json(AppJson(status));
            if (path.EndsWith("/submit") && req.Method == HttpMethod.Post)
            {
                submitPosted = true;
                status = "Submitted";
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (path.EndsWith("/cooperatives"))
                return Json(CooperativesJson);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Bản nháp"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid^='myapp-submit-']").Click();

        cut.WaitForAssertion(() =>
        {
            submitPosted.Should().BeTrue("click Nộp hồ sơ phải POST submit endpoint");
            cut.Markup.Should().Contain("Đang chờ duyệt");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.4-BU4: Rejected — hiện lý do + nút Đăng ký lại điều hướng đúng HTX")]
    public void Rejected_Shows_Reason_And_Reapply_Link()
    {
        RegisterClients(StaticResponder(AppJson("Rejected", rejectionReason: "Khu vực chưa phục vụ")));
        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Bị từ chối");
            cut.Markup.Should().Contain("Khu vực chưa phục vụ");
        }, TimeSpan.FromSeconds(5));

        cut.Find("[data-testid^='myapp-reapply-']").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .Uri.Should().EndWith($"/membership/register/{HtxId}");
    }

    [Fact(DisplayName = "CE-2.4-BU5: Approved — hiện link quyền lợi thành viên")]
    public void Approved_Shows_Benefits_Link()
    {
        RegisterClients(StaticResponder(AppJson("Approved")));
        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Đã duyệt");
            cut.Find("[data-testid^='myapp-benefits-']").Should().NotBeNull();
        }, TimeSpan.FromSeconds(5));

        cut.Find("[data-testid^='myapp-benefits-']").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .Uri.Should().EndWith("/coop/statement");
    }

    [Fact(DisplayName = "CE-2.4-BU6: Chưa đăng nhập → màn đăng nhập")]
    public void NotLoggedIn_LoginPrompt()
    {
        RegisterClients(StaticResponder("[]"));
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult((string?)null);

        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Đăng nhập để xem hồ sơ"),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.4-BU7: Chưa có hồ sơ → empty state + link khám phá HTX")]
    public void Empty_Shows_Empty_State()
    {
        RegisterClients(StaticResponder("[]"));
        var cut = RenderComponent<MyApplicationsContent>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Bạn chưa có hồ sơ gia nhập nào"),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-2.4-BU8: MyCoopApplicationsSection hiện khi có hồ sơ active")]
    public void Section_Visible_When_Active_Application()
    {
        RegisterClients(StaticResponder(AppJson("Submitted")));
        var cut = RenderComponent<MyCoopApplicationsSection>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Hồ sơ gia nhập HTX");
            cut.Markup.Should().Contain("Đang chờ HTX duyệt");
        }, TimeSpan.FromSeconds(5));

        cut.Find("button").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .Uri.Should().EndWith("/membership/my");
    }

    [Fact(DisplayName = "CE-2.4-BU9: MyCoopApplicationsSection ẩn khi chỉ có hồ sơ Rejected/Approved")]
    public void Section_Hidden_When_No_Active_Application()
    {
        RegisterClients(StaticResponder(AppJson("Rejected", rejectionReason: "test")));
        var cut = RenderComponent<MyCoopApplicationsSection>();

        cut.WaitForAssertion(() => { }, TimeSpan.FromMilliseconds(500));
        cut.Markup.Should().NotContain("Hồ sơ gia nhập HTX");
    }

    private sealed class StubTenantService : ITenantService
    {
        public Guid GetCurrentTenantId() => Guid.NewGuid();
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
