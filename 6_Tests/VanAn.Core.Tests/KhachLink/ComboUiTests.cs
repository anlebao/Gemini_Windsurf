using System.Net;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// BREAKFAST COMBO BC2 (task_bc2 §5.2): bUnit cho KhachLink combo UI.
/// T30 storefront section · T31 ComboStatus · T32 MyCombosSection · T33-T34 ComboBuy.
/// Tất cả call đi qua ComboHttpService → "gateway" client → shoperp/api/* (YARP).
/// </summary>
public class ComboUiTests : TestContext
{
    private static readonly Guid TemplateId = Guid.Parse("aaaaaaaa-0000-4000-8000-aaaaaaaaaaaa");
    private static readonly Guid ComboId = Guid.Parse("cccccccc-0000-4000-8000-cccccccccccc");
    private static readonly Guid OrderId = Guid.Parse("dddddddd-0000-4000-8000-dddddddddddd");
    private static readonly Guid TenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private void RegisterClients(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder))
            { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton(new ComboHttpService(
            httpFactory.Object, NullLogger<ComboHttpService>.Instance));
        Services.AddSingleton(new StoreLegalHttpService(
            httpFactory.Object, NullLogger<StoreLegalHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static bool Is(HttpRequestMessage req, string pathSuffix, string method = "GET")
        => req.Method.ToString() == method && req.RequestUri!.AbsolutePath.EndsWith(pathSuffix);

    private static string TemplateJson(bool available = true) =>
        $$"""{"id":"{{TemplateId}}","name":"Combo sáng 5","productName":"Bánh mì pate","productId":"11111111-1111-1111-1111-111111111111","tenantId":"{{TenantId}}","totalUnits":5,"price":100000,"maxSales":50,"soldCount":3,"expiryDays":30,"available":{{available.ToString().ToLower()}},"soldOut":{{(!available).ToString().ToLower()}}}""";

    private static string StatusJson(string status = "active", bool shopOpen = true, int remaining = 4) =>
        $$"""{"comboId":"{{ComboId}}","templateName":"Combo sáng 5","productName":"Bánh mì pate","totalUnits":5,"unitsRemaining":{{remaining}},"paidPrice":100000,"status":"{{status}}","expiresAt":"2027-01-15T00:00:00Z","purchasedAt":"2026-12-15T00:00:00Z","shopOpen":{{shopOpen.ToString().ToLower()}},"statusUrl":"https://shop.example/combo/code123","recentRedemptions":[{"redeemedAt":"2026-12-20T08:00:00Z","units":1,"reversed":false}]}""";

    // ==================== T30: storefront section ====================

    [Fact(DisplayName = "T30: storefront combo section ẩn khi không có template còn lượt")]
    public void T30_Section_Hidden_When_Empty()
    {
        RegisterClients(req => Is(req, "api/public/combo-templates") ? Json("[]")
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        var cut = RenderComponent<StoreComboSection>();
        cut.WaitForAssertion(() => cut.Markup.Trim().Should().BeEmpty(), TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T30: storefront combo section hiển thị card khi có template")]
    public void T30_Section_Shown_When_Templates()
    {
        RegisterClients(req => Is(req, "api/public/combo-templates") ? Json($"[{TemplateJson()}]")
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        var cut = RenderComponent<StoreComboSection>();
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("store-combo-section");
            cut.Markup.Should().Contain("Combo sáng 5");
            cut.Markup.Should().Contain($"/combo-buy/{TemplateId}");
        }, TimeSpan.FromSeconds(5));
    }

    // ==================== T31: /combo/{accessCode} status page ====================

    [Fact(DisplayName = "T31: ComboStatus render số dư + hạn + Quán đang mở")]
    public void T31_Status_Renders_Balance_Expiry_Open()
    {
        RegisterClients(req => Is(req, "api/public/combos/code123") ? Json(StatusJson())
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo("/combo/code123");

        var cut = RenderComponent<ComboStatus>(p => p.Add(c => c.AccessCode, "code123"));
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("combo-status-balance");
            cut.Markup.Should().Contain("4");  // còn 4/5 suất
            cut.Markup.Should().Contain("Đang mở");
            cut.Markup.Should().Contain("15/01/2027"); // hạn dùng
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T31: thẻ khóa → thông báo rõ 'Thẻ đã khóa — liên hệ quán'")]
    public void T31_Locked_Card_Shows_Notice()
    {
        RegisterClients(req => Is(req, "api/public/combos/code123") ? Json(StatusJson(status: "locked"))
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo("/combo/code123");

        var cut = RenderComponent<ComboStatus>(p => p.Add(c => c.AccessCode, "code123"));
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("combo-status-locked");
            cut.Markup.Should().Contain("khóa");
            cut.Markup.Should().Contain("liên hệ quán");
        }, TimeSpan.FromSeconds(5));
    }

    // ==================== T32: MyCombosSection ====================

    [Fact(DisplayName = "T32: không customer_token → section không render")]
    public void T32_No_Token_No_Render()
    {
        RegisterClients(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult((string?)null);
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_logged_out").SetResult((string?)null);

        var cut = RenderComponent<MyCombosSection>();
        cut.WaitForAssertion(() => cut.Markup.Trim().Should().BeEmpty(), TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T32: có customer_token → list combo của khách")]
    public void T32_Token_Renders_List()
    {
        var myCombos = """[{"comboId":"cccccccc-0000-4000-8000-cccccccccccc","accessCode":"code123","statusUrl":"https://shop.example/combo/code123","templateName":"Combo sáng 5","productName":"Bánh mì","totalUnits":5,"unitsRemaining":2,"status":"active","expiresAt":"2027-01-15T00:00:00Z","purchasedAt":"2026-12-15T00:00:00Z"}]""";
        RegisterClients(req => Is(req, "api/customer/combos") ? Json(myCombos)
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult("tok-abc");
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_logged_out").SetResult((string?)null);

        var cut = RenderComponent<MyCombosSection>();
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("my-combos-section");
            cut.Markup.Should().Contain("Combo sáng 5");
            cut.Markup.Should().Contain("2"); // còn 2 suất
        }, TimeSpan.FromSeconds(5));
    }

    // ==================== T33: /combo-buy/{templateId} ====================

    [Fact(DisplayName = "T33: template inactive/404 → 'Hết combo'")]
    public void T33_SoldOut_Or_Inactive_Shows_Het_Combo()
    {
        RegisterClients(req => Is(req, $"api/public/combo-templates/{TemplateId}")
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo($"/combo-buy/{TemplateId}");

        var cut = RenderComponent<ComboBuy>(p => p.Add(c => c.TemplateId, TemplateId));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Hết combo"), TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T33: ?ref= → vananAppInstall.saveReferralCode được gọi")]
    public void T33_Ref_Param_Saves_Referral_Code()
    {
        RegisterClients(req => Is(req, $"api/public/combo-templates/{TemplateId}") ? Json(TemplateJson())
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        Services.GetRequiredService<FakeNavigationManager>()
            .NavigateTo($"/combo-buy/{TemplateId}?ref=SALESPROMO1");

        var cut = RenderComponent<ComboBuy>(p => p.Add(c => c.TemplateId, TemplateId));
        cut.WaitForAssertion(() =>
            JSInterop.Invocations["vananAppInstall.saveReferralCode"].Should().NotBeEmpty(),
            TimeSpan.FromSeconds(5));
        var call = JSInterop.Invocations["vananAppInstall.saveReferralCode"].Last();
        call.Arguments.Should().Contain("SALESPROMO1");
    }

    // ==================== T34: màn success ====================

    [Fact(DisplayName = "T34: success screen — QR encode /combo/{accessCode} + nút tải ảnh")]
    public void T34_Success_Shows_Qr_And_Download()
    {
        const string statusUrl = "https://shop.example/combo/code123";
        RegisterClients(req =>
        {
            if (Is(req, $"api/public/combo-templates/{TemplateId}")) return Json(TemplateJson());
            if (Is(req, "api/public/orders/checkout", "POST"))
                return Json($$"""{"orders":[{"orderId":"{{OrderId}}","tenantId":"{{TenantId}}","tenantName":"Quán","amount":100000,"subTotal":100000,"totalVatAmount":0}],"successCount":1,"failureCount":0,"errors":[]}""");
            if (Is(req, "api/combo-purchases", "POST"))
                return Json($$"""{"comboId":"{{ComboId}}","accessCode":"code123","statusUrl":"{{statusUrl}}","status":"Pending","existing":false}""");
            if (Is(req, "api/v1/vietqr/generate", "POST"))
                return Json("""{"qrImageUrl":"data:image/png;base64,VQR","paymentUrl":"","amount":100000,"orderId":"x"}""");
            if (Is(req, "api/webhooks/payment", "POST")) return Json("{}");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        JSInterop.Setup<string?>("localStorage.getItem", _ => true).SetResult((string?)null);
        JSInterop.Setup<string?>("vananQrWallet.generateQrDataUrl", _ => true)
            .SetResult("data:image/png;base64,CARDQR");
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo($"/combo-buy/{TemplateId}");

        var cut = RenderComponent<ComboBuy>(p => p.Add(c => c.TemplateId, TemplateId));
        cut.WaitForAssertion(() => cut.Find("[data-testid='combo-buy-submit']"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='combo-buy-name']").Input("Anh Test");
        cut.Find("[data-testid='combo-buy-phone']").Input("0901234567");
        cut.Find("[data-testid='combo-buy-submit']").Click();

        // QR thanh toán hiện → xác nhận → success screen
        cut.WaitForAssertion(() => cut.Find("[data-testid='btn-confirm-payment']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='btn-confirm-payment']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("combo-success");
            cut.FindAll("[data-testid='combo-download']").Should().HaveCount(1, "nút tải ảnh thẻ");
            var qrImg = cut.Find("[data-testid='combo-success-qr']");
            qrImg.GetAttribute("src").Should().Contain("data:image/png;base64,CARDQR");
        }, TimeSpan.FromSeconds(5));

        // QR encode đúng status URL /combo/{accessCode}
        JSInterop.Invocations["vananQrWallet.generateQrDataUrl"].Should().NotBeEmpty();
        JSInterop.Invocations["vananQrWallet.generateQrDataUrl"]
            .SelectMany(i => i.Arguments).Should().Contain(statusUrl);
    }

    // ==================== BCT K4: combo-buy consent gate ====================

    private static string DisclosureJson =>
        $$"""{"legalName":"Quán Vạn An","sellerType":"ca-nhan","representativeName":"Nguyễn Văn A","launchDate":"01/12/2026","pageKeys":["terms"]}""";

    [Fact(DisplayName = "BCT K4: tenant có legal profile → combo-buy hiện checkbox + nút khoá tới khi tick")]
    public void ComboBuy_LocksSubmit_UntilConsentChecked_WhenTenantHasLegalProfile()
    {
        RegisterClients(req =>
        {
            if (Is(req, $"api/public/combo-templates/{TemplateId}")) return Json(TemplateJson());
            if (Is(req, $"api/tenants/{TenantId}/legal-disclosure")) return Json(DisclosureJson);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo($"/combo-buy/{TemplateId}");

        var cut = RenderComponent<ComboBuy>(p => p.Add(c => c.TemplateId, TemplateId));

        cut.WaitForAssertion(() =>
        {
            var checkbox = cut.Find("[data-testid='combo-buy-legal-consent-checkbox']");
            checkbox.HasAttribute("checked").Should().BeFalse();
            cut.Find("[data-testid='combo-buy-legal-terms-link']")
                .GetAttribute("href").Should().Be($"/store/by-id/{TenantId}/legal/terms");
            cut.Find("[data-testid='combo-buy-submit']").HasAttribute("disabled")
                .Should().BeTrue("nút mua phải khoá khi chưa đồng ý điều khoản");
        }, TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='combo-buy-legal-consent-checkbox']").Change(true);

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='combo-buy-submit']").HasAttribute("disabled")
                .Should().BeFalse("nút mua mở khoá sau khi tick đồng ý"),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "BCT K4: tenant KHÔNG có legal profile (404) → không checkbox, nút không khoá")]
    public void ComboBuy_NoConsent_WhenTenantHasNoLegalProfile()
    {
        RegisterClients(req =>
        {
            if (Is(req, $"api/public/combo-templates/{TemplateId}")) return Json(TemplateJson());
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo($"/combo-buy/{TemplateId}");

        var cut = RenderComponent<ComboBuy>(p => p.Add(c => c.TemplateId, TemplateId));

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='combo-buy-legal-consent']").Should().BeEmpty();
            cut.Find("[data-testid='combo-buy-submit']").HasAttribute("disabled").Should().BeFalse();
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
