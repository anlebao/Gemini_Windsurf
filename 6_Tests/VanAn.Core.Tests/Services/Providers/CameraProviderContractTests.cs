using Microsoft.Extensions.DependencyInjection;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services.Providers;

/// <summary>A1: contract + registry + factory tests.</summary>
public class CameraProviderContractTests
{
    private static CameraTarget Target(string endpoint = "http://cam.local/snap") =>
        new(Guid.NewGuid(), Guid.NewGuid(), endpoint, null, 1, "admin", "s3cret!");

    // ── Registry ──────────────────────────────────────────────

    [Fact]
    public void Registry_AutoRegister_FindsFakeCameraProvider()
    {
        var registry = new CameraProviderRegistry();
        registry.AutoRegisterFromAssembly(typeof(FakeCameraProvider).Assembly);

        Assert.True(registry.IsProviderRegistered("fake-cam"));
        Assert.Contains("fake-cam", registry.GetRegisteredProviders());
    }

    [Fact]
    public void Registry_AutoRegister_SkipsUndecoratedProvider()
    {
        var registry = new CameraProviderRegistry();
        registry.AutoRegisterFromAssembly(typeof(FakeCameraProvider).Assembly);

        Assert.False(registry.IsProviderRegistered("undecorated"));
    }

    [Fact]
    public void Registry_GetProviderType_Unknown_Throws()
    {
        var registry = new CameraProviderRegistry();
        Assert.Throws<ArgumentException>(() => registry.GetProviderType("nope"));
    }

    [Fact]
    public void Registry_RegisterProvider_RejectsNonProviderType()
    {
        var registry = new CameraProviderRegistry();
        Assert.Throws<ArgumentException>(() =>
            registry.RegisterProvider("bad", typeof(string)));
    }

    // ── Factory ───────────────────────────────────────────────

    private static ServiceProvider BuildServices(ICameraProviderRegistry? registry = null)
    {
        registry ??= new CameraProviderRegistry();
        registry.AutoRegisterFromAssembly(typeof(FakeCameraProvider).Assembly);

        var services = new ServiceCollection();
        services.AddSingleton(registry);
        services.AddSingleton<ICameraProviderRegistry>(registry);
        services.AddSingleton<ICameraProviderFactory, CameraProviderFactory>();
        // provider instances singleton theo INV-CAM-06
        services.AddSingleton<FakeCameraProvider>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Factory_CreateProvider_ReturnsSingletonInstance()
    {
        using var sp = BuildServices();
        var factory = sp.GetRequiredService<ICameraProviderFactory>();

        var a = factory.CreateProvider("fake-cam");
        var b = factory.CreateProvider("fake-cam");

        Assert.Same(a, b);
        Assert.Equal("fake-cam", a.ProviderId);
    }

    [Fact]
    public void Factory_CreateProvider_Unknown_Throws()
    {
        using var sp = BuildServices();
        var factory = sp.GetRequiredService<ICameraProviderFactory>();
        Assert.Throws<ArgumentException>(() => factory.CreateProvider("nope"));
    }

    [Fact]
    public void Factory_GetProviders_ReturnsMetadata()
    {
        using var sp = BuildServices();
        var factory = sp.GetRequiredService<ICameraProviderFactory>();

        var list = factory.GetProviders();
        var info = Assert.Single(list);
        Assert.Equal("fake-cam", info.ProviderId);
        Assert.Equal("Fake Camera (test)", info.ProviderName);
        Assert.Equal(CameraTransport.GatewayDirect, info.Capabilities.Transport);
        Assert.True(info.Capabilities.SupportsSnapshot);
    }

    // ── Contract ──────────────────────────────────────────────

    [Fact]
    public async Task CaptureAsync_Success_ReturnsJpegWithProviderId()
    {
        var provider = new FakeCameraProvider();
        var result = await provider.CaptureAsync(Target());

        Assert.True(result.Success);
        Assert.Equal(FakeCameraProvider.FakeJpeg, result.JpegBytes);
        Assert.Equal("fake-cam", result.ProviderId);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public async Task CaptureAsync_Failure_ReturnsFail_NotThrow()
    {
        var provider = new FakeCameraProvider();
        var result = await provider.CaptureAsync(Target("http://bad-cam/x"));

        Assert.False(result.Success);
        Assert.Equal(CameraErrorCodes.Unreachable, result.ErrorCode);
    }

    [Fact]
    public async Task TestAsync_ReturnsReachabilityResult()
    {
        var provider = new FakeCameraProvider();
        var result = await provider.TestAsync(Target());

        Assert.True(result.Reachable);
        Assert.True(result.SnapshotOk);
    }

    // ── INV-CAM-03: redaction ─────────────────────────────────

    [Fact]
    public void CameraTarget_ToString_RedactsPassword()
    {
        var target = Target();
        var text = target.ToString();

        Assert.Contains("admin", text);            // username visible
        Assert.DoesNotContain("s3cret!", text);    // password NEVER
        Assert.Contains("***", text);
    }

    [Fact]
    public void CameraTarget_ToString_NullPassword_ShowsNull()
    {
        var target = Target() with { Password = null };
        Assert.Contains("Password = null", target.ToString());
    }

    [Fact]
    public void CameraErrorCodes_DeclaresAgentCodesEarly()
    {
        Assert.Equal("CAM_AGENT_OFFLINE", CameraErrorCodes.AgentOffline);
        Assert.Equal("CAM_AGENT_TIMEOUT", CameraErrorCodes.AgentTimeout);
    }
}
