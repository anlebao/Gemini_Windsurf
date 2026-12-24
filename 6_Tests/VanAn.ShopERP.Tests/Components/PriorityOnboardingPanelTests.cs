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
/// M3 TDD: counter payment feedback — sau khi tạo link, panel poll trạng thái và hiện
/// "Khách đã thanh toán — VIP active" khi webhook activate, không cần hỏi khách.
/// </summary>
public class PriorityOnboardingPanelTests : ComponentTestBase
{
    private static readonly Guid Sub1 = Guid.Parse("50000000-0000-0000-0000-000000000001");

    private Mock<IPriorityOnboardingGatewayClient> SetupPanel(
        bool linkPaidImmediately = false, bool featureOn = true)
    {
        // Feature flag ON.
        var mockSettings = new Mock<IShopFeatureSettingsService>();
        mockSettings.Setup(s => s.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(featureOn);
        Services.AddSingleton(mockSettings.Object);

        // Plans fetch qua GatewayInternal — 1 plan đủ để hiện nút.
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpFactory());

        // Onboarding client mock.
        var mockClient = new Mock<IPriorityOnboardingGatewayClient>();
        mockClient.Setup(c => c.CreateOnboardingLinkAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OnboardingLinkResult(true, null, Guid.NewGuid(), Sub1, "https://pay.test/checkout/abc"));
        mockClient.Setup(c => c.GetLinkStatusAsync(Sub1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkStatusResult(true, linkPaidImmediately, linkPaidImmediately ? "Active" : "PendingPayment",
                linkPaidImmediately ? DateTime.UtcNow.AddDays(7) : null));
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

    [Fact(DisplayName = "M3-UI-T1: tạo link thành công → QR + chỉ báo đang chờ thanh toán hiện")]
    public async Task CreateLink_ShowsQrAndWaiting()
    {
        SetupPanel();
        var cut = RenderComponent<PriorityOnboardingPanel>();

        // Nhập SĐT + bấm tạo link.
        cut.Find("[data-testid='onboarding-phone']").Input("0901234567");
        cut.Find("[data-testid='onboarding-create-link']").Click();
        await Task.Delay(300);

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='onboarding-qr-result']").Should().NotBeNull();
            cut.Find("[data-testid='onboarding-payment-waiting']").TextContent
                .Should().Contain("Đang chờ khách thanh toán");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "M3-UI-T2: khách đã trả → panel hiện xác nhận VIP active, QR biến mất")]
    public async Task PaymentConfirmed_ShowsSuccess_HidesQr()
    {
        SetupPanel(linkPaidImmediately: true);
        var cut = RenderComponent<PriorityOnboardingPanel>();

        cut.Find("[data-testid='onboarding-phone']").Input("0901234567");
        cut.Find("[data-testid='onboarding-create-link']").Click();

        // Poll chạy mỗi 5s — chờ tối đa 12s để bắt confirmed state.
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='onboarding-payment-confirmed']").TextContent
                .Should().Contain("Khách đã thanh toán");
        }, TimeSpan.FromSeconds(12));
        cut.FindAll("[data-testid='onboarding-qr-result']").Should().BeEmpty("QR phải ẩn sau khi thanh toán xong");
    }
}
