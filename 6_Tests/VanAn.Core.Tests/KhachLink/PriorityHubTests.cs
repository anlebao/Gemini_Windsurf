using System.Net;
using System.Text.Json;
using Bunit;
using Bunit.JSInterop;
using Microsoft.AspNetCore.Components;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.KhachLink.Services.PWA;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR2C §4.5/§4.6 (T24–T29, T33-UI): PriorityHub `/priority` — 4 states
/// (loading/logged-out/ineligible/eligible), QR pass countdown (không persist pass),
/// active session card, concierge resolution deterministic (active session tenant wins).
/// </summary>
public class PriorityHubTests : TestContext
{
    private static readonly Guid TenantA = Guid.Parse("83000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("83000000-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerA = Guid.Parse("83000000-0000-0000-0000-0000000000c1");

    private readonly MockHttpMessageHandler _gateway = new();
    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public PriorityHubTests()
    {
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        JSInterop.Mode = JSRuntimeMode.Loose;

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(_gateway) { BaseAddress = new Uri("http://gateway.test") });
        Services.AddSingleton(factory.Object);

        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new PriorityExperienceHttpService(
            factory.Object, NullLogger<PriorityExperienceHttpService>.Instance));
        Services.AddSingleton<ITenantService>(new StubTenantService(TenantA));
        // RealtimeChatPanel deps (mounted only after concierge open) — mock an toàn.
        var chatClient = new Mock<IRealtimeChatClient>();
        chatClient.Setup(c => c.GetHistoryAsync(
                It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<Guid?>(),
                It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VanAn.UI.Platform.Realtime.RealtimeChatHistoryResult { Success = true });
        Services.AddSingleton(chatClient.Object);
        var endpoints = new Mock<IRealtimeEndpointProvider>();
        endpoints.Setup(e => e.GetMessagingHubUrl()).Returns("http://gateway.test/hubs/messaging");
        endpoints.Setup(e => e.GetTrackingHubUrl()).Returns("http://gateway.test/hubs/tracking");
        endpoints.Setup(e => e.GetGatewayBaseUrl()).Returns("http://gateway.test");
        Services.AddSingleton(endpoints.Object);
        // KhachLinkLayout injects (page renders inside layout under bUnit).
        Services.AddSingleton<IThemeProvider>(new ThemeProvider());
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();
        Services.AddSingleton(new ShopConfigHttpService(
            factory.Object, NullLogger<ShopConfigHttpService>.Instance));
        Services.AddSingleton(new KhachLinkInstanceHttpService(
            factory.Object, JSInterop.JSRuntime, NullLogger<KhachLinkInstanceHttpService>.Instance));
        Services.AddSingleton(new CommunityHttpService(
            factory.Object, NullLogger<CommunityHttpService>.Instance));
        Services.AddSingleton(new PriorityMembershipHttpService(
            factory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton(new PriorityGiftHttpService(
            factory.Object, NullLogger<PriorityGiftHttpService>.Instance));
        Services.AddSingleton(new Mock<VanAn.KhachLink.Services.Http.IPriorityConciergeHttpService>().Object);
        Services.AddSingleton(sp => new PWAService(
            JSInterop.JSRuntime,
            sp.GetRequiredService<NavigationManager>(),
            NullLogger<PWAService>.Instance));
        Services.AddSingleton(new CartService(JSInterop.JSRuntime));
    }

    private void RegisterElevation(PriorityElevationInfo info)
        => Services.AddSingleton<IPriorityElevationState>(new StubElevationState(info));

    private void PrimeToken(string? token = "cust-token")
        => JSInterop.Setup<string?>("localStorage.getItem", "customer_token").SetResult(token);

    private void PrimeSelf(
        string? salutation = "anh", string? greeting = "Nam",
        string tier = "Gold", int points = 1250)
    {
        _gateway.When(HttpMethod.Get, "http://gateway.test/api/customer-identity/me")
            .Respond("application/json", JsonSerializer.Serialize(new
            {
                customerId = CustomerA,
                fullName = "Le Van Nam",
                tier,
                pointBalance = points,
                preferredName = "Nam",
                salutation,
                greetingDisplayName = greeting
            }, _camel));
    }

    private static PriorityExperienceModel Eligible(
        bool passCapable = true, PriorityActiveSessionModel? session = null) => new()
    {
        IsPriority = true,
        PriorityMode = true,
        Elevation = "PriorityPremium",
        ActiveSession = session,
        Capabilities = new PriorityCapabilitiesModel
        {
            CanUsePriorityHub = true,
            CanGeneratePresentationPass = passCapable,
            CanUseConcierge = true
        }
    };

    // ── T24: logged-out ──────────────────────────────────────────────────────

    [Fact(DisplayName = "T24: logged-out vanity → marketing + login CTA; không member card/QR")]
    public void T24_LoggedOut_Marketing()
    {
        PrimeToken(null);
        RegisterElevation(new PriorityElevationInfo(false, 0, null));

        var cut = RenderComponent<PriorityHub>();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-hub-loggedout']"), TimeSpan.FromSeconds(5));
        cut.Markup.Should().Contain("/login");
        cut.FindAll("[data-testid='priority-member-card']").Should().BeEmpty();
        cut.FindAll("[data-testid='priority-pass-btn']").Should().BeEmpty();
        cut.FindAll("[data-testid='priority-concierge-open']").Should().BeEmpty();
    }

    // ── T25: ineligible ──────────────────────────────────────────────────────

    [Fact(DisplayName = "T25: logged-in chưa eligible → acquisition positive-data; không actions; không dead-end")]
    public void T25_Ineligible_Acquisition()
    {
        PrimeToken();
        RegisterElevation(new PriorityElevationInfo(true, 200, new PriorityExperienceModel
        {
            IsPriority = false,
            PriorityMode = false,
            Elevation = "None",
            Capabilities = new PriorityCapabilitiesModel()
        }));

        var cut = RenderComponent<PriorityHub>();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-hub-join']"), TimeSpan.FromSeconds(5));
        // Acquisition content có lối gia nhập (không dead-end).
        cut.FindAll("a[href]").Should().NotBeEmpty("join surface must offer a path forward");
        cut.FindAll("[data-testid='priority-member-card']").Should().BeEmpty();
        cut.FindAll("[data-testid='priority-pass-btn']").Should().BeEmpty();
        cut.FindAll("[data-testid='priority-concierge-open']").Should().BeEmpty();
    }

    // ── T26: eligible full hub ───────────────────────────────────────────────

    [Fact(DisplayName = "T26: eligible → greeting Salutation+GreetingDisplayName, tier/points positive-data, QR button")]
    public void T26_Eligible_FullHub()
    {
        PrimeToken();
        PrimeSelf(salutation: "anh", greeting: "Nam", tier: "Gold", points: 1250);
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible()));

        var cut = RenderComponent<PriorityHub>();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-member-card']"), TimeSpan.FromSeconds(5));
        var greeting = cut.Find("[data-testid='priority-greeting']");
        greeting.TextContent.Should().Contain("anh").And.Contain("Nam");
        cut.Markup.Should().Contain("Gold");
        cut.Markup.Should().Contain("1250");
        cut.Find("[data-testid='priority-pass-btn']").Should().NotBeNull();
        cut.Find("[data-testid='priority-benefits']").Should().NotBeNull();
        cut.Markup.Should().Contain("vanan-priority-elevation");
    }

