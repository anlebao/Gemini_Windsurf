using System.Net;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Bunit.TestDoubles;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.KhachLink.Services.PWA;
using VanAn.Shared.Services;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;

namespace VanAn.ShopERP.Tests.Components.KhachLink;

/// <summary>
/// QR ENTRY FIX (2026-12-12, user report — 2 lỗi):
///  1) /scan không hiểu URL-type QR (combo-buy /combo /store...) → "Mã QR không hợp lệ".
///     Fix: URL có path thuộc route KhachLink đã biết → navigate path trên instance hiện tại.
///  2) Home "Quét QR ngay" chỉ hiện với new user → returning user mất entry point.
///     Fix: chip Quét QR luôn hiện trong search card (gated NavFlags.ShowScan).
/// Pattern fake-HTTP giống StorePageTakeawayRenderTests.
/// </summary>
public class QrScanEntryTests : TestContext
{
    private readonly FakeHttpMessageHandler _handler = new();

    public QrScanEntryTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IJSRuntime>(JSInterop.JSRuntime);
        Services.AddSingleton(new CartService(JSInterop.JSRuntime));
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton<IHttpClientFactory>(new FakeFactory(_handler));

        Services.AddSingleton(sp => new TenantProfileHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<TenantProfileHttpService>>()));
        Services.AddSingleton(sp => new ShopConfigHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ShopConfigHttpService>>()));
        Services.AddSingleton(sp => new ProductHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ProductHttpService>>()));
        Services.AddSingleton(sp => new CatalogHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<CatalogHttpService>>()));
        Services.AddSingleton<ISocialCampaignService>(sp => new SocialCampaignHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<SocialCampaignHttpService>>()));
        Services.AddSingleton(sp => new CommunityHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<CommunityHttpService>>()));
        Services.AddSingleton(sp => new BookingPublicHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<BookingPublicHttpService>>()));
        Services.AddSingleton(sp => new MeteringCheckHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<MeteringCheckHttpService>>()));
        Services.AddSingleton(sp => new PublicTopupHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<PublicTopupHttpService>>()));
        Services.AddSingleton(sp => new LivestreamHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<LivestreamHttpService>>()));
        Services.AddSingleton(sp => new SecurityHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<SecurityHttpService>>()));
        Services.AddSingleton(sp => new ComboHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ComboHttpService>>()));
        Services.AddSingleton(sp => new KhachLinkInstanceHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<ILogger<KhachLinkInstanceHttpService>>()));
        Services.AddSingleton(sp => new LastInteractionService(sp.GetRequiredService<IJSRuntime>()));
        Services.AddSingleton(sp => new InstanceContextService(sp.GetRequiredService<KhachLinkInstanceHttpService>()));
        Services.AddSingleton(sp => new FeatureContextService(sp.GetRequiredService<InstanceContextService>(), sp.GetRequiredService<LastInteractionService>()));
        Services.AddSingleton(sp => new RecentlyViewedService(sp.GetRequiredService<IJSRuntime>()));
        Services.AddSingleton(sp => new ShopFeatureSettingsHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ShopFeatureSettingsHttpService>>()));
        Services.AddSingleton(sp => new KhachLinkHomeSettingsHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<KhachLinkHomeSettingsHttpService>>()));
        Services.AddSingleton(sp => new ConciergeHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<ConciergeHttpService>>()));
        Services.AddSingleton<VanAn.UI.Platform.Components.Ai.IAiChatClient>(sp => sp.GetRequiredService<ConciergeHttpService>());
        Services.AddSingleton(sp => new PWAService(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<NavigationManager>(), sp.GetRequiredService<ILogger<PWAService>>()));
        Services.AddSingleton<ITenantService, TenantService>();
        this.AddTestAuthorization();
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            var json = path switch
            {
                var p when p.Contains("combo-templates") => "[]",
                var p when p.Contains("campaigns") => "[]",
                var p when p.Contains("metering/check") => """{"allowed":true}""",
                _ => "{}",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    /// <summary>Feed QR text vào scanner như camera detect.</summary>
    private static async Task DetectAsync(IRenderedComponent<Scan> cut, string qrText)
    {
        var scanner = cut.FindComponent<QRScanner>();
        await cut.InvokeAsync(() => scanner.Instance.OnQRCodeDetected.InvokeAsync(qrText));
    }

    // ---------- Issue 1: URL-type QR phải route về instance hiện tại ----------

    [Fact(DisplayName = "QR-FIX-1a: quét /combo-buy/{id} URL (domain khác) → navigate combo-buy trên instance hiện tại")]
    public async Task Scan_ComboBuyUrl_NavigatesLocal()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = RenderComponent<Scan>();
        var id = "5aa8f716-74bc-4243-a05c-3a4a16e0e671";

        await DetectAsync(cut, $"https://shopai.timlathay.com/combo-buy/{id}");

        nav.Uri.Should().EndWith($"/combo-buy/{id}",
            "URL QR phải route về path trên instance hiện tại — không phải báo 'không hợp lệ'");
        nav.Uri.Should().StartWith("http://localhost/", "phải ở lại instance hiện tại, không nhảy sang shopai");
    }

    [Fact(DisplayName = "QR-FIX-1b: quét /combo/{code} URL → navigate combo status trên instance hiện tại")]
    public async Task Scan_ComboStatusUrl_NavigatesLocal()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = RenderComponent<Scan>();

        await DetectAsync(cut, "https://shopai.timlathay.com/combo/ABC-123-XYZ");

        nav.Uri.Should().EndWith("/combo/ABC-123-XYZ");
    }

    [Fact(DisplayName = "QR-FIX-1c: quét /store/{slug} URL → navigate store trên instance hiện tại")]
    public async Task Scan_StoreUrl_NavigatesLocal()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = RenderComponent<Scan>();

        await DetectAsync(cut, "https://diemthuong2.khachvip.online/store/take-away?mode=dinein&table=5");

        nav.Uri.Should().EndWith("/store/take-away?mode=dinein&table=5",
            "query string phải được giữ nguyên");
    }

    [Fact(DisplayName = "QR-FIX-1d: URL ngoài whitelist → vẫn báo lỗi, không navigate")]
    public async Task Scan_UnknownUrl_ShowsError()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = RenderComponent<Scan>();

        await DetectAsync(cut, "https://evil.example.com/phish");

        nav.Uri.Should().Be("http://localhost/",
            "không được navigate sang URL lạ — Uri giữ nguyên (bUnit render không đổi Uri sang /scan)");
        cut.Markup.Should().Contain("không hợp lệ");
    }

    // ---------- Issue 2: entry Quét QR trên Home luôn hiện cho returning user ----------

    [Fact(DisplayName = "QR-FIX-2a: Home render scan entry point cho returning user (không chỉ new-user hero)")]
    public void Home_AlwaysShows_ScanEntry()
    {
        var cut = RenderComponent<Home>();

        cut.FindAll("[data-testid='home-scan-cta']").Should().HaveCount(1,
            "chip Quét QR trong search card phải luôn hiện — không phụ thuộc _lastTenantId");
    }

    [Fact(DisplayName = "QR-FIX-2b: NavFlags.ShowScan=false → scan entry ẩn")]
    public void Home_ShowScanOff_HidesEntry()
    {
        var flags = new KhachLinkNavFlagsDto { ShowScan = false };
        var cut = Render(builder =>
        {
            builder.OpenComponent<CascadingValue<KhachLinkNavFlagsDto>>(0);
            builder.AddAttribute(1, "Value", flags);
            builder.AddAttribute(2, "Name", "NavFlags");
            builder.AddAttribute(3, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<Home>(0);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        });

        cut.FindAll("[data-testid='home-scan-cta']").Should().BeEmpty();
    }
}
