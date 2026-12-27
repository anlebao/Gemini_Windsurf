using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using VanAn.KhachLink.Components;
using VanAn.Shared.Services;

namespace VanAn.ShopERP.Tests.Components.Takeaway;

/// <summary>
/// W1 TDD — render Store.razor (page) flag ON qua bUnit — repro placeholder-tag bug.
/// Fake IHttpClientFactory trả JSON theo route (giống prod An Tâm).
/// </summary>
public class StorePageTakeawayRenderTests : TestContext
{
    private readonly FakeHttpMessageHandler _handler = new();

    public StorePageTakeawayRenderTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IJSRuntime>(JSInterop.JSRuntime);
        Services.AddSingleton(new CartService(JSInterop.JSRuntime));
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton<IHttpClientFactory>(new FakeFactory(_handler));

        // KhachLink injected services của Store.razor — fake qua IHttpClientFactory
        Services.AddSingleton(sp => new TenantProfileHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<TenantProfileHttpService>>()));
        Services.AddSingleton(sp => new StoreLegalHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<StoreLegalHttpService>>()));
        Services.AddSingleton(sp => new ShopConfigHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ShopConfigHttpService>>()));
        Services.AddSingleton(sp => new ProductHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ProductHttpService>>()));
        Services.AddSingleton(sp => new CatalogHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<CatalogHttpService>>()));
        Services.AddSingleton<ISocialCampaignService>(sp => new SocialCampaignHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<SocialCampaignHttpService>>()));
        Services.AddSingleton(sp => new CommunityHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<CommunityHttpService>>()));
        Services.AddSingleton(sp => new BookingPublicHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<BookingPublicHttpService>>()));
        Services.AddSingleton(sp => new MeteringCheckHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<MeteringCheckHttpService>>()));
        Services.AddSingleton(sp => new PublicTopupHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<PublicTopupHttpService>>()));
        Services.AddSingleton(sp => new LivestreamHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<LivestreamHttpService>>()));
        // T2 fix 2026-12-25: PriorityGeofenceBanner @inject trong Store.razor (PR-D e3f9e538 thiếu đăng ký)
        Services.AddSingleton(sp => new PriorityCheckInHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<PriorityCheckInHttpService>>()));
        Services.AddSingleton(sp => new PriorityMembershipHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<PriorityMembershipHttpService>>()));
        Services.AddSingleton(sp => new PriorityExperienceHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<PriorityExperienceHttpService>>()));
        Services.AddSingleton(sp => new ComboHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ComboHttpService>>()));
        Services.AddSingleton(sp => new SecurityHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<SecurityHttpService>>()));
        Services.AddSingleton(sp => new KhachLinkInstanceHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<ILogger<KhachLinkInstanceHttpService>>()));
        Services.AddSingleton(sp => new LastInteractionService(sp.GetRequiredService<IJSRuntime>()));
        Services.AddSingleton(sp => new InstanceContextService(sp.GetRequiredService<KhachLinkInstanceHttpService>()));
        Services.AddSingleton(sp => new FeatureContextService(sp.GetRequiredService<InstanceContextService>(), sp.GetRequiredService<LastInteractionService>()));
        Services.AddSingleton<IRealtimeEndpointProvider>(sp => new NavigationRealtimeEndpointProvider(sp.GetRequiredService<NavigationManager>()));
        Services.AddSingleton<IRealtimeChatClient>(sp => new RealtimeHttpAdapter(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IRealtimeEndpointProvider>(), sp.GetRequiredService<ILogger<RealtimeHttpAdapter>>()));
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();
    }

    private sealed class FakeFactory(FakeHttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler) { BaseAddress = new Uri("https://test.local/") };
    }

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        public string LastUrl = "";
        public bool ForceFlagOff;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUrl = request.RequestUri?.ToString() ?? "";
            return Task.FromResult(Route(request.RequestUri?.AbsolutePath ?? ""));
        }

        public bool ForceNotFound;
        public bool ForceCampaignFlagOn;
        public bool ForceSocialFlagOn;
        public bool ForceVoiceFlagOn;
        public bool ForceSocialLink;

        private static string Bool(bool b) => b ? "true" : "false";

        private HttpResponseMessage Route(string path)
        {
            if (ForceNotFound && path.Contains("by-slug"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            var json = path switch
            {
                var p when p.Contains("by-slug") => """{"id":"e2d91cdf-d3c4-4399-b96e-e772a7a41630","name":"An Tâm","slug":"an-tam","isActive":true,"isPending":false}""",
                var p when p.Contains("feature-settings") => ForceFlagOff
                    ? """{"takeaway_Mode_Enabled":false,"qR_TableNumber_Enabled":true}"""
                    : $$"""{"takeaway_Mode_Enabled":true,"qR_TableNumber_Enabled":true,"campaign_Section_Enabled":{{Bool(ForceCampaignFlagOn)}},"googleMap_Section_Enabled":false,"socialHub_Section_Enabled":{{Bool(ForceSocialFlagOn)}},"vibeShowcase_Section_Enabled":true,"aiChat_Enabled":false,"voice_Call_Enabled":{{Bool(ForceVoiceFlagOn)}}}""",
                var p when p.Contains("customer-identity/me") => """{"customerId":"11111111-1111-1111-1111-111111111111"}""",
                var p when p.Contains("store-info") => ForceSocialLink
                    ? """{"socialLinksFb":"https://facebook.com/antam"}"""
                    : "{}",
                var p when p.Contains("shop-config") || p.Contains("shoperp/api/products") => "[]",
                var p when p.Contains("metering/check") => """{"allowed":true}""",
                var p when p.Contains("combo-templates") => "[]",
                var p when p.Contains("campaigns") => "[]",
                _ => "{}",
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    [Fact(DisplayName = "Multi-storefront: TakeawayStore page flag ON → takeaway header render (không placeholder tag)")]
    public void Takeaway_Store_Page_Renders()
    {
        var cut = RenderComponent<TakeawayStore>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("takeaway-header");
        cut.Markup.Should().NotContain("takeawaystorelayout"); // không được render placeholder tag
    }

    [Fact(DisplayName = "Multi-storefront: Store.razor flag OFF → hero + StoreNav content (so sánh)")]
    public void Store_Page_Default_Renders_Children()
    {
        _handler.ForceFlagOff = true;
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("store-hero");
        // Component con (StoreNav) phải render CONTENT — không phải tag rỗng
        cut.Markup.Should().NotContain("<StoreNav ");
    }

    [Fact(DisplayName = "Multi-storefront: Store.razor flag ON vẫn render classic (takeaway tách page riêng /order)")]
    public void Store_Page_FlagOn_Still_Classic()
    {
        // Flag ON nhưng Store.razor không còn takeaway branch — storefront classic bất biến
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("store-hero");
        cut.Markup.Should().NotContain("takeaway-header");
    }

    [Fact(DisplayName = "RV bug 2026-12-04: slug không tồn tại → not-found card, KHÔNG crash NRE (widgets phải guard _store)")]
    public void Store_NotFound_Renders_Without_Crash()
    {
        _handler.ForceNotFound = true;
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "khong-ton-tai"));

        cut.WaitForState(() => cut.Markup.Contains("Không tìm thấy cửa hàng") || cut.Markup.Contains("store-loading"),
            TimeSpan.FromSeconds(10));
        cut.Markup.Should().Contain("Không tìm thấy cửa hàng");
    }

    // ---------- SF-W3: storefront UI consistency (task_sf_w3_ui_consistency) ----------

    [Fact(DisplayName = "SF3-1: không logo → không render hero-logo-placeholder (vòng mờ như watermark trên banner)")]
    public void Store_NoLogo_HidesPlaceholder()
    {
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("store-hero");
        cut.Markup.Should().NotContain("hero-logo-placeholder");
    }

    [Fact(DisplayName = "SF3-2: campaign flag ON + không campaign → ẩn hẳn section #campaigns (không header rỗng)")]
    public void Store_EmptyCampaigns_HidesSection()
    {
        _handler.ForceCampaignFlagOn = true;
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("store-hero");
        cut.Markup.Should().NotContain("id=\"campaigns\"");
        cut.Markup.Should().NotContain("Khuyến Mãi Nổi Bật");
    }

    [Fact(DisplayName = "SF3-3a: social flag ON + không social link → ẩn hẳn section #social")]
    public void Store_NoSocialLinks_HidesSection()
    {
        _handler.ForceSocialFlagOn = true;
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("store-hero");
        cut.Markup.Should().NotContain("id=\"social\"");
        cut.Markup.Should().NotContain("Kết Nối Mạng Xã Hội");
    }

    [Fact(DisplayName = "SF3-3b: social flag ON + có fb link → #social vẫn render")]
    public void Store_WithSocialLink_ShowsSection()
    {
        _handler.ForceSocialFlagOn = true;
        _handler.ForceSocialLink = true;
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("id=\"social\"");
    }

    [Fact(DisplayName = "SF3-4: footer tiếng Việt — không còn 'All rights reserved'")]
    public void Store_Footer_Vietnamese()
    {
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.Markup.Should().Contain("Đã đăng ký bản quyền");
        cut.Markup.Should().NotContain("All rights reserved");
    }

    [Fact(DisplayName = "SF3-5a: voice flag ON + guest → note '1 lượt gọi miễn phí' hiện")]
    public void Store_GuestFabs_ShowNote()
    {
        _handler.ForceVoiceFlagOn = true;
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.FindAll(".store-call-fabs").Should().HaveCount(1);
        // Element-based assert: markup string chứa cả <style> inline → nhiễu.
        cut.FindAll(".store-call-fabs-note").Should().HaveCount(1);
    }

    [Fact(DisplayName = "SF3-5b: voice flag ON + đã đăng nhập → note miễn phí ẩn")]
    public void Store_LoggedInFabs_HideNote()
    {
        _handler.ForceVoiceFlagOn = true;
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult("tok-abc");
        var cut = RenderComponent<Store>(p => p.Add(x => x.Slug, "an-tam"));

        cut.FindAll(".store-call-fabs").Should().HaveCount(1);
        cut.FindAll(".store-call-fabs-note").Should().BeEmpty();
    }
}