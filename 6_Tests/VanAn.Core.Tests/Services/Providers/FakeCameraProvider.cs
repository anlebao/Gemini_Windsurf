using VanAn.CoreHub.Services.Providers;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.Shared.Domain;

namespace VanAn.Core.Tests.Services.Providers;

/// <summary>A1: fake provider trong test assembly — verify auto-discovery + contract.</summary>
[Provider("fake-cam")]
public class FakeCameraProvider : ICameraProvider
{
    public static readonly byte[] FakeJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02, 0xFF, 0xD9 };

    public string ProviderId => "fake-cam";
    public string ProviderName => "Fake Camera (test)";

    public CameraCapabilities Capabilities => new(
        SupportsSnapshot: true,
        SupportsRtsp: false,
        SupportsOnvif: false,
        SupportsPtz: false,
        SupportsEventPush: false,
        RequiresCloudAccount: false,
        MaxConcurrentStreams: 1,
        SnapshotLatencyMs: 50,
        Transport: CameraTransport.GatewayDirect);

    public Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default)
    {
        if (target.Endpoint.Contains("bad", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(CameraCaptureResult.Fail(
                CameraErrorCodes.Unreachable, "simulated unreachable", 5, ProviderId));
        return Task.FromResult(CameraCaptureResult.Ok(FakeJpeg, 10, ProviderId));
    }

    public Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default)
        => Task.FromResult(new CameraTestResult(Reachable: true, SnapshotOk: true, LatencyMs: 10, null, null));
}

/// <summary>Provider KHÔNG gắn [Provider] — registry phải bỏ qua.</summary>
public class UndecoratedCameraProvider : ICameraProvider
{
    public string ProviderId => "undecorated";
    public string ProviderName => "Undecorated";
    public CameraCapabilities Capabilities => new(true, false, false, false, false, false, 1, 1, CameraTransport.GatewayDirect);
    public Task<CameraCaptureResult> CaptureAsync(CameraTarget t, CancellationToken ct = default)
        => Task.FromResult(CameraCaptureResult.Ok(Array.Empty<byte>(), 0, ProviderId));
    public Task<CameraTestResult> TestAsync(CameraTarget t, CancellationToken ct = default)
        => Task.FromResult(new CameraTestResult(true, true, 0, null, null));
}
