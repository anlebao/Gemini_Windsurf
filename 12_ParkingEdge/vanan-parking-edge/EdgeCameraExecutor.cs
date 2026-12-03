using System.Diagnostics;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;

namespace VanAn.ParkingEdge;

/// <summary>
/// B1: phần capture thuần — test được không cần SignalR. Map cameraId →
/// CameraTarget local → provider.CaptureAsync → EdgeCaptureResponse.
/// Provider throw vẫn được map (không propagate), giống CameraCaptureService.
/// </summary>
public sealed class EdgeCameraExecutor
{
    private readonly CameraMap _map;
    private readonly ICameraProviderFactory _providerFactory;
    private readonly ILogger<EdgeCameraExecutor> _logger;

    public EdgeCameraExecutor(
        CameraMap map,
        ICameraProviderFactory providerFactory,
        ILogger<EdgeCameraExecutor> logger)
    {
        _map = map;
        _providerFactory = providerFactory;
        _logger = logger;
    }

    public async Task<EdgeCaptureResponse> ExecuteAsync(
        EdgeCaptureRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        var providerId = _map.GetProviderId(request.CameraId);
        var target = _map.GetTarget(request.CameraId);
        if (providerId is null || target is null)
            return new EdgeCaptureResponse(request.CorrelationId, false, null,
                CameraErrorCodes.Unsupported, 0);

        ICameraProvider provider;
        try
        {
            provider = _providerFactory.CreateProvider(providerId);
        }
        catch (ArgumentException)
        {
            return new EdgeCaptureResponse(request.CorrelationId, false, null,
                CameraErrorCodes.Unsupported, (int)sw.ElapsedMilliseconds);
        }

        try
        {
            var result = await provider.CaptureAsync(target, ct);
            var latency = (int)sw.ElapsedMilliseconds;
            if (!result.Success)
                return new EdgeCaptureResponse(request.CorrelationId, false, null,
                    result.ErrorCode ?? CameraErrorCodes.Unreachable, latency);

            return new EdgeCaptureResponse(request.CorrelationId, true,
                Convert.ToBase64String(result.JpegBytes!), null, latency);
        }
        catch (Exception ex)
        {
            // Không log target (chứa redacted password thôi nhưng tránh luôn)
            _logger.LogWarning(ex, "Edge capture failed cameraId={CameraId}", request.CameraId);
            return new EdgeCaptureResponse(request.CorrelationId, false, null,
                CameraErrorCodes.Unreachable, (int)sw.ElapsedMilliseconds);
        }
    }
}
