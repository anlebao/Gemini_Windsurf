using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR1D TDD — T40–T46: KhachLink PriorityOptInSection (mounted on /profile sau loyalty-hero).
/// Fail-open: feature OFF / chưa login / không rõ tenant → không render. Required consent
/// từng-toggle, CTA disabled cho tới khi đủ required, opt-out modal copy legal-retention,
/// API failure → inline error, không crash.
/// </summary>
public class PriorityOptInSectionTests : TestContext
{
    private static readonly Guid TenantA = Guid.Parse("83000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerA = Guid.Parse("83000000-0000-0000-0000-0000000000c1");

    private static readonly string[] RequiredPurposes =
        { "IdentityProcessing", "Presence", "ProfileSharing" };

    private static readonly string[] OptionalPurposes =
        { "PreferenceSharing", "CredentialSharing", "Personalization", "ProactiveCommunications", "Marketing", "Recording" };

    private readonly MockHttpMessageHandler _gateway = new();

    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public PriorityOptInSectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(_gateway) { BaseAddress = new Uri("http://gateway.test") });
        Services.AddSingleton(factory.Object);

        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new KhachLinkInstanceHttpService(
            factory.Object, JSInterop.JSRuntime, NullLogger<KhachLinkInstanceHttpService>.Instance));
        Services.AddSingleton(new PriorityOnboardingHttpService(
            factory.Object, NullLogger<PriorityOnboardingHttpService>.Instance));
    }

    // ── Priming helpers ──────────────────────────────────────────────────────

    private void PrimeAuth(bool loggedOut = false, string? token = "test-token")
    {
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_logged_out")
            .SetResult(loggedOut ? "1" : null);
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token")
            .SetResult(token);
    }

    /// <summary>Prime localStorage cache của KhachLinkInstanceHttpService → OwnerTenantId, không cần HTTP.</summary>
    private void PrimeTenant(Guid tenantId)
    {
        var config = new KhachLinkInstanceConfig
        {
            OwnerTenantId = tenantId,
            IsActive = true,
            UpdatedAt = DateTime.UtcNow
        };
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_instance_config_v3_ts")
            .SetResult(DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds().ToString());
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_instance_config_v3")
            .SetResult(JsonSerializer.Serialize(config));
    }

    private static object[] PurposesPayload(string[]? granted = null)
        => RequiredPurposes.Concat(OptionalPurposes).Select(p => new
        {
            purpose = p,
            version = 1,
            required = RequiredPurposes.Contains(p),
            sensitive = p is "Presence" or "PreferenceSharing" or "CredentialSharing" or "Recording",
            granted = granted?.Contains(p) ?? false,
            titleVi = $"Purpose {p}",
            descriptionVi = $"Mô tả {p}"
        }).Cast<object>().ToArray();

    private static string StatusJson(bool feature = true, bool enabled = false, bool mode = false,
        bool minor = false, string[]? granted = null)
    {
        var missing = RequiredPurposes.Where(p => !(granted?.Contains(p) ?? false)).ToArray();
        return JsonSerializer.Serialize(new
        {
            customerId = CustomerA,
            tenantId = TenantA,
            featureEnabled = feature,
            priorityEnabled = enabled,
            priorityMode = mode,
            minorRestricted = minor,
            purposes = PurposesPayload(granted),
            missingRequiredPurposes = missing,
            updatedAtUtc = DateTime.UtcNow
        }, _camel);
    }

    private MockedRequest MockMe(HttpStatusCode code = HttpStatusCode.OK, string? body = null)
        => _gateway.When(HttpMethod.Get, "*/api/v1/priority/me*")
            .Respond(code, "application/json", body ?? StatusJson());

    /// <summary>Chờ tới khi component kết thúc load — hidden marker khi section không hiển thị.</summary>
    private static void WaitForHidden(IRenderedComponent<PriorityOptInSection> cut)
        => cut.WaitForAssertion(
            () => cut.Find("[data-testid='priority-hidden']").Should().NotBeNull(),
            TimeSpan.FromSeconds(5));

    // ── T40/T41: visibility gates ────────────────────────────────────────────

    [Fact(DisplayName = "T40: featureEnabled=false → section không render gì ngoài hidden marker")]
    public void T40_FeatureOff_SectionHidden()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        var me = MockMe(body: StatusJson(feature: false));

        var cut = RenderComponent<PriorityOptInSection>();

        WaitForHidden(cut);
        cut.FindAll("[data-testid='priority-section']").Should().BeEmpty();
        cut.FindAll("[data-testid='priority-intro']").Should().BeEmpty();
    }

    [Fact(DisplayName = "T40b: không resolve được tenant (config null) → section ẩn, không gọi /me")]
    public void T40b_NoTenant_SectionHidden_NoApiCall()
    {
        PrimeAuth();
        // Không prime tenant → cache miss → hostname eval → null → config null → hide.
        var me = _gateway.When(HttpMethod.Get, "*/api/v1/priority/me*").Respond(HttpStatusCode.OK);

        var cut = RenderComponent<PriorityOptInSection>();

        WaitForHidden(cut);
        _gateway.GetMatchCount(me).Should().Be(0, "không rõ tenant feature flag → không gọi status API");
    }

    [Fact(DisplayName = "T41: chưa đăng nhập (không token / logged_out=1) → ẩn + không gọi API")]
    public void T41_NotLoggedIn_Hidden_NoApiCall()
    {
        PrimeAuth(token: null);
        var me = _gateway.When(HttpMethod.Get, "*/api/v1/priority/me*").Respond(HttpStatusCode.OK);

        var cut = RenderComponent<PriorityOptInSection>();

        WaitForHidden(cut);
        _gateway.GetMatchCount(me).Should().Be(0);
        cut.FindAll("[data-testid='priority-section']").Should().BeEmpty();
    }

    [Fact(DisplayName = "T41b: khách logged_out=1 → ẩn + không gọi API")]
    public void T41b_LoggedOut_Hidden()
    {
        PrimeAuth(loggedOut: true);
        var me = _gateway.When(HttpMethod.Get, "*/api/v1/priority/me*").Respond(HttpStatusCode.OK);

        var cut = RenderComponent<PriorityOptInSection>();

        WaitForHidden(cut);
        _gateway.GetMatchCount(me).Should().Be(0);
    }

    // ── T42/T43: intro + consent toggles + opt-in ────────────────────────────

    [Fact(DisplayName = "T42: chưa opt-in → intro + required toggles riêng, không checkbox tổng, CTA disabled tới khi đủ required")]
    public void T42_Intro_RequiredToggles_GateCta()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson());

        var cut = RenderComponent<PriorityOptInSection>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-intro']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-intro-cta']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-consent-list']"), TimeSpan.FromSeconds(5));
        foreach (var p in RequiredPurposes)
            cut.Find($"[data-testid='priority-toggle-{p}']").Should().NotBeNull($"required toggle {p} phải riêng");
        cut.FindAll("[data-testid='priority-toggle-all']").Should().BeEmpty("không checkbox tổng");

        var cta = cut.Find("[data-testid='priority-optin-cta']");
        cta.HasAttribute("disabled").Should().BeTrue("CTA disabled khi required chưa đủ");

        foreach (var p in RequiredPurposes)
            cut.Find($"#consent-{p}").Change(true);

        cut.WaitForAssertion(
            () => cut.Find("[data-testid='priority-optin-cta']").HasAttribute("disabled").Should().BeFalse(),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T42b: required đã granted sẵn → CTA enabled ngay khi mở consent list")]
    public void T42b_PreGrantedRequired_CtaEnabled()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson(granted: RequiredPurposes));

        var cut = RenderComponent<PriorityOptInSection>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-intro']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-intro-cta']").Click();

        cut.WaitForAssertion(
            () => cut.Find("[data-testid='priority-optin-cta']").HasAttribute("disabled").Should().BeFalse(),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T43: opt-in success → status card 'đang bật'; request đúng payload + idempotency key")]
    public void T43_OptIn_Success_StatusCard()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson());

        string? capturedBody = null;
        _gateway.When(HttpMethod.Post, "*/api/v1/priority/opt-in")
            .Respond(req =>
            {
                capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        StatusJson(enabled: true, mode: true, granted: RequiredPurposes),
                        Encoding.UTF8, "application/json")
                };
            });

        var cut = RenderComponent<PriorityOptInSection>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-intro']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-intro-cta']").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-consent-list']"), TimeSpan.FromSeconds(5));
        foreach (var p in RequiredPurposes)
            cut.Find($"#consent-{p}").Change(true);
        cut.Find("[data-testid='priority-optin-cta']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-status']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-mode-badge']").TextContent.Should().Contain("đang bật");

        capturedBody.Should().NotBeNull();
        var body = JsonDocument.Parse(capturedBody!).RootElement;
        body.GetProperty("tenantId").GetGuid().Should().Be(TenantA);
        body.GetProperty("idempotencyKey").GetString().Should().NotBeNullOrWhiteSpace();
        var grants = body.GetProperty("grants").EnumerateArray().ToList();
        grants.Select(g => g.GetProperty("purpose").GetString()).Should()
            .Contain(RequiredPurposes);
        grants.Where(g => g.GetProperty("purpose").GetString() == "Marketing")
            .Should().OnlyContain(g => !g.GetProperty("accepted").GetBoolean(),
                "Marketing tắt → không grant (accepted=false hoặc không gửi)");
    }

    // ── T44: mode pause/resume ───────────────────────────────────────────────

    [Fact(DisplayName = "T44: mode OFF/ON gọi POST /mode đúng enabled và refresh state")]
    public void T44_ModeToggle_EndpointsAndRefresh()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson(enabled: true, mode: true, granted: RequiredPurposes));

        var modeBodies = new List<JsonElement>();
        _gateway.When(HttpMethod.Post, "*/api/v1/priority/mode")
            .Respond(req =>
            {
                var body = JsonDocument.Parse(
                    req.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone();
                modeBodies.Add(body);
                var enabled = body.GetProperty("enabled").GetBoolean();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        StatusJson(enabled: true, mode: enabled, granted: RequiredPurposes),
                        Encoding.UTF8, "application/json")
                };
            });

        var cut = RenderComponent<PriorityOptInSection>();

        // Mode ON → nút Tạm tắt.
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-pause-btn']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-pause-btn']").Click();

        // Mode OFF → nút Bật lại.
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-resume-btn']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-resume-btn']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-pause-btn']"), TimeSpan.FromSeconds(5));
        modeBodies.Should().HaveCount(2);
        modeBodies[0].GetProperty("enabled").GetBoolean().Should().BeFalse();
        modeBodies[0].GetProperty("tenantId").GetGuid().Should().Be(TenantA);
        modeBodies[1].GetProperty("enabled").GetBoolean().Should().BeTrue();
    }

    // ── T45: opt-out modal + legal retention copy ────────────────────────────

    [Fact(DisplayName = "T45: opt-out mở confirm modal với copy retention; confirm → POST + status OFF")]
    public void T45_OptOut_Modal_CopyAndConfirm()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson(enabled: true, mode: true, granted: RequiredPurposes));

        _gateway.When(HttpMethod.Post, "*/api/v1/priority/opt-out")
            .Respond("application/json", StatusJson(enabled: false, mode: false));

        var cut = RenderComponent<PriorityOptInSection>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-optout-link']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-optout-link']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-optout-modal']"), TimeSpan.FromSeconds(5));
        var modalText = cut.Find("[data-testid='priority-optout-modal']").TextContent;
        modalText.Should().Contain("không xóa", "modal phải nói rõ lịch sử giao dịch/kế toán không bị xóa");
        modalText.Should().Contain("định danh", "modal phải nói rõ identity processing có thể được giữ theo pháp luật");

        cut.Find("[data-testid='priority-optout-confirm']").Click();

        cut.WaitForAssertion(
            () => cut.FindAll("[data-testid='priority-status']").Should().BeEmpty(),
            TimeSpan.FromSeconds(5));
    }

    // ── T46 + minor: error handling / blocked state ──────────────────────────

    [Fact(DisplayName = "T46: opt-in API 500 → inline error, không crash, không hang loading")]
    public void T46_ApiFailure_InlineError_NoCrash()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson());
        _gateway.When(HttpMethod.Post, "*/api/v1/priority/opt-in")
            .Respond(HttpStatusCode.InternalServerError);

        var cut = RenderComponent<PriorityOptInSection>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-intro']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-intro-cta']").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-consent-list']"), TimeSpan.FromSeconds(5));
        foreach (var p in RequiredPurposes)
            cut.Find($"#consent-{p}").Change(true);
        cut.Find("[data-testid='priority-optin-cta']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-error']"), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='priority-consent-list']").Should().NotBeEmpty(
            "giữ nguyên toggle state sau lỗi — không crash");
        cut.Find("[data-testid='priority-optin-cta']").HasAttribute("disabled")
            .Should().BeFalse("không hang loading — CTA usable để retry");
    }

    [Fact(DisplayName = "T46b: minor restricted → card blocked, không CTA opt-in")]
    public void T46b_MinorRestricted_BlockedCard()
    {
        PrimeAuth();
        PrimeTenant(TenantA);
        MockMe(body: StatusJson(feature: true, minor: true));

        var cut = RenderComponent<PriorityOptInSection>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='priority-minor-blocked']"), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='priority-intro-cta']").Should().BeEmpty("không cho mở opt-in");
        cut.FindAll("[data-testid='priority-optin-cta']").Should().BeEmpty();
    }
}
