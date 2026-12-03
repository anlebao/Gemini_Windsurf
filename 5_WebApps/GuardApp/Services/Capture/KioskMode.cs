using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services.Capture;

/// <summary>T1: bridge fullscreen + wake lock — fake trong test, JS trong prod.</summary>
public interface IKioskBridge
{
    Task EnterFullscreenAsync(CancellationToken ct = default);
    Task RequestWakeLockAsync(CancellationToken ct = default);
    Task ExitAsync(CancellationToken ct = default);
}

/// <summary>
/// T1: kiosk mode — fullscreen + screen wake lock (chống sleep khi gác cổng).
/// Enter cần user gesture (fullscreen API) — gọi từ button click, không auto-run.
/// </summary>
public sealed class KioskMode(IKioskBridge bridge)
{
    public bool IsActive { get; private set; }

    public async Task EnterAsync(CancellationToken ct = default)
    {
        await bridge.EnterFullscreenAsync(ct);
        await bridge.RequestWakeLockAsync(ct);
        IsActive = true;
    }

    public async Task ExitAsync(CancellationToken ct = default)
    {
        await bridge.ExitAsync(ct);
        IsActive = false;
    }
}

/// <summary>Prod bridge — vananGuardKiosk trong guard-device-camera.js.</summary>
public sealed class JsKioskBridge(IJSRuntime js) : IKioskBridge
{
    public async Task EnterFullscreenAsync(CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardKiosk.enterFullscreen", ct);

    public async Task RequestWakeLockAsync(CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardKiosk.requestWakeLock", ct);

    public async Task ExitAsync(CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardKiosk.exit", ct);
}