    // ── T27: QR pass flow ────────────────────────────────────────────────────

    [Fact(DisplayName = "T27: QR flow — render payload+countdown; hết hạn → refresh state; không persist localStorage")]
    public void T27_PassFlow_Countdown_NoPersist()
    {
        PrimeToken();
        PrimeSelf();
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible()));
        const string passToken = "opaque-pass-token-abc";
        _gateway.When(HttpMethod.Post, "http://gateway.test/api/v1/priority/me/presentation-pass")
            .Respond("application/json", JsonSerializer.Serialize(new
            {
                passToken,
                qrPayload = $"vanan-priority-pass:v1:{passToken}",
                qrImageDataUri = "data:image/png;base64,iVBORw0KGgo=",
                expiresAtUtc = DateTime.UtcNow.AddSeconds(120),
                ttlSeconds = 120
            }, _camel));

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-pass-btn']"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='priority-pass-btn']").Click();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-qr']"), TimeSpan.FromSeconds(5));
        var img = cut.Find("[data-testid='priority-qr']");
        img.GetAttribute("src").Should().StartWith("data:image/png;base64,");
        cut.Find("[data-testid='priority-pass-countdown']").TextContent.Should().Contain("120");

        // Pass KHÔNG được persist vào localStorage (truth luôn server).
        JSInterop.Invocations
            .Where(i => i.Identifier == "localStorage.setItem")
            .SelectMany(i => i.Arguments)
            .Should().NotContain(a => a != null && a.ToString()!.Contains(passToken));
    }

    [Fact(DisplayName = "T27b: pass hết hạn → QR ẩn, hiện refresh CTA")]
    public void T27b_PassExpired_Refresh()
    {
        PrimeToken();
        PrimeSelf();
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible()));
        _gateway.When(HttpMethod.Post, "http://gateway.test/api/v1/priority/me/presentation-pass")
            .Respond("application/json", JsonSerializer.Serialize(new
            {
                passToken = "x",
                qrPayload = "vanan-priority-pass:v1:x",
                qrImageDataUri = "data:image/png;base64,iVBORw0KGgo=",
                expiresAtUtc = DateTime.UtcNow.AddSeconds(-5), // đã hết hạn
                ttlSeconds = 120
            }, _camel));

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-pass-btn']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-pass-btn']").Click();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-pass-expired']"), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='priority-qr']").Should().BeEmpty();
    }

    // ── T28: active session card ─────────────────────────────────────────────

    [Fact(DisplayName = "T28: active session positive-data → tenant/time/status hiển thị; none → empty positive")]
    public void T28_ActiveSession_Card()
    {
        PrimeToken();
        PrimeSelf();
        var session = new PriorityActiveSessionModel
        {
            SessionId = Guid.NewGuid(),
            TenantId = TenantB,
            Status = "Active",
            CheckedInAtUtc = DateTime.UtcNow.AddMinutes(-15),
            ExpiresAtUtc = DateTime.UtcNow.AddHours(2)
        };
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible(session: session)));

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-active-session']"), TimeSpan.FromSeconds(5));
        cut.Markup.Should().Contain("Active");
    }

    [Fact(DisplayName = "T28b: không session → empty state positive")]
    public void T28b_NoSession_Empty()
    {
        PrimeToken();
        PrimeSelf();
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible(session: null)));

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-member-card']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-no-session']").Should().NotBeNull();
    }

    // ── T29: concierge tenant resolution ─────────────────────────────────────

    [Fact(DisplayName = "T29: active session tenant wins → concierge CTA mở chat Shop/{sessionTenant}")]
    public void T29_Concierge_ActiveSessionWins()
    {
        PriorityConciergeTarget.Resolve(TenantB, TenantA).Should().Be(TenantB);
        PriorityConciergeTarget.Resolve(null, TenantA).Should().Be(TenantA);
        PriorityConciergeTarget.Resolve(null, Guid.Empty).Should().BeNull();
        PriorityConciergeTarget.Resolve(Guid.Empty, Guid.Empty).Should().BeNull();
    }

    [Fact(DisplayName = "T29b: có tenant resolve → concierge CTA; mount chat panel SubjectType=Shop VoiceCallEnabled=false")]
    public void T29b_Concierge_Panel()
    {
        PrimeToken();
        PrimeSelf();
        var session = new PriorityActiveSessionModel
        {
            SessionId = Guid.NewGuid(),
            TenantId = TenantB,
            Status = "Active",
            CheckedInAtUtc = DateTime.UtcNow.AddMinutes(-5),
            ExpiresAtUtc = DateTime.UtcNow.AddHours(2)
        };
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible(session: session)));

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-concierge-open']"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='priority-concierge-open']").Click();
        // Panel mount inline — human chat (không voice/video ở PR2C).
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='priority-concierge-panel']").Should().NotBeEmpty(),
            TimeSpan.FromSeconds(5));
        var panel = cut.FindComponent<VanAn.UI.Platform.Components.Realtime.RealtimeChatPanel>();
        panel.Instance.SubjectType.Should().Be("Shop");
        panel.Instance.SubjectId.Should().Be(TenantB);
        panel.Instance.VoiceCallEnabled.Should().BeFalse();
    }

    [Fact(DisplayName = "T29c: không tenant nào → picker CTA chọn shop (không cross-tenant query)")]
    public void T29c_Concierge_Picker()
    {
        Services.AddSingleton<ITenantService>(new StubTenantService(Guid.Empty));
        PrimeToken();
        PrimeSelf();
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible()));

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-concierge-pick']"), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='priority-concierge-open']").Should().BeEmpty();
    }

    // ── T33-UI: transient API fail → neutral/retry, không nhầm eligible ───────

    [Fact(DisplayName = "T33: experience API fail → neutral retry state, không render eligible actions")]
    public void T33_ApiFail_Neutral()
    {
        PrimeToken();
        RegisterElevation(new PriorityElevationInfo(true, 0, null)); // transport fail

        var cut = RenderComponent<PriorityHub>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-hub-error']"), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='priority-member-card']").Should().BeEmpty();
    }

    // ── test doubles ─────────────────────────────────────────────────────────

    internal sealed class StubElevationState(PriorityElevationInfo info) : IPriorityElevationState
    {
        public Task<PriorityElevationInfo> GetStateAsync(
            Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(info);
        public void Invalidate() { }
    }

    internal sealed class StubTenantService(Guid tenantId) : ITenantService
    {
        public Guid GetCurrentTenantId() => tenantId;
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }
}
