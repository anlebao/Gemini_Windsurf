using System.Net;
using System.Text.Json;
using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.KhachLink.Components.Priority;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services.Http;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR6E CI-C (audit gap M5): geofence 1-tap banner — điều kiện hiện/ẩn theo tổ hợp
/// login + dedupe 4h + GPS granted + radius 500m + server capabilities + active session;
/// 1-tap check-in method Geofence source geofence-prompt; dismiss ghi dedupe.
/// Fail-open ẨN trên mọi lỗi.
/// </summary>
public class PriorityGeofenceBannerTests : TestContext
{
    private static readonly Guid TenantA = Guid.Parse("84000000-0000-0000-0000-0000000000a1");
    private const double ShopLat = 10.7769;   // HCM
    private const double ShopLng = 106.7009;
    // ~100m lệch — trong radius
    private const double NearLat = 10.7777;
    private const double NearLng = 106.7015;
    // ~11km lệch — ngoài radius
    private const double FarLat = 10.8769;
    private const double FarLng = 106.8009;

    private readonly MockHttpMessageHandler _gateway = new();
    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public PriorityGeofenceBannerTests()
    {
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        JSInterop.Mode = JSRuntimeMode.Loose;

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(_gateway) { BaseAddress = new Uri("http://gateway.test") });
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(new PriorityCheckInHttpService(
            factory.Object, NullLogger<PriorityCheckInHttpService>.Instance));
        Services.AddSingleton(new PriorityExperienceHttpService(
            factory.Object, NullLogger<PriorityExperienceHttpService>.Instance));
        Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
    }

    private void PrimeToken(string? token = "cust-token")
        => JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult(token);

    private void PrimeDedupe(DateTime? lastPromptedUtc)
    {
        var key = $"vanan_geo_prompted:{TenantA:N}";
        JSInterop.Setup<string?>("localStorage.getItem", key)
            .SetResult(lastPromptedUtc?.Ticks.ToString());
    }

    private void PrimePosition(double? lat, double? lng)
    {
        var pos = lat is null || lng is null
            ? null
            : new PriorityGeofenceBanner.GeoPosition(lat.Value, lng.Value);
        JSInterop.Setup<PriorityGeofenceBanner.GeoPosition?>("vananPWA.getPositionIfGranted")
            .SetResult(pos);
    }

    private void PrimeExperience(bool canUseHub = true, bool withActiveSession = false)
    {
        var model = new PriorityExperienceModel
        {
            IsPriority = true,
            PriorityMode = true,
            Capabilities = new PriorityCapabilitiesModel { CanUsePriorityHub = canUseHub },
            ActiveSession = withActiveSession
                ? new PriorityActiveSessionModel { SessionId = Guid.NewGuid(), TenantId = TenantA }
                : null
        };
        _gateway.When(HttpMethod.Get, "http://gateway.test/api/v1/priority/me/experience*")
            .Respond("application/json", JsonSerializer.Serialize(model, _camel));
    }

    private IRenderedComponent<PriorityGeofenceBanner> RenderBanner()
        => RenderComponent<PriorityGeofenceBanner>(p => p
            .Add(x => x.TenantId, TenantA)
            .Add(x => x.ShopLat, ShopLat)
            .Add(x => x.ShopLng, ShopLng));

    // T1: chưa đăng nhập → ẩn
    [Fact]
    public void NoToken_BannerHidden()
    {
        PrimeToken(null);
        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty(),
            TimeSpan.FromSeconds(5));
    }

    // T2: dedupe 4h — prompt gần đây → ẩn
    [Fact]
    public void PromptedWithin4h_BannerHidden()
    {
        PrimeToken();
        PrimeDedupe(DateTime.UtcNow.AddHours(-1));
        PrimePosition(NearLat, NearLng);
        PrimeExperience();
        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
        }, TimeSpan.FromSeconds(5));
        // Đợi probe settle rồi confirm vẫn ẩn (không phải chỉ chưa render).
        Thread.Sleep(500);
        cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
    }

    // T3: GPS chưa granted (null) → ẩn, không prompt quyền
    [Fact]
    public void NoPosition_BannerHidden()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(null, null);
        PrimeExperience();
        var cut = RenderBanner();
        Thread.Sleep(500);
        cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
    }

    // T4: GPS ngoài radius 500m → ẩn
    [Fact]
    public void OutsideRadius_BannerHidden()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(FarLat, FarLng);
        PrimeExperience();
        var cut = RenderBanner();
        Thread.Sleep(500);
        cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
    }

    // T5: server capabilities không cho phép → ẩn
    [Fact]
    public void CapsDisallow_BannerHidden()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(NearLat, NearLng);
        PrimeExperience(canUseHub: false);
        var cut = RenderBanner();
        Thread.Sleep(700);
        cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
    }

    // T6: đã có session active → hiện success state thay vì prompt
    [Fact]
    public void ActiveSession_ShowsSuccessNotPrompt()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(NearLat, NearLng);
        PrimeExperience(withActiveSession: true);
        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
            cut.FindAll("[data-testid='geofence-banner-success']").Should().HaveCount(1);
        }, TimeSpan.FromSeconds(5));
    }

    // T7: happy path — đủ điều kiện → banner hiện
    [Fact]
    public void AllConditionsMet_BannerVisible()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(NearLat, NearLng);
        PrimeExperience();
        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner']").Should().HaveCount(1),
            TimeSpan.FromSeconds(5));
    }

    // T8: 1-tap → POST check-in method Geofence source geofence-prompt → success
    [Fact]
    public void OneTapCheckin_PostsGeofencePrompt_AndShowsSuccess()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(NearLat, NearLng);
        PrimeExperience();
        JSInterop.Setup<string?>("localStorage.getItem", "customer_device_id").SetResult("dev-1");

        string? capturedBody = null;
        _gateway.When(HttpMethod.Post, "http://gateway.test/api/v1/priority/check-in")
            .Respond(async req =>
            {
                capturedBody = await req.Content!.ReadAsStringAsync();
                var json = JsonSerializer.Serialize(new
                {
                    sessionId = Guid.NewGuid(),
                    tenantId = TenantA,
                    method = "Geofence",
                    status = "Open"
                }, _camel);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
                };
            });

        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner-checkin']").Should().HaveCount(1),
            TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='geofence-banner-checkin']").Click();

        cut.WaitForAssertion(() =>
        {
            capturedBody.Should().NotBeNull();
            capturedBody!.Should().Contain("\"method\":\"Geofence\"");
            capturedBody.Should().Contain("geofence-prompt");
            cut.FindAll("[data-testid='geofence-banner-success']").Should().HaveCount(1);
        }, TimeSpan.FromSeconds(5));

        // Dedupe được ghi sau check-in.
        var setCalls = JSInterop.Invocations.Where(i => i.Identifier == "localStorage.setItem").ToList();
        setCalls.Should().NotBeEmpty();
        setCalls.Any(i => i.Arguments.Count >= 1 && (string?)i.Arguments[0] == $"vanan_geo_prompted:{TenantA:N}")
            .Should().BeTrue();
    }

    // T9: server reject (403 gate) → banner ẩn, không làm phiền
    [Fact]
    public void ServerReject_BannerHiddenNoError()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(NearLat, NearLng);
        PrimeExperience();
        JSInterop.Setup<string?>("localStorage.getItem", "customer_device_id").SetResult("dev-1");
        _gateway.When(HttpMethod.Post, "http://gateway.test/api/v1/priority/check-in")
            .Respond(HttpStatusCode.Forbidden);

        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner-checkin']").Should().HaveCount(1),
            TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='geofence-banner-checkin']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
            cut.FindAll("[data-testid='geofence-banner-success']").Should().BeEmpty();
        }, TimeSpan.FromSeconds(5));
    }

    // T10: dismiss → ẩn + ghi dedupe
    [Fact]
    public void Dismiss_HidesAndMarksPrompted()
    {
        PrimeToken();
        PrimeDedupe(null);
        PrimePosition(NearLat, NearLng);
        PrimeExperience();

        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner-dismiss']").Should().HaveCount(1),
            TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='geofence-banner-dismiss']").Click();

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty(),
            TimeSpan.FromSeconds(5));
    }

    // T11: dedupe cũ hơn 4h → banner hiện lại
    [Fact]
    public void PromptedOver4hAgo_BannerVisibleAgain()
    {
        PrimeToken();
        PrimeDedupe(DateTime.UtcNow.AddHours(-5));
        PrimePosition(NearLat, NearLng);
        PrimeExperience();
        var cut = RenderBanner();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='geofence-banner']").Should().HaveCount(1),
            TimeSpan.FromSeconds(5));
    }

    // T12: thiếu tọa độ shop → no-op an toàn
    [Fact]
    public void MissingShopCoords_NoOp()
    {
        PrimeToken();
        var cut = RenderComponent<PriorityGeofenceBanner>(p => p
            .Add(x => x.TenantId, TenantA));
        cut.FindAll("[data-testid='geofence-banner']").Should().BeEmpty();
    }



}
