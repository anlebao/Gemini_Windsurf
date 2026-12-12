using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.DeliveryEvidence;

/// <summary>
/// D4/D5 — owner tra soát evidence trên Orders/Detail.razor (RED→GREEN).
/// T19a/b: gallery list theo stage, flag OFF → ẩn.
/// T19c/d/e: nút "Cắt clip" → POST evidence/clip → reload gallery / warn khi missing/lỗi.
/// </summary>
public class DeliveryEvidenceGalleryTests : ComponentTestBase
{
    private readonly RouteHandler _handler = new();
    private readonly Guid _orderId = Guid.NewGuid();
    private readonly Guid _tenantId = Guid.NewGuid();

    public DeliveryEvidenceGalleryTests()
    {
        var order = Order.Create(_orderId, new TenantId(_tenantId), null, []);
        order.SetOrderType("DELIVERY", "1 Đường A", 10.8, 106.7);

        var wf = new Mock<IOrderWorkflowService>();
        wf.Setup(w => w.GetOrderAsync(_orderId)).ReturnsAsync(order);
        Services.AddSingleton(wf.Object);
        Services.AddSingleton(new Mock<VanAn.CoreHub.Services.IOrderService>().Object);
        // BC2: Orders/Detail.razor inject IComboService (manual-confirm hook) — stub.
        Services.AddSingleton(new Mock<IComboService>().Object);

        var flow = new Mock<IOrderFlowService>();
        flow.Setup(f => f.ResolveFlowAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid t, string? s, CancellationToken _) => OrderFlowService.BuildBuiltin(s));
        Services.AddSingleton(flow.Object);

        var pgOptions = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VanAn.CoreHub.Infrastructure.VanAnDbContext>().Options;
        Services.AddSingleton<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(
            new Mock<VanAn.CoreHub.Infrastructure.VanAnDbContext>(pgOptions, new Mock<ITenantProvider>().Object).Object);

        var featureSettings = new Mock<IShopFeatureSettingsService>();
        featureSettings.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Services.AddSingleton(featureSettings.Object);
        Services.AddSingleton<IJSRuntime>(JSInterop.JSRuntime);

