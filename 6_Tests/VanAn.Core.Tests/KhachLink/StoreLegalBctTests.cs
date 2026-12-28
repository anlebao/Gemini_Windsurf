using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.KhachLink.Services.PWA;
using VanAn.Shared.Domain;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// BCT Compliance G3 — bUnit tests for StoreLegalFooter, StoreLegal page, and Checkout consent gate.
/// </summary>
public class StoreLegalBctTests : TestContext
{
    private static readonly Guid SampleTenantId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private sealed class StubTenantService : ITenantService
    {
        public Guid GetCurrentTenantId() => SampleTenantId;
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }

    private sealed class StubElevationState : IPriorityElevationState
    {
        public Task<PriorityElevationInfo> GetStateAsync(
            Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(new PriorityElevationInfo(false, 0, null));
        public void Invalidate() { }
    }

    private sealed class RoutingStubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class FakeHttpFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://gw.test/") };
    }

    private static HttpResponseMessage JsonOk(object payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private static HttpResponseMessage NotFound() => new(HttpStatusCode.NotFound);

    private void RegisterBaseServices(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<bool>("eval", "navigator.onLine").SetResult(true);
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddLogging();
        Services.AddSingleton<ITenantService, StubTenantService>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpFactory(new RoutingStubHandler(responder)));
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped<TenantProfileHttpService>();
        Services.AddScoped<StoreLegalHttpService>();
        Services.AddScoped<CartService>();
        Services.AddScoped<CheckoutFlowState>();
        Services.AddScoped<LastInteractionService>();
        Services.AddScoped<PWAService>();
        Services.AddScoped<ShopConfigHttpService>();
        Services.AddScoped<ShopFeatureSettingsHttpService>();
        Services.AddScoped<KhachLinkInstanceHttpService>();
        Services.AddScoped<CommunityHttpService>();
        Services.AddScoped<SocialAuthHttpService>();
        Services.AddScoped<IPriorityElevationState>(_ => new StubElevationState());
    }

    private static readonly string[] AllCanonicalKeys =
        ["privacy", "complaint", "price", "payment", "conditions", "delivery",
         "returnService", "warranty", "support", "terms", "rights", "about"];

    private static object SampleDisclosure(
        string sellerType = "ca-nhan",
        string? moitPublicUrl = null,
        string? moitBadgeHtml = null,
        string[]? pageKeys = null) => new
        {
            legalName = "Cửa hàng Vạn An",
            sellerType,
            representativeName = "Nguyễn Văn A",
            representativeTitle = "Chủ hộ kinh doanh",
            taxCode = "0123456789",
            address = "123 Lê Lợi, TP Vinh, Nghệ An",
            contactPhone = "0912345678",
            contactEmail = "lienhe@vanan.vn",
            workingHours = "08:00 - 21:00 hàng ngày",
            launchDate = "15/06/2026",
            moitPublicUrl,
            moitBadgeHtml,
            pageKeys = pageKeys ?? AllCanonicalKeys
        };

    // ── StoreLegalFooter ──────────────────────────────────────────────────────

