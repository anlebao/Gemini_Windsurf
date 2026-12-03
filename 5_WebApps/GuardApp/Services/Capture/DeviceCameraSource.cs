using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services.Capture;

public sealed record CameraConstraints(string FacingMode, int Width, int Height);

public sealed record CaptureFrame(string Base64, int Width, int Height);

/// <summary>T1: bridge getUserMedia — fake trong test, JS trong prod.</summary>
public interface IDeviceCamera
{
    Task<bool> IsSupportedAsync(CancellationToken ct = default);
    Task StartAsync(string videoElementId, CameraConstraints constraints, CancellationToken ct = default);
    Task<CaptureFrame> CaptureAsync(
        string videoElementId, int maxDimension, double jpegQuality, CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
}

/// <summary>
/// T1: capture từ camera của thiết bị (getUserMedia, facing 'environment' — port từ
/// ShopERP guard-camera.js: exact → ideal fallback ở JS). Camera start lười — reuse
/// stream giữa các lần chụp trên cùng video element.
/// </summary>
public sealed class DeviceCameraSource(
    IDeviceCamera camera,
    string videoElementId,
    bool enabled = true) : ICaptureSource
{
    public const string DefaultFacing = "environment";
    private bool _started;

    public async Task<CaptureResult> CaptureAsync(CancellationToken ct = default)
    {
        if (!enabled)
            return new(false, null, CameraProbeCode.UnsupportedPlatform,
                "Device camera capture đang tắt.");

        if (!await camera.IsSupportedAsync(ct))
            return new(false, null, CameraProbeCode.UnsupportedPlatform,
                "getUserMedia không khả dụng trên thiết bị này.");

        try
        {
            if (!_started)
            {
                await camera.StartAsync(
                    videoElementId, new CameraConstraints(DefaultFacing, 1920, 1080), ct);
                _started = true;
            }

            var frame = await camera.CaptureAsync(videoElementId, 1024, 0.8, ct);
            return new(true, Convert.FromBase64String(frame.Base64), null, null);
        }
        catch (Exception ex) when (ex is JSException or FormatException or InvalidOperationException)
        {
            return new(false, null, CameraProbeCode.Unreachable, ex.Message);
        }
    }
}

/// <summary>Prod IDeviceCamera — bridge qua guard-device-camera.js.</summary>
public sealed class JsDeviceCamera(IJSRuntime js) : IDeviceCamera
{
    public async Task<bool> IsSupportedAsync(CancellationToken ct = default) =>
        await js.InvokeAsync<bool>("vananGuardDeviceCam.isSupported", ct);

    public async Task StartAsync(
        string videoElementId, CameraConstraints constraints, CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardDeviceCam.start", ct,
            videoElementId, constraints.FacingMode, constraints.Width, constraints.Height);

    public async Task<CaptureFrame> CaptureAsync(
        string videoElementId, int maxDimension, double jpegQuality, CancellationToken ct = default) =>
        await js.InvokeAsync<CaptureFrame>("vananGuardDeviceCam.capture", ct,
            videoElementId, maxDimension, jpegQuality);

    public async Task StopAsync(CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardDeviceCam.stop", ct);
}
