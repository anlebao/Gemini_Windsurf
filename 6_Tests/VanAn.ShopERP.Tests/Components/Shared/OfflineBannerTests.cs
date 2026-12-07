using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using VanAn.ShopERP.Components.Shared;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Shared;

/// <summary>PA-9 (FR-8): WAN-offline banner visibility + live flip.</summary>
public class OfflineBannerTests : ComponentTestBase
{
    private sealed class StubConnectivity(bool online) : ICellConnectivity
    {
        public bool IsOnline { get; set; } = online;
        public DateTimeOffset? LastCheckUtc { get; set; }
        public event Action? Changed;
        public void Flip(bool online) { IsOnline = online; Changed?.Invoke(); }
    }

    [Fact(DisplayName = "PA-9: online → banner hidden")]
    public void Online_Hidden()
    {
        Services.AddSingleton<ICellConnectivity>(new StubConnectivity(true));
        var cut = RenderComponent<OfflineBanner>();

        cut.FindAll("[data-testid='offline-banner']").Should().BeEmpty();
    }

    [Fact(DisplayName = "PA-9: offline → banner visible with local-mode copy")]
    public void Offline_Visible()
    {
        Services.AddSingleton<ICellConnectivity>(new StubConnectivity(false));
        var cut = RenderComponent<OfflineBanner>();

        var banner = cut.Find("[data-testid='offline-banner']");
        banner.TextContent.Should().Contain("Mất kết nối trung tâm");
        banner.TextContent.Should().Contain("tự đồng bộ");
    }

    [Fact(DisplayName = "PA-9: connectivity flip → banner appears live")]
    public void Flip_AppearsLive()
    {
        var conn = new StubConnectivity(true);
        Services.AddSingleton<ICellConnectivity>(conn);
        var cut = RenderComponent<OfflineBanner>();

        conn.Flip(false);

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='offline-banner']").Should().NotBeNull());
    }
}
