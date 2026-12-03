using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.GuardApp.Components.Pages;
using VanAn.GuardApp.Services;
using Xunit;

namespace VanAn.GuardApp.Tests;

/// <summary>F3: Pair page validation + pairing flow.</summary>
public class PairPageTests : TestContext
{
    private readonly Mock<IGuardAuthService> _auth = new();

    public PairPageTests()
    {
        Services.AddLogging();
        Services.AddSingleton(_auth.Object);
    }

    private IRenderedComponent<Pair> RenderPair() => RenderComponent<Pair>();

    private static void Fill(IRenderedComponent<Pair> cut, string deviceId, string key, string pin)
    {
        cut.Find("#deviceId").Input(deviceId);
        cut.Find("#pairingKey").Input(key);
        cut.Find("#pin").Input(pin);
    }

    [Fact]
    public void Pair_InvalidDeviceId_ShowsValidation()
    {
        var cut = RenderPair();
        Fill(cut, "not-a-guid", "key", "1234");

        cut.Find("button.vanan-button").Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("Device ID không hợp lệ", cut.Find(".vanan-alert__message").TextContent));
    }

    [Fact]
    public void Pair_EmptyPairingKey_ShowsValidation()
    {
        var cut = RenderPair();
        Fill(cut, Guid.NewGuid().ToString(), " ", "1234");

        cut.Find("button.vanan-button").Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("pairing key", cut.Find(".vanan-alert__message").TextContent));
    }

    [Fact]
    public void Pair_ShortPin_ShowsValidation()
    {
        var cut = RenderPair();
        Fill(cut, Guid.NewGuid().ToString(), "key", "12");

        cut.Find("button.vanan-button").Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("PIN phải có ít nhất 4", cut.Find(".vanan-alert__message").TextContent));
    }

    [Fact]
    public void Pair_Success_NavigatesHome()
    {
        var deviceId = Guid.NewGuid();
        _auth.Setup(a => a.PairAsync(deviceId, "key", "1234")).Returns(Task.CompletedTask);

        var cut = RenderPair();
        Fill(cut, deviceId.ToString(), "key", "1234");

        cut.Find("button.vanan-button").Click();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.EndsWith("/", nav.Uri));
        _auth.Verify(a => a.PairAsync(deviceId, "key", "1234"), Times.Once);
    }

    [Fact]
    public void Pair_ApiError_ShowsMessage()
    {
        var deviceId = Guid.NewGuid();
        _auth.Setup(a => a.PairAsync(deviceId, "bad-key", "1234"))
            .ThrowsAsync(new InvalidOperationException("Invalid pairing key."));

        var cut = RenderPair();
        Fill(cut, deviceId.ToString(), "bad-key", "1234");

        cut.Find("button.vanan-button").Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("Invalid pairing key.", cut.Find(".vanan-alert__message").TextContent));
    }
}
