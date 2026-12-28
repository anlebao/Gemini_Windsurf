using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Components.Shared;
using VanAn.Shared.Services;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Services.Priority;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR-B: magic QR onboarding panel — sau khi tạo link, panel hiện QR encode magic URL
/// (auto-login không OTP) + badge khách mới. Polling theo subscription đã bỏ vì subscribe
/// xảy ra lúc consume phía khách — staff nhận tín hiệu qua Priority Inbox (auto check-in).
/// </summary>
public class PriorityOnboardingPanelTests : ComponentTestBase
{
    private Mock<IPriorityOnboardingGatewayClient> SetupPanel(bool isNewCustomer = true, bool featureOn = true)
    {
        // Feature flag ON.
        var mockSettings = new Mock<IShopFeatureSettingsService>();
        mockSettings.Setup(s => s.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(featureOn);
        Services.AddSingleton(mockSettings.Object);

        // C3: panel gate bằng mechanism StaffAssistedOnboarding — base default = OFF,
        // test này cần ON để panel render.
        var mockGate = new Mock<VanAn.CoreHub.Services.Priority.IPriorityMechanismGate>();
        mockGate.Setup(g => g.IsActiveAsync(
                It.IsAny<VanAn.Shared.Domain.PriorityMechanism>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        Services.AddSingleton(mockGate.Object);

        // Plans fetch qua GatewayInternal — 1 plan đủ để hiện nút.
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpFactory());

        // Onboarding client mock — magic contract.
        var mockClient = new Mock<IPriorityOnboardingGatewayClient>();
        mockClient.Setup(c => c.CreateOnboardingLinkAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OnboardingLinkResult(true, null, Guid.NewGuid(),
                "https://priority-demo.timlathay.com/priority/magic/tenant/token123", isNewCustomer, 1800));
        Services.AddSingleton(mockClient.Object);

        JSInterop.Mode = JSRuntimeMode.Loose;
        return mockClient;
    }

    private sealed class FakeHttpFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            var json = """[{"code":"vip-ticket-week","nameVi":"Vé tuần","priceVnd":50000,"durationDays":7}]""";
            var handler = new FakeHandler(json);
            return new HttpClient(handler) { BaseAddress = new Uri("http://gateway.test") };
        }

        private sealed class FakeHandler(string json) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
        }
    }

    [Fact(DisplayName = "PR-B-UI-T1: tạo link thành công → QR + magic URL + hướng dẫn auto-login hiện")]
    public async Task CreateLink_ShowsQrAndMagicUrl()
    {
        SetupPanel(isNewCustomer: true);
        var cut = RenderComponent<PriorityOnboardingPanel>();

        cut.Find("[data-testid='onboarding-phone']").Input("0901234567");
        cut.Find("[data-testid='onboarding-create-link']").Click();
        await Task.Delay(300);

        cut.WaitForAssertion(() =>
        {
            var qr = cut.Find("[data-testid='onboarding-qr-result']");
            qr.Should().NotBeNull();
            qr.TextContent.Should().Contain("tự đăng nhập");
            qr.TextContent.Should().Contain("/priority/magic/");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "PR-B-UI-T2: khách mới → badge 'Khách mới' hiện; khách quen thì không")]
    public async Task NewCustomer_Badge()
    {
        SetupPanel(isNewCustomer: true);
        var cut = RenderComponent<PriorityOnboardingPanel>();

        cut.Find("[data-testid='onboarding-phone']").Input("0901234567");
        cut.Find("[data-testid='onboarding-create-link']").Click();
        await Task.Delay(300);

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='onboarding-new-customer']").TextContent
                .Should().Contain("Khách mới");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "PR-B-UI-T3: khách quen (isNewCustomer=false) → không hiện badge khách mới")]
    public async Task ExistingCustomer_NoBadge()
    {
        SetupPanel(isNewCustomer: false);
        var cut = RenderComponent<PriorityOnboardingPanel>();

        cut.Find("[data-testid='onboarding-phone']").Input("0901234567");
        cut.Find("[data-testid='onboarding-create-link']").Click();
        await Task.Delay(300);

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='onboarding-qr-result']").Should().NotBeNull();
        }, TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='onboarding-new-customer']").Should().BeEmpty();
    }

    [Fact(DisplayName = "C3 regression: mechanism StaffAssistedOnboarding OFF → panel không render")]
    public async Task MechanismOff_PanelHidden()
    {
        // KHÔNG override gate — ComponentTestBase default IsActiveAsync=false (flag OFF).
        var mockSettings = new Mock<IShopFeatureSettingsService>();
        mockSettings.Setup(s => s.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        Services.AddSingleton(mockSettings.Object);
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpFactory());
        Services.AddSingleton(new Mock<IPriorityOnboardingGatewayClient>().Object);

        var cut = RenderComponent<PriorityOnboardingPanel>();
        await Task.Delay(300);

        cut.FindAll("[data-testid='priority-onboarding-panel']").Should().BeEmpty(
            "flag StaffAssistedOnboarding OFF phải ẩn toàn bộ panel (trước đây write-only)");
    }
}
