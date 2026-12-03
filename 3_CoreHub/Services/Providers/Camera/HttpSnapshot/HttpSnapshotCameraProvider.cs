using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.Providers.Camera.HttpSnapshot;

/// <summary>
/// A3: provider `http-snapshot` — 1 HTTP GET → JPEG. Fallback vạn năng cho
/// camera có CGI/ISAPI nhưng không chuẩn ONVIF. Stateless.
/// </summary>
[Provider("http-snapshot")]
public class HttpSnapshotCameraProvider : ICameraProvider
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly ICameraEndpointValidator _endpointValidator;
    private readonly ILogger<HttpSnapshotCameraProvider> _logger;
    private readonly Func<CameraTarget, HttpClient> _clientFactory;

    public HttpSnapshotCameraProvider(
        ICameraEndpointValidator endpointValidator,
        ILogger<HttpSnapshotCameraProvider> logger)
        : this(endpointValidator, logger, DefaultClientFactory)
    {
    }

    /// <summary>ctor cho test — inject HttpClient giả.</summary>
    public HttpSnapshotCameraProvider(
        ICameraEndpointValidator endpointValidator,
        ILogger<HttpSnapshotCameraProvider> logger,
        Func<CameraTarget, HttpClient> clientFactory)
    {
        _endpointValidator = endpointValidator;
        _logger = logger;
        _clientFactory = clientFactory;
    }

    public string ProviderId => "http-snapshot";
    public string ProviderName => "HTTP Snapshot (CGI/ISAPI)";

    public CameraCapabilities Capabilities => new(
        SupportsSnapshot: true,
        SupportsRtsp: false,
        SupportsOnvif: false,
        SupportsPtz: false,
        SupportsEventPush: false,
        RequiresCloudAccount: false,
        MaxConcurrentStreams: 2,
        SnapshotLatencyMs: 800,
        Transport: VanAn.Shared.Domain.CameraTransport.EdgeAgent);

    public async Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (!Uri.TryCreate(target.Endpoint, UriKind.Absolute, out var endpoint))
            {
                return Fail(target, sw, CameraErrorCodes.SsrfBlocked,
                    "Endpoint rejected: invalid URI");
            }

            var endpointCheck = await _endpointValidator.ValidateAsync(endpoint, ct);
            if (!endpointCheck.IsValid)
            {
                return Fail(target, sw, CameraErrorCodes.SsrfBlocked,
                    $"Endpoint rejected: {endpointCheck.Reason}");
            }

            Uri snapUri;
            try
            {
                snapUri = SnapshotUrlBuilder.Build(
                    endpoint, target.SnapshotUrlTemplate, target.ChannelId);
            }
            catch (ArgumentException ex)
            {
                return Fail(target, sw, CameraErrorCodes.SsrfBlocked, ex.Message);
            }

            var snapCheck = await _endpointValidator.ValidateAsync(snapUri, ct);
            if (!snapCheck.IsValid)
            {
                return Fail(target, sw, CameraErrorCodes.SsrfBlocked,
                    $"Snapshot URL rejected: {snapCheck.Reason}");
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            using var client = _clientFactory(target);

            using var resp = await client.GetAsync(snapUri,
                HttpCompletionOption.ResponseHeadersRead, cts.Token);

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return Fail(target, sw, CameraErrorCodes.AuthFailed, "Authentication failed");
            if ((int)resp.StatusCode >= 300 && (int)resp.StatusCode < 400)
                return Fail(target, sw, CameraErrorCodes.InvalidResponse,
                    $"Unexpected redirect {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
                return Fail(target, sw, CameraErrorCodes.Unreachable,
                    $"HTTP {(int)resp.StatusCode}");

            // Đọc tối đa MaxBytes+1 — phát hiện vượt ngưỡng không tải hết
            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[JpegValidator.MaxBytes + 1];
            var total = 0;
            int read;
            while ((read = await stream.ReadAsync(
                       buffer.AsMemory(total, buffer.Length - total), cts.Token)) > 0)
            {
                total += read;
                if (total > JpegValidator.MaxBytes)
                    return Fail(target, sw, CameraErrorCodes.TooLarge, "Snapshot exceeds 2 MB");
            }

            var bytes = new byte[total];
            Buffer.BlockCopy(buffer, 0, bytes, 0, total);
            if (!JpegValidator.IsJpeg(bytes))
                return Fail(target, sw, CameraErrorCodes.InvalidResponse, "Response is not JPEG");

            return CameraCaptureResult.Ok(bytes,
                (int)sw.ElapsedMilliseconds, ProviderId);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(target, sw, CameraErrorCodes.Timeout, "Camera timed out after 5s");
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            return Fail(target, sw, CameraErrorCodes.AuthFailed, "Authentication failed");
        }
        catch (HttpRequestException)
        {
            return Fail(target, sw, CameraErrorCodes.Unreachable, "Camera unreachable");
        }
    }

    public async Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default)
    {
        var result = await CaptureAsync(target, ct);
        var reachable = result.Success
            || result.ErrorCode is not (CameraErrorCodes.Unreachable
                or CameraErrorCodes.SsrfBlocked
                or CameraErrorCodes.Timeout);
        return new CameraTestResult(reachable, result.Success,
            result.LatencyMs, result.ErrorCode, result.ErrorMessage);
    }

    private static HttpClient DefaultClientFactory(CameraTarget target)
    {
        var handler = new HttpClientHandler
        {
            Credentials = string.IsNullOrEmpty(target.Username)
                ? null
                : new NetworkCredential(target.Username, target.Password),
            PreAuthenticate = false,
            AllowAutoRedirect = false
        };
        return new HttpClient(handler) { Timeout = Timeout };
    }

    private CameraCaptureResult Fail(CameraTarget target, Stopwatch sw, string code, string message)
    {
        _logger.LogWarning("HTTP-snapshot capture failed cameraId={CameraId} code={Code}: {Message}",
            target.CameraId, code, message);
        return CameraCaptureResult.Fail(code, message, (int)sw.ElapsedMilliseconds, ProviderId);
    }
}
