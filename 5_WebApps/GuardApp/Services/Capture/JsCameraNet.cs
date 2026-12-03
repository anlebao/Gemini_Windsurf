using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services.Capture;

/// <summary>Prod ICameraNet — bridge qua guard-camera-net.js (fetch/Image probe + snapshot).</summary>
public sealed class JsCameraNet(IJSRuntime js) : ICameraNet
{
    public async Task<CameraSupportInfo> GetSupportAsync(CancellationToken ct = default) =>
        await js.InvokeAsync<CameraSupportInfo>("vananGuardCam.support", ct);

    public async Task<ImageLoadResult> LoadImageAsync(
        string url, int timeoutMs, CancellationToken ct = default) =>
        await js.InvokeAsync<ImageLoadResult>("vananGuardCam.loadImage", ct, url, timeoutMs);

    public async Task<FetchProbeResult> FetchHeadAsync(
        string url, int timeoutMs, CancellationToken ct = default) =>
        await js.InvokeAsync<FetchProbeResult>("vananGuardCam.fetchHead", ct, url, timeoutMs);

    public async Task<FetchSnapshotResult> FetchBytesAsync(
        string url, int timeoutMs, CancellationToken ct = default) =>
        await js.InvokeAsync<FetchSnapshotResult>("vananGuardCam.fetchBytes", ct, url, timeoutMs);
}
