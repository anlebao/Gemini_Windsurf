using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Moq;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Components.Shared;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR3A (task_pr3a §6 T6): MeteringDenyGate deny-UX — khi CheckBalanceAsync trả Deny=true
/// thì content bị thay bằng alert "Hết hạn mức" + link nạp credit; Deny=false/null →
/// render con bình thường (fail-open G9). Dùng cho gate priority.membership ở /settings/priority.
/// </summary>
public class MeteringDenyGateTests : ComponentTestBase
{
    private void RegisterMetering(MeteringBalanceCheck? check)
    {
        var mock = new Mock<IMeteringClient>();
        mock.Setup(m => m.CheckBalanceAsync(
                It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<MeteringTenantAttributes?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(check);
        Services.AddSingleton<IMeteringClient>(mock.Object);
    }

    private IRenderedFragment RenderGate()
        => Render(builder =>
        {
            builder.OpenComponent<MeteringDenyGate>(0);
            builder.AddAttribute(1, nameof(MeteringDenyGate.ServiceCode), "priority.membership");
            builder.AddAttribute(2, nameof(MeteringDenyGate.ChildContent),
                (RenderFragment)(child => child.AddMarkupContent(0, "<p data-testid='inner'>content</p>")));
            builder.CloseComponent();
        });

    [Fact(DisplayName = "T6a: Deny=true → alert 'Hết hạn mức' + link nạp thay thế content")]
    public void Deny_RendersAlert()
    {
        RegisterMetering(new MeteringBalanceCheck(Balance: 12m, Required: 50m, Deny: true, AlertLevel: "critical"));

        var cut = RenderGate();

        cut.Find("[data-testid='metering-deny']").Should().NotBeNull();
        cut.Find("[data-testid='metering-deny-topup']").GetAttribute("href")
            .Should().Be("/wallet/phi-nen-tang");
        cut.FindAll("[data-testid='inner']").Should().BeEmpty("content bị che khi deny");
        cut.Markup.Should().Contain("50").And.Contain("12", "hiển thị required + balance");
    }

    [Fact(DisplayName = "T6b: Deny=false → render con bình thường")]
    public void Allow_RendersChild()
    {
        RegisterMetering(new MeteringBalanceCheck(Balance: 500m, Required: 50m, Deny: false, AlertLevel: null));

        var cut = RenderGate();

        cut.Find("[data-testid='inner']").Should().NotBeNull();
        cut.FindAll("[data-testid='metering-deny']").Should().BeEmpty();
    }

    [Fact(DisplayName = "T6c: metering unreachable (null check) → fail-open, render con")]
    public void Null_RendersChild()
    {
        RegisterMetering(check: null); // transport lỗi → CheckBalanceAsync trả null

        var cut = RenderGate();

        cut.Find("[data-testid='inner']").Should().NotBeNull();
    }
}
