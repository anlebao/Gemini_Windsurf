using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages.Settings;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR1D TDD — T39: ShopERP /settings/shop-features renders the Priority Network
/// pilot toggle (data-testid="toggle-priority"), binds + saves via the existing
/// IShopFeatureSettingsService path, and the change description labels it "Priority Network".
/// </summary>
public class ShopFeaturesPriorityToggleTests : ComponentTestBase
{
    private const string TenantGuid = "00000000-0000-0000-0000-000000000001";

    private Mock<IShopFeatureSettingsService> RegisterSettings(ShopFeatureSettingsDto? initial = null)
    {
        var dto = initial ?? new ShopFeatureSettingsDto();
        var mock = new Mock<IShopFeatureSettingsService>();
        mock.Setup(s => s.GetSettingsAsync(
                It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dto);
        mock.Setup(s => s.UpdateSettingsAsync(
                It.IsAny<Guid>(), It.IsAny<ShopFeatureSettingsDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ShopFeatureSettingsDto d, CancellationToken _) => d);
        mock.Setup(s => s.IsEnabledAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Services.AddSingleton<IShopFeatureSettingsService>(mock.Object);

        // Page injects IHttpClientFactory + TenantApiClient + CommerceModeApiClient
        // (SystemAdmin tenant-selector path only — never called on the tenant path).
        var stubFactory = new Mock<IHttpClientFactory>();
        stubFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new StubHandler()) { BaseAddress = new Uri("http://localhost") });
        // NOTE: resolving any service freezes the bUnit provider — construct the auth
        // provider directly instead of Services.GetService (SystemAdmin path never runs).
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
        return mock;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
    }

    [Fact(DisplayName = "T39a: trang settings render feature-row toggle-priority bind tới Priority_Enabled")]
    public void T39a_Page_Renders_Priority_Toggle()
    {
        RegisterSettings();

        var cut = RenderComponent<ShopFeatures>();

        var row = cut.Find("[data-testid='toggle-priority']");
        row.Should().NotBeNull();
        row.QuerySelector("#priority-enabled").Should().NotBeNull("switch checkbox bound to Priority_Enabled");
        row.TextContent.Should().Contain("Priority Network");
    }

    [Fact(DisplayName = "T39b: bật toggle + Lưu → UpdateSettingsAsync nhận DTO Priority_Enabled=true, mô tả thay đổi có 'Priority Network'")]
    public void T39b_Toggle_Save_Persists_And_Labels()
    {
        var initial = new ShopFeatureSettingsDto();
        var mock = RegisterSettings(initial);
        ShopFeatureSettingsDto? captured = null;
        mock.Setup(s => s.UpdateSettingsAsync(
                It.IsAny<Guid>(), It.IsAny<ShopFeatureSettingsDto>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, ShopFeatureSettingsDto, CancellationToken>((_, d, _) => captured = d)
            .ReturnsAsync((Guid _, ShopFeatureSettingsDto d, CancellationToken _) => d);

        var cut = RenderComponent<ShopFeatures>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='toggle-priority']"));

        cut.Find("#priority-enabled").Change(true);
        cut.Find("[data-testid='btn-save']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='alert-success']"));

        captured.Should().NotBeNull("save must round-trip the DTO through the existing service");
        captured!.Priority_Enabled.Should().BeTrue();
        captured.Kitchen_Workflow_Enabled.Should().Be(initial.Kitchen_Workflow_Enabled,
            "không đụng các toggle khác — chỉ Priority_Enabled thay đổi");

        var alert = cut.Find("[data-testid='alert-success']");
        alert.TextContent.Should().Contain("Priority Network",
            "DescribeChanges must label Priority_Enabled as 'Priority Network' — không fallback raw property name");
    }
}