    [Fact(DisplayName = "Footer: disclosure 200 (ca-nhan) → render đủ thông tin pháp lý + 12 link chính sách canonical, không badge")]
    public void StoreLegalFooter_RendersDisclosure_When200_CaNhan()
    {
        RegisterBaseServices(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/legal-disclosure", StringComparison.OrdinalIgnoreCase)
                ? JsonOk(SampleDisclosure(sellerType: "ca-nhan"))
                : NotFound());

        var cut = RenderComponent<StoreLegalFooter>(p => p
            .Add(x => x.TenantId, SampleTenantId)
            .Add(x => x.Slug, "van-an"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='store-legal-footer']").Should().NotBeNull();
            cut.Markup.Should().Contain("Cửa hàng Vạn An");
            cut.Find("[data-testid='legal-seller-type']").TextContent.Should().Contain("Cá nhân kinh doanh");
            cut.Find("[data-testid='legal-tax-code']").TextContent.Should().Contain("0123456789");
            cut.Find("[data-testid='legal-address']").TextContent.Should().Contain("123 Lê Lợi, TP Vinh, Nghệ An");
            cut.Find("[data-testid='legal-phone']").TextContent.Should().Contain("0912345678");
            cut.Find("[data-testid='legal-email']").TextContent.Should().Contain("lienhe@vanan.vn");
            cut.Find("[data-testid='legal-working-hours']").TextContent.Should().Contain("08:00 - 21:00 hàng ngày");
            cut.Find("[data-testid='legal-launch-date']").TextContent.Should().Contain("Ngày chính thức hoạt động: 15/06/2026");

            foreach (var key in AllCanonicalKeys)
            {
                var link = cut.Find($"[data-testid='legal-link-{key}']");
                link.GetAttribute("href").Should().Be($"/store/van-an/legal/{key}");
            }

            cut.FindAll("[data-testid='legal-moit-badge']").Should().BeEmpty();
        });
    }

    [Fact(DisplayName = "Footer: sellerType doanh-nghiep → hiển thị 'Doanh nghiệp'")]
    public void StoreLegalFooter_RendersSellerTypeDoanhNghiep()
    {
        RegisterBaseServices(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/legal-disclosure", StringComparison.OrdinalIgnoreCase)
                ? JsonOk(SampleDisclosure(sellerType: "doanh-nghiep"))
                : NotFound());

        var cut = RenderComponent<StoreLegalFooter>(p => p
            .Add(x => x.TenantId, SampleTenantId)
            .Add(x => x.Slug, "van-an"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='legal-seller-type']").TextContent.Should().Contain("Doanh nghiệp"));
    }

    [Fact(DisplayName = "Footer: disclosure 404 → không render gì (markup rỗng)")]
    public void StoreLegalFooter_RendersNothing_When404()
    {
        RegisterBaseServices(_ => NotFound());

        var cut = RenderComponent<StoreLegalFooter>(p => p
            .Add(x => x.TenantId, SampleTenantId)
            .Add(x => x.Slug, "van-an"));

        cut.FindAll("[data-testid='store-legal-footer']").Should().BeEmpty();
        cut.Markup.Trim().Should().BeEmpty();
    }

    [Fact(DisplayName = "Footer: chỉ link tới trang đã published (PageKeys subset), nav ẩn khi không có trang")]
    public void StoreLegalFooter_RendersOnlyPublishedPageLinks()
    {
        RegisterBaseServices(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/legal-disclosure", StringComparison.OrdinalIgnoreCase)
                ? JsonOk(SampleDisclosure(pageKeys: ["privacy", "terms"]))
                : NotFound());

        var cut = RenderComponent<StoreLegalFooter>(p => p
            .Add(x => x.TenantId, SampleTenantId)
            .Add(x => x.Slug, "van-an"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='legal-link-privacy']").Should().NotBeNull();
            cut.Find("[data-testid='legal-link-terms']").Should().NotBeNull();
            cut.FindAll("[data-testid='legal-link-conditions']").Should().BeEmpty();
            cut.FindAll("[data-testid='legal-link-about']").Should().BeEmpty();
        });
    }

    [Fact(DisplayName = "Footer: PageKeys rỗng → không render block link chính sách")]
    public void StoreLegalFooter_HidesPolicyNav_WhenNoPublishedPages()
    {
        RegisterBaseServices(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/legal-disclosure", StringComparison.OrdinalIgnoreCase)
                ? JsonOk(SampleDisclosure(pageKeys: []))
                : NotFound());

        var cut = RenderComponent<StoreLegalFooter>(p => p
            .Add(x => x.TenantId, SampleTenantId)
            .Add(x => x.Slug, "van-an"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='store-legal-footer']").Should().NotBeNull();
            cut.FindAll("[data-testid='legal-policy-links']").Should().BeEmpty();
        });
    }

    [Fact(DisplayName = "Footer: Confirmed (có moitBadgeHtml + moitPublicUrl) → render MarkupString badge + link ngoài")]
    public void StoreLegalFooter_RendersMoitBadge_OnlyWhenConfirmed()
    {
        const string badgeHtml = "<img src=\"https://online.gov.vn/badge.png\" alt=\"Đã thông báo Bộ Công Thương\" />";
        const string publicUrl = "http://online.gov.vn/Home/WebDetails/99999";

        RegisterBaseServices(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/legal-disclosure", StringComparison.OrdinalIgnoreCase)
                ? JsonOk(SampleDisclosure(moitPublicUrl: publicUrl, moitBadgeHtml: badgeHtml))
                : NotFound());

        var cut = RenderComponent<StoreLegalFooter>(p => p
            .Add(x => x.TenantId, SampleTenantId)
            .Add(x => x.Slug, "van-an"));

        cut.WaitForAssertion(() =>
        {
            var badge = cut.Find("[data-testid='legal-moit-badge']");
            badge.InnerHtml.Should().Contain("https://online.gov.vn/badge.png");
            var link = cut.Find("[data-testid='legal-moit-badge-link']");
            link.GetAttribute("href").Should().Be(publicUrl);
            link.GetAttribute("target").Should().Be("_blank");
        });
    }

    // ── StoreLegal page ───────────────────────────────────────────────────────

    [Fact(DisplayName = "StoreLegal: slug + key 200 → render renderedHtml bằng MarkupString")]
    public void StoreLegal_RendersRawHtml_When200()
    {
        RegisterBaseServices(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains("/api/tenants/by-slug/van-an", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new { id = SampleTenantId, name = "Cửa hàng Vạn An", slug = "van-an", isActive = true });
            if (path.Contains($"/api/tenants/{SampleTenantId}/legal-pages/privacy", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new { renderedHtml = "<h1>Chính sách bảo mật</h1><p>Cam kết bảo vệ dữ liệu khách hàng.</p>" });
            return NotFound();
        });

        var cut = RenderComponent<StoreLegal>(p => p
            .Add(x => x.Slug, "van-an")
            .Add(x => x.Key, "privacy"));

        cut.WaitForAssertion(() =>
        {
            var content = cut.Find("[data-testid='store-legal-content']");
            content.QuerySelector("h1")!.TextContent.Should().Be("Chính sách bảo mật");
            content.TextContent.Should().Contain("Cam kết bảo vệ dữ liệu khách hàng.");
        });
    }

    [Fact(DisplayName = "StoreLegal: legal-pages/{key} trả 404 → hiển thị not-found card, không crash")]
    public void StoreLegal_RendersNotFoundCard_WhenPage404()
    {
        RegisterBaseServices(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains("/api/tenants/by-slug/van-an", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new { id = SampleTenantId, name = "Cửa hàng Vạn An", slug = "van-an", isActive = true });
            return NotFound();
        });

        var cut = RenderComponent<StoreLegal>(p => p
            .Add(x => x.Slug, "van-an")
            .Add(x => x.Key, "unknown-key"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='store-legal-not-found']").TextContent.Should().Contain("Không tìm thấy trang chính sách");
            cut.FindAll("[data-testid='store-legal-content']").Should().BeEmpty();
        });
    }

    [Fact(DisplayName = "StoreLegal: slug không tồn tại (404) → hiển thị not-found card, không crash")]
    public void StoreLegal_RendersNotFoundCard_WhenSlug404()
    {
        RegisterBaseServices(_ => NotFound());

        var cut = RenderComponent<StoreLegal>(p => p
            .Add(x => x.Slug, "khong-ton-tai")
            .Add(x => x.Key, "privacy"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='store-legal-not-found']").Should().NotBeNull());
    }

    // ── Checkout legal consent gate ───────────────────────────────────────────

    private async Task SeedCartAsync(Guid tenantId)
    {
        var cart = Services.GetRequiredService<CartService>();
        await cart.AddItemAsync(new CartItem
        {
            Id = Guid.NewGuid(),
            ProductId = Guid.NewGuid(),
            ProductName = "Cà phê sữa",
            Description = "",
            Quantity = 1,
            UnitPrice = 25000m,
            TenantId = tenantId,
            TenantName = "Cửa hàng Vạn An"
        });
    }

    [Fact(DisplayName = "Checkout: tenant có legal profile (200) → checkbox default unchecked, link /store/{slug}/legal/terms tab mới, nút đặt hàng khoá tới khi tick")]
    public async Task Checkout_ShowsConsentCheckbox_AndLocksPlaceOrderUntilChecked_WhenTenantHasLegalProfile()
    {
        RegisterBaseServices(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains($"/api/tenants/{SampleTenantId}/legal-disclosure", StringComparison.OrdinalIgnoreCase))
                return JsonOk(SampleDisclosure());
            if (path.Contains($"/api/tenants/{SampleTenantId}/store-info", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new { id = SampleTenantId, name = "Cửa hàng Vạn An", slug = "van-an", isActive = true });
            return JsonOk(new { });
        });

        await SeedCartAsync(SampleTenantId);
        var cut = RenderComponent<Checkout>();

        cut.WaitForAssertion(() =>
        {
            var consent = cut.Find("[data-testid='checkout-legal-consent']");
            consent.TextContent.Should().Contain("Tôi đồng ý với");
            consent.TextContent.Should().Contain("điều khoản và chính sách của cửa hàng");

            var checkbox = cut.Find("[data-testid='checkout-legal-consent-checkbox']");
            checkbox.HasAttribute("checked").Should().BeFalse();

            var termsLink = cut.Find("[data-testid='checkout-legal-terms-link']");
            termsLink.GetAttribute("href").Should().Be("/store/van-an/legal/terms");
            termsLink.GetAttribute("target").Should().Be("_blank");

            var submitBtn = cut.Find("[data-testid='checkout-btn-place-order']");
            submitBtn.HasAttribute("disabled").Should().BeTrue("nút đặt hàng phải khoá khi chưa tick đồng ý");
        });

        cut.Find("[data-testid='checkout-legal-consent-checkbox']").Change(true);

        cut.WaitForAssertion(() =>
        {
            var submitBtn = cut.Find("[data-testid='checkout-btn-place-order']");
            submitBtn.HasAttribute("disabled").Should().BeFalse("nút đặt hàng mở khoá sau khi tick đồng ý");
        });
    }

    [Fact(DisplayName = "Checkout: giỏ nhiều cửa hàng cùng có legal profile → yêu cầu tick đồng ý từng cửa hàng")]
    public async Task Checkout_RequiresConsentForEveryStoreWithLegalProfile_InMultiStoreCart()
    {
        var secondTenantId = Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff");
        RegisterBaseServices(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains($"/api/tenants/{SampleTenantId}/legal-disclosure", StringComparison.OrdinalIgnoreCase))
                return JsonOk(SampleDisclosure());
            if (path.Contains($"/api/tenants/{secondTenantId}/legal-disclosure", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new
                {
                    legalName = "Trà sữa An Tâm",
                    sellerType = "ca-nhan",
                    representativeName = "Trần Thị B",
                    launchDate = "01/07/2026"
                });
            if (path.Contains($"/api/tenants/{SampleTenantId}/store-info", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new { id = SampleTenantId, name = "Cửa hàng Vạn An", slug = "van-an", isActive = true });
            if (path.Contains($"/api/tenants/{secondTenantId}/store-info", StringComparison.OrdinalIgnoreCase))
                return JsonOk(new { id = secondTenantId, name = "Trà sữa An Tâm", slug = "an-tam", isActive = true });
            return JsonOk(new { });
        });

        await SeedCartAsync(SampleTenantId);
        await SeedCartAsync(secondTenantId);
        var cut = RenderComponent<Checkout>();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='checkout-legal-terms-link']").GetAttribute("href").Should().Be("/store/van-an/legal/terms");
            cut.Find("[data-testid='checkout-legal-terms-link-1']").GetAttribute("href").Should().Be("/store/an-tam/legal/terms");
            cut.Find("[data-testid='checkout-btn-place-order']").HasAttribute("disabled").Should().BeTrue();
        });

        // Tick only store 1 → still locked
        cut.Find("[data-testid='checkout-legal-consent-checkbox']").Change(true);
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='checkout-btn-place-order']").HasAttribute("disabled").Should().BeTrue());

        // Tick store 2 → unlocked
        cut.Find("[data-testid='checkout-legal-consent-checkbox-1']").Change(true);
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='checkout-btn-place-order']").HasAttribute("disabled").Should().BeFalse());
    }

    [Fact(DisplayName = "Checkout: tenant KHÔNG có legal profile (404) → không hiện checkbox, nút đặt hàng không bị khoá")]
    public async Task Checkout_HidesConsentCheckbox_AndKeepsPlaceOrderEnabled_WhenTenantHasNoLegalProfile()
    {
        RegisterBaseServices(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains("/legal-disclosure", StringComparison.OrdinalIgnoreCase))
                return NotFound();
            return JsonOk(new { });
        });

        await SeedCartAsync(SampleTenantId);
        var cut = RenderComponent<Checkout>();

        cut.WaitForAssertion(() =>
        {
            var submitBtn = cut.Find("[data-testid='checkout-btn-place-order']");
            submitBtn.HasAttribute("disabled").Should().BeFalse();
            cut.FindAll("[data-testid='checkout-legal-consent']").Should().BeEmpty();
        });
    }
}
