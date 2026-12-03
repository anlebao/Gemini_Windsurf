namespace VanAn.GuardApp.Services.Capture;

/// <summary>Foundation capture abstraction — T1 (device camera) và T3 (box) implement cùng contract.</summary>
public interface ICaptureSource
{
    Task<CaptureResult> CaptureAsync(CancellationToken ct = default);
}

/// <summary>
/// T2: chụp JPEG trực tiếp từ camera IP LAN bằng fetch() trong browser.
/// Credential (nếu QueryToken) đi vào URL camera — KHÔNG bao giờ gửi Gateway
/// (source này không nhận HttpClient — by construction).
/// </summary>
public sealed class BrowserSnapshotSource(
    ICameraNet net,
    CameraEndpoint endpoint,
    string? user,
    string? password,
    bool enabled = true) : ICaptureSource
{
    public async Task<CaptureResult> CaptureAsync(CancellationToken ct = default)
    {
        if (!enabled)
            return new(false, null, CameraProbeCode.UnsupportedPlatform,
                "BrowserDirect capture đang tắt.");

        var url = SnapshotUrlBuilder.ApplyAuth(
            SnapshotUrlBuilder.Build(endpoint.Template, endpoint), endpoint, user, password);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await net.FetchBytesAsync(url, CameraProbe.DefaultTimeoutMs, ct);
        sw.Stop();

        switch (r.Outcome)
        {
            case FetchOutcome.Timeout:
                return new(false, null, CameraProbeCode.Timeout, null);
            case FetchOutcome.HttpError:
                return new(false, null,
                    r.Status is 401 or 403 ? CameraProbeCode.AuthFailed : CameraProbeCode.Unreachable,
                    $"HTTP {r.Status}");
            case FetchOutcome.TypeError:
                // Phân loại chính xác qua probe (error path — chấp nhận thêm 1 roundtrip).
                var probe = await new CameraProbe(net).ProbeAsync(url, ct);
                return new(false, null, probe.Code, probe.Detail);
        }

        if (!CameraProbe.IsJpeg(r.ContentType))
            return new(false, null, CameraProbeCode.InvalidResponse,
                $"Content-Type: {r.ContentType}");

        if (string.IsNullOrEmpty(r.Base64))
            return new(false, null, CameraProbeCode.InvalidResponse, "Empty body");

        try
        {
            return new(true, Convert.FromBase64String(r.Base64), null, null);
        }
        catch (FormatException)
        {
            return new(false, null, CameraProbeCode.InvalidResponse, "Invalid base64 payload");
        }
    }
}
