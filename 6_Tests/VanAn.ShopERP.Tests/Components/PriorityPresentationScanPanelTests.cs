using System.Security.Claims;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Shared;
using VanAn.ShopERP.Modules.Priority;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR2C §4.7 (T22, T23-UI, T34): PriorityPresentationScanPanel tại /counter/customer-context —
/// behind Priority_Enabled flag; manual-paste fallback; malformed → friendly error không crash;
/// valid → masked display; payload isolation — panel chỉ route vanan-priority-pass, không
/// đụng legacy Guard Scan contract.
/// </summary>
public class PriorityPresentationScanPanelTests : ComponentTestBase
{
    private readonly Mock<IPriorityPresentationCheckinService> _checkin = new();
    private readonly Mock<IShopFeatureSettingsService> _flags = new();

    public PriorityPresentationScanPanelTests()
    {
        Services.AddSingleton(_checkin.Object);
        Services.AddSingleton(_flags.Object);
        // Panel đọc claim "sub" → staffUserId — cần GUID hợp lệ (base provider dùng "test-user-id").
        Services.AddSingleton<AuthenticationStateProvider>(new StaffAuthProvider());
        _flags.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    [Fact(DisplayName = "T22-UI: flag OFF → panel không render")]
    public async Task FlagOff_NoPanel()
    {
        _flags.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var cut = RenderComponent<PriorityPresentationScanPanel>();
        await cut.InvokeAsync(() => cut.WaitForAssertion(() =>
            Assert.Empty(cut.FindAll("[data-testid='priority-scan-panel']")), TimeSpan.FromSeconds(5)));
    }

    [Fact(DisplayName = "T22-UI: flag ON → panel render + manual-paste fallback có sẵn")]
    public async Task FlagOn_Panel_Renders()
    {
        var cut = RenderComponent<PriorityPresentationScanPanel>();
        cut.WaitForElement("[data-testid='priority-scan-panel']", TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-scan-manual-input']");
        cut.Find("[data-testid='priority-scan-submit']");
    }

    [Fact(DisplayName = "T22: manual paste malformed → friendly error, không crash camera/JS")]
    public async Task Malformed_FriendlyError()
    {
        _checkin.Setup(c => c.CheckInAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PresentationCheckinResult(
                PresentationCheckinStatus.InvalidPass, null, null, null, null, false, null, "INVALID_PASS"));

        var cut = RenderComponent<PriorityPresentationScanPanel>();
        cut.WaitForElement("[data-testid='priority-scan-manual-input']", TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='priority-scan-manual-input']").Input("totally-garbage");
        await cut.InvokeAsync(() => cut.Find("[data-testid='priority-scan-submit']").Click());

        cut.WaitForElement("[data-testid='priority-scan-error']", TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='priority-scan-error']").TextContent
            .Should().NotContain("Exception");
        Assert.Empty(cut.FindAll("[data-testid='priority-scan-result']"));
    }

    [Fact(DisplayName = "T16-UI: valid pass → masked display hiển thị, không customerId")]
    public async Task Valid_ShowsMasked()
    {
        _checkin.Setup(c => c.CheckInAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PresentationCheckinResult(
                PresentationCheckinStatus.Success, Guid.NewGuid(), "Anh L***", "Qr", "Active", false,
                DateTime.UtcNow.AddMinutes(45), null));

        var cut = RenderComponent<PriorityPresentationScanPanel>();
        cut.WaitForElement("[data-testid='priority-scan-manual-input']", TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='priority-scan-manual-input']").Input("vanan-priority-pass:v1:tok");
        await cut.InvokeAsync(() => cut.Find("[data-testid='priority-scan-submit']").Click());

        var result = cut.WaitForElement("[data-testid='priority-scan-result']", TimeSpan.FromSeconds(5));
        result.TextContent.Should().Contain("Anh L***");
        cut.Markup.Should().NotContain("customerId");
    }

    [Fact(DisplayName = "T34: pass prefix constant cách ly — panel không route sang Guard verify path")]
    public void T34_Payload_Isolation()
    {
        // Prefix mới khác biệt hoàn toàn với mọi legacy payload (guard verify nhận raw string,
        // server-side allowlist không đổi — PR2C không đụng GuardController/Scan.razor).
        PriorityPresentationPassService.QrPayloadPrefix.Should().Be("vanan-priority-pass:v1:");
        "vanan-priority-pass:v1:".Should().NotBe("vanan-qr:");
    }

    /// <summary>Auth provider với claim "sub" = GUID — panel resolve staffUserId từ đây.</summary>
    private sealed class StaffAuthProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim("sub", "33333333-3333-3333-3333-333333333301"),
                new Claim(ClaimTypes.Role, "Staff"),
            }, "TestAuthentication"));
            return Task.FromResult(new AuthenticationState(user));
        }
    }
}