        var jwt = new Mock<IJwtTokenService>();
        jwt.Setup(j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<Guid>(), It.IsAny<IEnumerable<System.Security.Claims.Claim>?>(),
                It.IsAny<int?>(), It.IsAny<TimeSpan?>()))
            .Returns("minted-token");
        Services.AddSingleton<DeliveryEvidenceApiClient>(sp => new DeliveryEvidenceApiClient(
            new RouteFactory(_handler), new ConfigurationBuilder().Build(), jwt.Object,
            new TestAuthenticationStateProvider(), NullLogger<DeliveryEvidenceApiClient>.Instance));
    }

    private sealed class RouteHandler : HttpMessageHandler
    {
        public bool CameraAvailable = true;
        public HttpStatusCode EvidenceStatus = HttpStatusCode.OK;
        public string EvidenceJson = "[]";
        public string? EvidenceJsonAfterClip;
        public HttpStatusCode ClipStatus = HttpStatusCode.Created;
        public string ClipJson = "";
        public int ClipPostCount;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var path = r.RequestUri?.AbsolutePath ?? "";
            if (path.Contains("/packing-camera"))
                return Task.FromResult(Json($"{{\"available\":{(CameraAvailable ? "true" : "false")}}}"));
            if (path.Contains("/evidence/clip") && r.Method == HttpMethod.Post)
            {
                ClipPostCount++;
                return Task.FromResult(Json(ClipJson, ClipStatus));
            }
            if (path.Contains("/evidence") && r.Method == HttpMethod.Get)
            {
                var json = ClipPostCount > 0 && EvidenceJsonAfterClip != null ? EvidenceJsonAfterClip : EvidenceJson;
                return Task.FromResult(Json(json, EvidenceStatus));
            }
            if (path.Contains("/evidence") && r.Method == HttpMethod.Post)
                return Task.FromResult(Json($"{{\"evidenceId\":\"{Guid.NewGuid()}\",\"mediaKey\":\"k.jpg\"}}", HttpStatusCode.Created));
            return Task.FromResult(Json("{}"));
        }

        private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK)
            => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class RouteFactory(RouteHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h) { BaseAddress = new Uri("https://gw.test/") };
    }

    private IRenderedComponent<VanAn.ShopERP.Components.Pages.Orders.Detail> RenderPage()
        => RenderComponent<VanAn.ShopERP.Components.Pages.Orders.Detail>(p => p.Add(x => x.OrderId, _orderId));

    private const string TwoItems = """
        [{"evidenceId":"11111111-1111-1111-1111-111111111111","stage":"Packing","source":"CameraCapture","mediaType":"image/jpeg","mediaKey":"delivery-evidence/t/o/a.jpg","capturedAt":"2026-12-04T10:00:00Z","url":"https://r2.test/a.jpg","qrUrl":"/d/tok1"},
         {"evidenceId":"22222222-2222-2222-2222-222222222222","stage":"Delivered","source":"ShipperUpload","mediaType":"video/mp4","mediaKey":"delivery-evidence/t/o/b.mp4","capturedAt":"2026-12-04T11:00:00Z","url":"https://r2.test/b.mp4","qrUrl":"/d/tok2"}]
        """;

    [Fact(DisplayName = "T19a: đơn DELIVERY có 2 evidence → gallery nhóm theo stage, img + link video")]
    public void EvidenceList_RendersGallery()
    {
        _handler.EvidenceJson = TwoItems;
        var cut = RenderPage();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='evidence-gallery']");
            cut.FindAll("[data-testid='evidence-item']").Count.Should().Be(2);
        }, TimeSpan.FromSeconds(10));
        cut.Markup.Should().Contain("https://r2.test/a.jpg");
        cut.Markup.Should().Contain("https://r2.test/b.mp4");
    }

    [Fact(DisplayName = "T19b: flag OFF (GET evidence → 503) → ẩn gallery, page vẫn render")]
    public void FlagOff_NoGallery()
    {
        _handler.EvidenceStatus = HttpStatusCode.ServiceUnavailable;
        var cut = RenderPage();

        cut.WaitForAssertion(() =>
            cut.Markup.Should().Contain("Chi tiết đơn hàng"), TimeSpan.FromSeconds(10));
        cut.Markup.Should().NotContain("evidence-gallery");
    }

    [Fact(DisplayName = "T19c: 'Cắt clip' → POST clip 201 → gallery reload hiện item mới")]
    public void ClipSuccess_ReloadsGallery()
    {
        _handler.EvidenceJson = TwoItems;
        _handler.EvidenceJsonAfterClip = TwoItems.TrimEnd(']') + """
            ,{"evidenceId":"33333333-3333-3333-3333-333333333333","stage":"Packing","source":"EdgeClip","mediaType":"video/mp4","mediaKey":"delivery-evidence/t/o/c.mp4","capturedAt":"2026-12-04T10:00:30Z","url":"https://r2.test/c.mp4","qrUrl":"/d/tok3"}]
            """;
        _handler.ClipStatus = HttpStatusCode.Created;
        _handler.ClipJson = $"{{\"evidenceId\":\"{Guid.NewGuid()}\",\"mediaKey\":\"delivery-evidence/t/o/c.mp4\"}}";
        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find("[data-testid='btn-request-clip']"), TimeSpan.FromSeconds(10));
        cut.Find("[data-testid='btn-request-clip']").Click();

        cut.WaitForAssertion(() =>
        {
            _handler.ClipPostCount.Should().Be(1);
            cut.FindAll("[data-testid='evidence-item']").Count.Should().Be(3);
        }, TimeSpan.FromSeconds(10));
    }

    [Fact(DisplayName = "T19d: clip missing (CAM_AGENT_OFFLINE) → warn msg, không throw")]
    public void ClipMissing_ShowsWarn()
    {
        _handler.ClipStatus = HttpStatusCode.OK;
        _handler.ClipJson = """{"evidenceId":null,"missing":true,"errorCode":"CAM_AGENT_OFFLINE"}""";
        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find("[data-testid='btn-request-clip']"), TimeSpan.FromSeconds(10));
        cut.Find("[data-testid='btn-request-clip']").Click();

        cut.WaitForAssertion(() =>
            cut.Markup.Should().Contain("CAM_AGENT_OFFLINE"), TimeSpan.FromSeconds(10));
    }

    [Fact(DisplayName = "T19e: clip 400 EVID_CLIP_TOO_LONG → warn msg")]
    public void ClipBadRequest_ShowsError()
    {
        _handler.ClipStatus = HttpStatusCode.BadRequest;
        _handler.ClipJson = """{"error":"EVID_CLIP_TOO_LONG"}""";
        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find("[data-testid='btn-request-clip']"), TimeSpan.FromSeconds(10));
        cut.Find("[data-testid='btn-request-clip']").Click();

        cut.WaitForAssertion(() =>
            cut.Markup.Should().Contain("EVID_CLIP_TOO_LONG"), TimeSpan.FromSeconds(10));
    }
}
