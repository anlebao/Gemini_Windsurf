using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.GuardApp.Components.Pages;
using VanAn.GuardApp.Services;
using Xunit;

namespace VanAn.GuardApp.Tests;

/// <summary>F3/F4: Home redirect logic — token gate + unlock gate.</summary>
public class HomePageTests : TestContext
{
    private readonly Mock<IGuardAuthService> _auth = new();
    private readonly DeviceSession _device = new();

    public HomePageTests()
    {
        Services.AddLogging();
        Services.AddSingleton(_auth.Object);
        Services.AddSingleton(_device);
    }

    [Fact]
    public void Home_NoToken_RedirectsToPair()
    {
        _auth.Setup(a => a.HasTokenAsync()).ReturnsAsync(false);

        var cut = RenderComponent<Home>();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.EndsWith("/pair", nav.Uri));
    }

    [Fact]
    public void Home_WithTokenNotUnlocked_RedirectsToUnlock()
    {
        _auth.Setup(a => a.HasTokenAsync()).ReturnsAsync(true);

        var cut = RenderComponent<Home>();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.EndsWith("/unlock", nav.Uri));
    }

    [Fact]
    public void Home_Unlocked_RedirectsToIssue()
    {
        _auth.Setup(a => a.HasTokenAsync()).ReturnsAsync(true);
        _device.Set("device-token", Guid.NewGuid(), Guid.NewGuid());

        var cut = RenderComponent<Home>();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.EndsWith("/issue", nav.Uri));
    }
}
