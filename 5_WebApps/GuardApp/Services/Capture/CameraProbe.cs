using System.Diagnostics;

namespace VanAn.GuardApp.Services.Capture;

/// <summary>
/// T2: probe 2 lớp — Image() (no-cors, chứng minh host + endpoint sống) và fetch() (bị CORS).
/// Phân loại lỗi theo SRS §5.2 để UI chỉ dẫn đúng cho owner.
/// </summary>
public interface ICameraNet
{
    Task<CameraSupportInfo> GetSupportAsync(CancellationToken ct = default);
    Task<ImageLoadResult> LoadImageAsync(string url, int timeoutMs, CancellationToken ct = default);
    Task<FetchProbeResult> FetchHeadAsync(string url, int timeoutMs, CancellationToken ct = default);
    Task<FetchSnapshotResult> FetchBytesAsync(string url, int timeoutMs, CancellationToken ct = default);
}

public sealed class CameraProbe(ICameraNet net)
{
    public const int DefaultTimeoutMs = 5000;

    public async Task<CameraProbeResult> ProbeAsync(string url, CancellationToken ct = default)
    {
        var support = await net.GetSupportAsync(ct);
        var uri = new Uri(url, UriKind.Absolute);

        // iOS Safari: không có LNA + mixed content chặn cứng http camera trên trang https.
        if (support.IsIos &&
            string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(support.PageScheme, "https", StringComparison.OrdinalIgnoreCase))
            return new(CameraProbeCode.MixedContentBlocked, null,
                "iOS chặn http camera trên trang https — dùng Tầng 1/3.");

        var sw = Stopwatch.StartNew();
        var fetch = await net.FetchHeadAsync(url, DefaultTimeoutMs, ct);
        sw.Stop();

        if (fetch.Outcome == FetchOutcome.Timeout)
            return new(CameraProbeCode.Timeout, null, null);

        if (fetch.Outcome == FetchOutcome.HttpError)
        {
            if (fetch.Status is 401 or 403)
                return new(CameraProbeCode.AuthFailed, sw.ElapsedMilliseconds,
                    $"HTTP {fetch.Status}");
            return new(CameraProbeCode.Unreachable, sw.ElapsedMilliseconds,
                $"HTTP {fetch.Status}");
        }

        if (fetch.Outcome == FetchOutcome.Ok)
            return IsJpeg(fetch.ContentType)
                ? new(CameraProbeCode.Ok, sw.ElapsedMilliseconds, null)
                : new(CameraProbeCode.InvalidResponse, sw.ElapsedMilliseconds,
                    $"Content-Type: {fetch.ContentType}");

        // fetch.TypeError — phân biệt CORS vs host chết bằng Image() no-cors.
        var image = await net.LoadImageAsync(url, DefaultTimeoutMs, ct);
        if (image.Loaded)
            return new(CameraProbeCode.CorsMissing, sw.ElapsedMilliseconds,
                "Camera thiếu Access-Control-Allow-Origin.");

        return string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
            ? new(CameraProbeCode.CertUntrusted, sw.ElapsedMilliseconds,
                "Self-signed cert — browser không cho fetch.")
            : new(CameraProbeCode.Unreachable, sw.ElapsedMilliseconds, null);
    }

    internal static bool IsJpeg(string? contentType) =>
        contentType is not null &&
        contentType.StartsWith("image/jpeg", StringComparison.OrdinalIgnoreCase);
}
