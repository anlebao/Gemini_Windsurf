using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Components.Pages.Settings;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR6A TDD — T5/T6: 2-level mechanism toggle surfaces.
/// T5: tenant UI (/settings/shop-features) render disabled + tooltip khi global OFF.
/// T6: SystemAdmin UI (/admin/priority-mechanisms) toggle write → client gọi SetMechanism đúng mechanism.
/// </summary>
public class PriorityMechanismToggleTests : ComponentTestBase
{
    private static readonly Guid TenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private void RegisterTenantPath(bool priorityEnabled, IReadOnlyList<PriorityMechanismStateDto> states)
    {
        var dto = new ShopFeatureSettingsDto { Priority_Enabled = priorityEnabled };
        var mock = new Mock<IShopFeatureSettingsService>();
        mock.Setup(s => s.GetSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dto);
        mock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Guid>(), It.IsAny<ShopFeatureSettingsDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ShopFeatureSettingsDto d, CancellationToken _) => d);
        mock.Setup(s => s.IsEnabledAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Services.AddSingleton<IShopFeatureSettingsService>(mock.Object);

        var stubFactory = new Mock<IHttpClientFactory>();
        stubFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new StubHandler()) { BaseAddress = new Uri("http://localhost") });
        var authProvider = new TestAuthenticationStateProvider();
        Services.AddSingleton(stubFactory.Object);
        Services.AddSingleton(new TenantApiClient(
            stubFactory.Object, new ConfigurationBuilder().Build(),
            Mock.Of<IJwtTokenService>(), authProvider, NullLogger<TenantApiClient>.Instance));
        Services.AddSingleton(new CommerceModeApiClient(
            stubFactory.Object, new ConfigurationBuilder().Build(),
            Mock.Of<IJwtTokenService>(), authProvider, NullLogger<CommerceModeApiClient>.Instance));
        Services.AddSingleton(new Mock<ILoyaltyBudgetService>().Object);
        Services.AddSingleton(new Mock<ITenantAiKnowledgeSync>().Object);

        // Override ComponentTestBase default empty-states gate với states cụ thể.
        var gate = new Mock<IPriorityMechanismGate>();
        gate.Setup(g => g.GetStatesAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(states);
        Services.AddSingleton(gate.Object);
    }

    private static PriorityMechanismStateDto State(PriorityMechanism m, bool globalEnabled) =>
        new(m, IsPlatformLevel: false, GlobalEnabled: globalEnabled, GlobalIsDefault: false,
            TenantEnabled: null, TenantDefault: true, EffectiveActive: globalEnabled,
            GlobalUpdatedAt: null, GlobalUpdatedBy: null);

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
    }

    [Fact(DisplayName = "PR6A-T5a: mechanism rows render khi Priority_Enabled=true")]
    public void T5a_Mechanism_Rows_Render_When_Priority_On()
    {
        RegisterTenantPath(priorityEnabled: true,
            new[] { State(PriorityMechanism.CheckinNfc, true) });

        var cut = RenderComponent<ShopFeatures>();

        cut.Find("[data-testid='priority-mechanisms-section']").Should().NotBeNull();
        cut.Find("[data-testid='toggle-mech-checkin-booking']").Should().NotBeNull();
        cut.Find("[data-testid='toggle-mech-staff-onboarding']").Should().NotBeNull();
    }

    [Fact(DisplayName = "PR6A-T5b: global OFF → tenant toggle disabled + tooltip")]
    public void T5b_Global_Off_Renders_Disabled_With_Tooltip()
    {
        RegisterTenantPath(priorityEnabled: true,
            new[]
            {
                State(PriorityMechanism.CheckinNfc, false),   // global OFF
                State(PriorityMechanism.CheckinBooking, true) // global ON
            });

        var cut = RenderComponent<ShopFeatures>();

        var nfcInput = cut.Find("[data-testid='toggle-mech-checkin-nfc'] input[type=checkbox]");
        nfcInput.HasAttribute("disabled").Should().BeTrue("global OFF → tenant không bật được (D-TGL1)");
        var nfcWrapper = cut.Find("[data-testid='toggle-mech-checkin-nfc'] .form-check");
        nfcWrapper.GetAttribute("title").Should().Contain("nền tảng");

        var bookingInput = cut.Find("[data-testid='toggle-mech-checkin-booking'] input[type=checkbox]");
        bookingInput.HasAttribute("disabled").Should().BeFalse("global ON → tenant tự quyết");
    }

    [Fact(DisplayName = "PR6A-T5c: Priority_Enabled=false → mechanism section ẩn")]
    public void T5c_Priority_Off_Hides_Section()
    {
        RegisterTenantPath(priorityEnabled: false,
            new[] { State(PriorityMechanism.CheckinNfc, true) });

        var cut = RenderComponent<ShopFeatures>();

        cut.FindAll("[data-testid='priority-mechanisms-section']").Should().BeEmpty();
    }

    [Fact(DisplayName = "PR6A-T6: SystemAdmin toggle write → SetMechanismAsync đúng mechanism + trạng thái đảo")]
    public void T6_Admin_Toggle_Writes_Global()
    {
        var api = new Mock<IPriorityMechanismsAdminApiClient>();
        api.Setup(a => a.GetMechanismsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PriorityMechanismStateModel>
            {
                new(PriorityMechanism.CheckinBooking, false, true, false, null, true, true, null, null),
                new(PriorityMechanism.VipTicket, true, false, true, null, false, false, null, null),
            });
        api.Setup(a => a.SetMechanismAsync(It.IsAny<PriorityMechanism>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        api.Setup(a => a.GetPlansAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PriorityPlanModel>());
        Services.AddSingleton(api.Object);

        var cut = RenderComponent<PriorityMechanisms>();

        // Flip CheckinBooking (global đang ON → write false)
        cut.Find("[data-testid='mechanism-toggle-CheckinBooking']").Click();

        api.Verify(a => a.SetMechanismAsync(PriorityMechanism.CheckinBooking, false, It.IsAny<CancellationToken>()), Times.Once);
    }
}
