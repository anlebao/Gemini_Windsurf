using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.KhachLink.Services.PWA;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Services;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Components.Realtime;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.DeliveryEvidence;

/// <summary>
/// D1 slice 3 — §7.4 UI tests (RED→GREEN).
/// T16/T17: DeliveryTracking.razor (KhachLink) — nút chụp theo stage + badge count.
/// T18: Orders/Detail.razor (ShopERP) — nút "Chụp ảnh đóng gói" khi tenant có camera Packing.
/// </summary>
public class DeliveryEvidenceSlice3Tests
{
    // ── T16/T17: Shipper page (KhachLink DeliveryTracking) ──────

    public class ShipperPage : TestContext
    {
        private readonly FakeHandler _handler = new();
        private readonly Guid _orderId = Guid.NewGuid();
        private readonly Guid _customerId = Guid.NewGuid();

        public ShipperPage()
        {
            JSInterop.Mode = JSRuntimeMode.Loose;
            JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult("tok");
            JSInterop.Setup<string?>("localStorage.getItem", "customer_device_id").SetResult((string?)null);

            Services.AddSingleton<IJSRuntime>(JSInterop.JSRuntime);
            Services.AddSingleton(new CartService(JSInterop.JSRuntime));
            Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            Services.AddSingleton<IThemeProvider, ThemeProvider>();
            Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
            Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
            Services.AddSingleton<IHttpClientFactory>(new FakeFactory(_handler));
            Services.AddSingleton(new Mock<ITenantService>().Object);
            Services.AddSingleton(new Mock<ILiveLocationClient>().Object);
            // BC2: Orders/Detail.razor inject IComboService (manual-confirm hook) — stub.
            Services.AddSingleton(new Mock<VanAn.ShopERP.Services.IComboService>().Object);

            Services.AddSingleton(sp => new CommunityHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CommunityHttpService>>()));
            Services.AddSingleton(sp => new LocationTrackingService(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LocationTrackingService>>()));
            Services.AddSingleton(sp => new WalletHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WalletHttpService>>()));
            Services.AddSingleton(sp => new ShopConfigHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ShopConfigHttpService>>()));
            Services.AddSingleton(sp => new ShopFeatureSettingsHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ShopFeatureSettingsHttpService>>()));
            Services.AddSingleton(sp => new KhachLinkInstanceHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<KhachLinkInstanceHttpService>>()));
            Services.AddSingleton(sp => new PWAService(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<NavigationManager>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PWAService>>()));
            Services.AddSingleton(sp => new LastInteractionService(sp.GetRequiredService<IJSRuntime>()));
            Services.AddSingleton(sp => new InstanceContextService(sp.GetRequiredService<KhachLinkInstanceHttpService>()));
            Services.AddSingleton(sp => new FeatureContextService(sp.GetRequiredService<InstanceContextService>(), sp.GetRequiredService<LastInteractionService>()));
            Services.AddSingleton(sp => new TenantProfileHttpService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TenantProfileHttpService>>()));
            Services.AddSingleton<IRealtimeEndpointProvider>(sp => new NavigationRealtimeEndpointProvider(sp.GetRequiredService<NavigationManager>()));
            Services.AddSingleton<IRealtimeChatClient>(sp => new RealtimeHttpAdapter(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IRealtimeEndpointProvider>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RealtimeHttpAdapter>>()));
            Services.AddSingleton<VoiceCallCoordinator>();
        }

        public void GivenDeliveryStatus(string status)
            => _handler.DeliveriesJson = $"[{{\"orderId\":\"{_orderId}\",\"deliveryTaskId\":\"{Guid.NewGuid()}\",\"status\":\"{status}\",\"assignedAt\":\"2026-12-03T00:00:00Z\"}}]";

        public void GivenEvidenceDisabled() => _handler.EvidenceStatus = HttpStatusCode.ServiceUnavailable;
        public void GivenEvidenceList(string json) => _handler.EvidenceJson = json;
        public void GivenVideoEnabled(bool on) =>
            _handler.FlagsJson = $$"""{"evidenceEnabled":true,"videoEnabled":{{on.ToString().ToLowerInvariant()}}}""";

        private HttpResponseMessage Route(HttpRequestMessage req)
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            var method = req.Method.Method;
            if (path.Contains("evidence-flags") && method == "GET")
                return Json(_handler.FlagsJson, _handler.FlagsStatus);
            if (path.Contains("/evidence") && method == "GET")
                return Json(_handler.EvidenceStatus == HttpStatusCode.OK ? _handler.EvidenceJson : "{}", _handler.EvidenceStatus);
            if (path.Contains("/evidence") && method == "POST")
                return Json("""{"evidenceId":"${{}}","mediaKey":"delivery-evidence/t/o/x.jpg"}""".Replace("${{}}", Guid.NewGuid().ToString()), HttpStatusCode.Created);
            if (path.Contains("customer-identity/me"))
                return Json($"{{\"customerId\":\"{_customerId}\"}}");
            if (path.Contains("my-deliveries"))
                return Json(_handler.DeliveriesJson);
            if (path.Contains("/tracking"))
                return Json("""{"shopName":"Shop A","deliveryAddress":"1 Đường A"}""");
            if (path.Contains("/api/public/orders/"))
                return Json($"{{\"tenantId\":\"{Guid.NewGuid()}\"}}");
            return Json("{}");
        }

        private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK)
            => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private sealed class FakeHandler : HttpMessageHandler
        {
            public string DeliveriesJson = "[]";
            public string EvidenceJson = "[]";
            public HttpStatusCode EvidenceStatus = HttpStatusCode.OK;
            public string FlagsJson = """{"evidenceEnabled":true,"videoEnabled":false}""";
            public HttpStatusCode FlagsStatus = HttpStatusCode.OK;
            public Func<HttpRequestMessage, HttpResponseMessage>? Router;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
                => Task.FromResult(Router!(r));
        }

        private sealed class FakeFactory(FakeHandler h) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(h) { BaseAddress = new Uri("https://test.local/") };
        }

        private IRenderedComponent<VanAn.KhachLink.Pages.DeliveryTracking> Render()
        {
            _handler.Router = Route;
            return RenderComponent<VanAn.KhachLink.Pages.DeliveryTracking>(p => p.Add(x => x.OrderId, _orderId));
        }

        [Fact(DisplayName = "T16a: status Assigned → nút 'Chụp bàn giao' (stage ShopHandover)")]
        public void Assigned_RendersShopHandoverButton()
        {
            GivenDeliveryStatus("Assigned");
            var cut = Render();

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='btn-evidence-shophandover']"), TimeSpan.FromSeconds(10));
        }

        [Fact(DisplayName = "T16b: status OutForDelivery → nút 'Chụp đã giao' (stage Delivered)")]
        public void OutForDelivery_RendersDeliveredButton()
        {
            GivenDeliveryStatus("OutForDelivery");
            var cut = Render();

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='btn-evidence-delivered']"), TimeSpan.FromSeconds(10));
        }

        [Fact(DisplayName = "T16c: flag OFF (evidence GET → 503) → không render nút chụp")]
        public void FlagOff_NoCaptureButtons()
        {
            GivenDeliveryStatus("Assigned");
            GivenEvidenceDisabled();
            var cut = Render();

            cut.WaitForAssertion(() =>
                cut.Markup.Should().Contain("Đã lấy hàng"), TimeSpan.FromSeconds(10));
            cut.Markup.Should().NotContain("btn-evidence-shophandover");
            cut.Markup.Should().NotContain("btn-evidence-delivered");
        }

        [Fact(DisplayName = "T17: sau upload thành công → evidence count badge +1")]
        public void Upload_BadgeIncrements()
        {
            GivenDeliveryStatus("Assigned");
            var cut = Render();

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='btn-evidence-shophandover']"), TimeSpan.FromSeconds(10));

            var input = cut.FindComponents<InputFile>()[0];
            input.UploadFiles(InputFileContent.CreateFromText("fake-jpeg-bytes", "photo.jpg"));

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='evidence-count']").TextContent.Should().Contain("1"),
                TimeSpan.FromSeconds(10));
        }

        [Fact(DisplayName = "D3-T21a: videoEnabled=true + Assigned → nút 'Quay bàn giao'")]
        public void VideoEnabled_RendersRecordButton()
        {
            GivenDeliveryStatus("Assigned");
            GivenVideoEnabled(true);
            var cut = Render();

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='btn-video-shophandover']"), TimeSpan.FromSeconds(10));
        }

        [Fact(DisplayName = "D3-T21b: videoEnabled=false → không render nút quay")]
        public void VideoDisabled_NoRecordButton()
        {
            GivenDeliveryStatus("Assigned");
            GivenVideoEnabled(false);
            var cut = Render();

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='btn-evidence-shophandover']"), TimeSpan.FromSeconds(10));
            cut.Markup.Should().NotContain("btn-video-shophandover");
            cut.Markup.Should().NotContain("btn-video-delivered");
        }
    }

    // ── T18: Packing page (ShopERP Orders/Detail) ───────────────

    public class PackingPage : ComponentTestBase
    {
        private readonly CamHandler _handler = new(false);
        private readonly Guid _orderId = Guid.NewGuid();
        private readonly Guid _tenantId = Guid.NewGuid();

        public PackingPage()
        {
            var tenantId = new TenantId(_tenantId);
            var order = Order.Create(_orderId, tenantId, null, []);
            order.SetOrderType("DELIVERY", "1 Đường A", 10.8, 106.7);

            var wf = new Mock<IOrderWorkflowService>();
            wf.Setup(w => w.GetOrderAsync(_orderId)).ReturnsAsync(order);
            Services.AddSingleton(wf.Object);
            Services.AddSingleton(new Mock<VanAn.CoreHub.Services.IOrderService>().Object);

            var flow = new Mock<IOrderFlowService>();
            flow.Setup(f => f.ResolveFlowAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid t, string? s, CancellationToken _) => OrderFlowService.BuildBuiltin(s));
            Services.AddSingleton(flow.Object);

            var pgOptions = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VanAn.CoreHub.Infrastructure.VanAnDbContext>().Options;
            var dbMock = new Mock<VanAn.CoreHub.Infrastructure.VanAnDbContext>(pgOptions, new Mock<ITenantProvider>().Object);
            Services.AddSingleton<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(dbMock.Object);

            var featureSettings = new Mock<IShopFeatureSettingsService>();
            featureSettings.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            Services.AddSingleton(featureSettings.Object);

            Services.AddSingleton<IJSRuntime>(JSInterop.JSRuntime);
            // BC2: Orders/Detail.razor inject IComboService (manual-confirm hook) — stub.
            Services.AddSingleton(new Mock<VanAn.ShopERP.Services.IComboService>().Object);

            var jwt = new Mock<IJwtTokenService>();
            jwt.Setup(j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                    It.IsAny<Guid>(), It.IsAny<IEnumerable<System.Security.Claims.Claim>?>(),
                    It.IsAny<int?>(), It.IsAny<TimeSpan?>()))
                .Returns("minted-token");
            Services.AddSingleton<DeliveryEvidenceApiClient>(sp => new DeliveryEvidenceApiClient(
                new CamFactory(_handler), new ConfigurationBuilder().Build(), jwt.Object,
                new TestAuthenticationStateProvider(), NullLogger<DeliveryEvidenceApiClient>.Instance));
        }

        private sealed class CamHandler(bool available) : HttpMessageHandler
        {
            public bool Available = available;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            {
                var json = $"{{\"available\":{(Available ? "true" : "false")}}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
        }

        private sealed class CamFactory(CamHandler h) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(h) { BaseAddress = new Uri("https://gw.test/") };
        }

        private IRenderedComponent<VanAn.ShopERP.Components.Pages.Orders.Detail> RenderPage()
            => RenderComponent<VanAn.ShopERP.Components.Pages.Orders.Detail>(p => p.Add(x => x.OrderId, _orderId));

        [Fact(DisplayName = "T18a: tenant có camera Packing → nút 'Chụp ảnh đóng gói'")]
        public void PackingCamera_ShowsButton()
        {
            _handler.Available = true;
            var cut = RenderPage();

            cut.WaitForAssertion(() =>
                cut.Find("[data-testid='btn-capture-packing']"), TimeSpan.FromSeconds(10));
        }

        [Fact(DisplayName = "T18b: không có camera Packing → không render nút")]
        public void NoPackingCamera_NoButton()
        {
            _handler.Available = false;
            var cut = RenderPage();

            cut.WaitForAssertion(() =>
                cut.Markup.Should().Contain("Chi tiết đơn hàng"), TimeSpan.FromSeconds(10));
            cut.Markup.Should().NotContain("btn-capture-packing");
        }
    }
}
