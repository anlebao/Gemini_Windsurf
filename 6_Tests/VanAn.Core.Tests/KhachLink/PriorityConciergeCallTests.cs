using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.KhachLink.Components.Priority;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR4A T28–T29 (task_pr4a §7.3): bUnit cho PriorityConciergeCallPanel (KhachLink hub).
/// Click "Gọi thoại" → intent service; 409/no-staff → fallback chat CTA; render
/// KHÔNG gọi JS/media (AC-08 — no auto camera/mic).
/// </summary>
public class PriorityConciergeCallPanelTests : TestContext
{
    private static readonly Guid TenantG = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid SessionG = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid CustomerG = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid GrantG = Guid.Parse("99999999-0000-0000-0000-000000000001");

    private Mock<IPriorityConciergeHttpService> Register(Mock<IPriorityConciergeHttpService>? svc = null)
    {
        svc ??= new Mock<IPriorityConciergeHttpService>();
        Services.AddSingleton(svc.Object);
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        JSInterop.Mode = JSRuntimeMode.Loose;
        return svc;
    }

    private static PriorityConciergeIntentModel OkIntent()
        => new(true, null, GrantG, Guid.NewGuid(), "audio",
            DateTime.UtcNow.AddMinutes(10), Guid.NewGuid(), Guid.NewGuid(),
            "priority", GrantG.ToString());

    [Fact(DisplayName = "T28a: click 'Gọi thoại' → intent service called + VoiceCallPanel rendered")]
    public void T28a_Click_Calls_Intent()
    {
        var svc = Register();
        svc.Setup(s => s.CreateIntentAsync(TenantG, SessionG, "audio", 0,
                It.IsAny<string?>(), "tok", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OkIntent());

        var cut = RenderComponent<PriorityConciergeCallPanel>(p => p
            .Add(c => c.TenantId, TenantG)
            .Add(c => c.SessionId, SessionG)
            .Add(c => c.CustomerToken, "tok")
            .Add(c => c.CustomerId, CustomerG));

        cut.Find("[data-testid='concierge-call-audio']").Click();

        svc.Verify(s => s.CreateIntentAsync(TenantG, SessionG, "audio", 0,
            It.IsAny<string?>(), "tok", It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("[data-testid='concierge-voice-panel']").Should().NotBeNull();
    }

    [Fact(DisplayName = "T28b: NoEligibleStaff → fallback chat CTA, no voice panel")]
    public void T28b_NoStaff_Fallback()
    {
        var svc = Register();
        svc.Setup(s => s.CreateIntentAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PriorityConciergeIntentModel(false, "no_eligible_staff",
                null, null, null, null, null, null, null, null));

        var cut = RenderComponent<PriorityConciergeCallPanel>(p => p
            .Add(c => c.TenantId, TenantG)
            .Add(c => c.SessionId, SessionG)
            .Add(c => c.CustomerToken, "tok")
            .Add(c => c.CustomerId, CustomerG));

        cut.Find("[data-testid='concierge-call-audio']").Click();

        cut.Find("[data-testid='concierge-no-staff']").TextContent
            .Should().Contain("nhân viên");
        Assert.Throws<ElementNotFoundException>(
            () => cut.Find("[data-testid='concierge-voice-panel']"));
        // Voice panel never mounted → no startCall JS possible.
        Assert.Empty(JSInterop.Invocations.Where(i => i.Identifier.Contains("startCall", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact(DisplayName = "T29: render không invoke JS — media chỉ sau explicit click (AC-08)")]
    public void T29_No_Media_On_Render()
    {
        var svc = Register();
        JSInterop.Mode = JSRuntimeMode.Strict; // any JS call throws

        var cut = RenderComponent<PriorityConciergeCallPanel>(p => p
            .Add(c => c.TenantId, TenantG)
            .Add(c => c.SessionId, SessionG)
            .Add(c => c.CustomerToken, "tok")
            .Add(c => c.CustomerId, CustomerG));

        cut.Find("[data-testid='concierge-call-audio']").Should().NotBeNull();
        cut.Find("[data-testid='concierge-call-video']").Should().NotBeNull();
        Assert.Empty(JSInterop.Invocations);
    }
}
