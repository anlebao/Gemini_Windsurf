using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR2C §4.3/§4.8 (T31, T32, T33-UI): vanity entry — root "/" → "/priority" CHỈ trên
/// instance profile Priority; deep links không redirect; profile elevation section chỉ
/// render khi server elevation = PriorityPremium (mass-market regression).
/// </summary>
public class PriorityVanityRoutingTests : TestContext
{
    private static readonly Guid TenantA = Guid.Parse("83000000-0000-0000-0000-0000000000a1");

    // ── T32: root redirect rule ──────────────────────────────────────────────

    [Theory(DisplayName = "T32: vanity root → hub; deep links + non-priority profiles không redirect")]
    [InlineData(KhachLinkProfile.Priority, "", true)]           // root
    [InlineData(KhachLinkProfile.Priority, "/", true)]          // "/" literal
    [InlineData(KhachLinkProfile.Priority, "?ref=abc", true)]   // root + query vẫn là landing
    [InlineData(KhachLinkProfile.Priority, "cart", false)]
    [InlineData(KhachLinkProfile.Priority, "scan", false)]
    [InlineData(KhachLinkProfile.Priority, "store/abc", false)]
    [InlineData(KhachLinkProfile.Priority, "priority", false)]  // already hub
    [InlineData(KhachLinkProfile.FullCommerce, "", false)]
    [InlineData(KhachLinkProfile.FullCommerce, "/", false)]
    [InlineData(KhachLinkProfile.Directory, "", false)]
    [InlineData(KhachLinkProfile.Reseller, "", false)]
    [InlineData(KhachLinkProfile.Hoptacxa, "", false)]
    public void T32_Vanity_Root_Redirect(KhachLinkProfile profile, string relative, bool expected)
        => VanityRouteHelper.ShouldRedirectToHub(profile, relative).Should().Be(expected);

    [Fact(DisplayName = "T32b: null/unknown profile không redirect")]
    public void T32b_Null_Profile_NoRedirect()
        => VanityRouteHelper.ShouldRedirectToHub(null, "").Should().BeFalse();

    // ── T31: ProfilePrioritySection — elevated chỉ khi server elevation ───────

    public PriorityVanityRoutingTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
    }

    private StubElevationState RegisterElevation(PriorityElevationInfo info)
    {
        var stub = new StubElevationState(info);
        Services.AddSingleton<IPriorityElevationState>(stub);
        return stub;
    }

    private static PriorityExperienceModel Eligible(bool passCapable = true) => new()
    {
        IsPriority = true,
        PriorityMode = true,
        Elevation = "PriorityPremium",
        Capabilities = new PriorityCapabilitiesModel
        {
            CanUsePriorityHub = true,
            CanGeneratePresentationPass = passCapable,
            CanUseConcierge = true
        }
    };

    [Fact(DisplayName = "T31: eligible → section wrap trong vanan-priority-elevation + Priority Hub entry")]
    public void T31_ProfileSection_Elevated()
    {
        RegisterElevation(new PriorityElevationInfo(true, 200, Eligible()));

        var cut = RenderComponent<ProfilePrioritySection>();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='profile-priority-section']"), TimeSpan.FromSeconds(3));
        cut.Markup.Should().Contain("vanan-priority-elevation");
        cut.Markup.Should().Contain("/priority");
    }

    [Fact(DisplayName = "T31b: non-priority → KHÔNG render elevation scope (mass-market regression)")]
    public void T31b_ProfileSection_NotEligible_RendersNothing()
    {
        RegisterElevation(new PriorityElevationInfo(true, 200, new PriorityExperienceModel
        {
            IsPriority = false,
            PriorityMode = false,
            Elevation = "None",
            Capabilities = new PriorityCapabilitiesModel()
        }));

        var cut = RenderComponent<ProfilePrioritySection>();

        var spun = cut.FindAll("[data-testid='profile-priority-section']");
        // Đợi load xong (render rỗng sau khi state resolve).
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='profile-priority-section']").Should().BeEmpty(),
            TimeSpan.FromSeconds(3));
        cut.Markup.Should().NotContain("vanan-priority-elevation");
        spun.Should().BeEmpty();
    }

    [Fact(DisplayName = "T33-UI: logged-out → section hidden (không lộ membership state)")]
    public void T33_ProfileSection_LoggedOut_Hidden()
    {
        RegisterElevation(new PriorityElevationInfo(false, 401, null));
        var cut = RenderComponent<ProfilePrioritySection>();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='profile-priority-section']").Should().BeEmpty(),
            TimeSpan.FromSeconds(3));
    }

    // ── test doubles ─────────────────────────────────────────────────────────

    internal sealed class StubElevationState(PriorityElevationInfo info) : IPriorityElevationState
    {
        public Task<PriorityElevationInfo> GetStateAsync(
            Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(info);
        public void Invalidate() { }
    }
}
