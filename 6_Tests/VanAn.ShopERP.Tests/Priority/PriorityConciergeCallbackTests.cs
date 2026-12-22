using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.ShopERP.Components.Priority;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR4A T30 (task_pr4a §7.3): bUnit cho staff callback — disabled reason khi thiếu
/// consent/quyền; grant thành công → VoiceCallPanel nhận ContextType=priority + grant ref.
/// </summary>
public class PriorityConciergeCallbackTests : TestContext
{
    private static readonly Guid TenantG = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid SessionG = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid StaffG = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid GrantG = Guid.Parse("99999999-0000-0000-0000-000000000001");

    private Mock<IPriorityConciergeShopClient> Register(Mock<IPriorityConciergeShopClient>? svc = null)
    {
        svc ??= new Mock<IPriorityConciergeShopClient>();
        Services.AddSingleton(svc.Object);
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();
        // T2 rule: PriorityConciergeCallbackPanel [Inject] IConfiguration (voice hub URL piping).
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        JSInterop.Mode = JSRuntimeMode.Loose;
        return svc;
    }

    private static PriorityStaffIntentResult OkIntent()
        => new(true, null, GrantG, Guid.NewGuid(), "audio", DateTime.UtcNow.AddMinutes(10),
            Guid.NewGuid(), "priority", GrantG.ToString(), "staff-jwt");

    [Fact(DisplayName = "T30a: staff thiếu consent/quyền → nút disabled + reason rõ")]
    public void T30a_Disabled_Shows_Reason()
    {
        Register();

        var cut = RenderComponent<PriorityConciergeCallbackPanel>(p => p
            .Add(c => c.TenantId, TenantG)
            .Add(c => c.SessionId, SessionG)
            .Add(c => c.StaffUserId, StaffG)
            .Add(c => c.Disabled, true)
            .Add(c => c.DisabledReason, "Khách chưa cho phép liên hệ chủ động"));

        var btn = cut.Find("[data-testid='concierge-callback-audio']");
        btn.HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='concierge-callback-disabled']").TextContent
            .Should().Contain("chưa cho phép");
    }

    [Fact(DisplayName = "T30b: intent ok → VoiceCallPanel ContextType=priority + ref=grantId")]
    public void T30b_Grant_Renders_VoicePanel()
    {
        var svc = Register();
        svc.Setup(s => s.CreateStaffIntentAsync(TenantG, SessionG, "audio",
                It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OkIntent());

        var cut = RenderComponent<PriorityConciergeCallbackPanel>(p => p
            .Add(c => c.TenantId, TenantG)
            .Add(c => c.SessionId, SessionG)
            .Add(c => c.StaffUserId, StaffG));

        cut.Find("[data-testid='concierge-callback-audio']").Click();

        svc.Verify(s => s.CreateStaffIntentAsync(TenantG, SessionG, "audio",
            It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        var panel = cut.FindComponent<VanAn.UI.Platform.Components.Realtime.VoiceCallPanel>();
        panel.Instance.ContextType.Should().Be("priority");
        panel.Instance.ContextReference.Should().Be(GrantG.ToString());
    }

    [Fact(DisplayName = "T30c: intent 403 consent → disabled reason shown, no panel")]
    public void T30c_Consent_Denied_Shows_Reason()
    {
        var svc = Register();
        svc.Setup(s => s.CreateStaffIntentAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PriorityStaffIntentResult(false, "consent_denied",
                null, null, null, null, null, null, null, null));

        var cut = RenderComponent<PriorityConciergeCallbackPanel>(p => p
            .Add(c => c.TenantId, TenantG)
            .Add(c => c.SessionId, SessionG)
            .Add(c => c.StaffUserId, StaffG));

        cut.Find("[data-testid='concierge-callback-audio']").Click();

        cut.Find("[data-testid='concierge-callback-disabled']").Should().NotBeNull();
        cut.FindComponents<VanAn.UI.Platform.Components.Realtime.VoiceCallPanel>()
            .Should().BeEmpty();
    }
}
