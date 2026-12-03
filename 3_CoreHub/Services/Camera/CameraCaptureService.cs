using System.Diagnostics;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Services.Resilience;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Camera;

public class CameraCaptureService : ICameraCaptureService
{
    private readonly IParkingCameraRepository _cameras;
    private readonly ICameraProviderFactory _providerFactory;
    private readonly ICameraCredentialProtector _protector;
    private readonly ICircuitBreakerService _circuitBreaker;
    private readonly IR2StorageService _r2;
    private readonly ILogger<CameraCaptureService> _logger;
    private readonly IEdgeCaptureDispatcher? _dispatcher;

    public CameraCaptureService(
        IParkingCameraRepository cameras,
        ICameraProviderFactory providerFactory,
        ICameraCredentialProtector protector,
        ICircuitBreakerService circuitBreaker,
        IR2StorageService r2,
        ILogger<CameraCaptureService> logger,
        IEdgeCaptureDispatcher? dispatcher = null)
    {
        _cameras = cameras;
        _providerFactory = providerFactory;
        _protector = protector;
        _circuitBreaker = circuitBreaker;
        _r2 = r2;
        _logger = logger;
        _dispatcher = dispatcher;
    }

    public Task<CameraServiceResult> CaptureAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
        => ExecuteAsync(tenantId, cameraId, "parking", ct);

    public Task<CameraServiceResult> TestAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
        => ExecuteAsync(tenantId, cameraId, "parking-preview", ct);

    /// <summary>D1-D2: delivery packing evidence — cùng pipeline, key prefix tuỳ ý.</summary>
    public Task<CameraServiceResult> CaptureForAsync(
        Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct = default)
        => ExecuteAsync(tenantId, cameraId, keyPrefix, ct);

    private async Task<CameraServiceResult> ExecuteAsync(
        Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        var camera = await _cameras.GetByIdAsync(cameraId, tenantId, ct);
        if (camera is null)
            return CameraServiceResult.Fail(CameraErrorCodes.NotFound, "Camera not found");

        if (!camera.IsEnabled)
            return CameraServiceResult.Fail(CameraErrorCodes.Disabled, "Camera is disabled");

        CameraCaptureResult result;

        // B1: transport EdgeAgent → dispatch qua hub; credential KHÔNG ở cloud —
        // không decrypt, không gọi provider trực tiếp, không cần circuit breaker.
        if (camera.Transport == CameraTransport.EdgeAgent && _dispatcher is not null)
        {
            try
            {
                result = await _dispatcher.RequestCaptureAsync(
                    tenantId, camera.Id, TimeSpan.FromSeconds(8), ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Edge dispatcher threw cameraId={CameraId}", cameraId);
                camera.MarkHealth(false, CameraErrorCodes.AgentOffline, DateTime.UtcNow);
                await _cameras.SaveChangesAsync(ct);
                return CameraServiceResult.Fail(CameraErrorCodes.AgentOffline,
                    "Edge dispatcher error", (int)sw.ElapsedMilliseconds);
            }
        }
        else
        {
            // FR-CAM-15: circuit breaker per provider — không gọi provider khi open
            if (_circuitBreaker.IsOpen(camera.ProviderId))
                return CameraServiceResult.Fail(CameraErrorCodes.Disabled, "Provider circuit is open");

            ICameraProvider provider;
            try
            {
                provider = _providerFactory.CreateProvider(camera.ProviderId);
            }
            catch (ArgumentException)
            {
                return CameraServiceResult.Fail(CameraErrorCodes.Unsupported,
                    $"Provider '{camera.ProviderId}' is not registered");
            }

            // Decrypt credential — plaintext chỉ trong bộ nhớ, không log
            string? username, password;
            try
            {
                username = _protector.Unprotect(camera.UsernameCipher);
                password = _protector.Unprotect(camera.PasswordCipher);
            }
            catch (CameraCredentialException)
            {
                return CameraServiceResult.Fail(CameraErrorCodes.Unsupported,
                    "Stored credential cannot be decrypted");
            }

            var target = new CameraTarget(
                tenantId, camera.Id, camera.Endpoint,
                camera.SnapshotUrlTemplate, camera.ChannelId,
                username, password);

            try
            {
                result = await provider.CaptureAsync(target, ct);
            }
            catch (Exception ex)
            {
                // INV-CAM-04: provider throw vẫn được map — không propagate
                _logger.LogWarning(ex, "Camera provider threw cameraId={CameraId}", cameraId);
                _circuitBreaker.RecordFailure(camera.ProviderId);
                camera.MarkHealth(false, CameraErrorCodes.Unreachable, DateTime.UtcNow);
                await _cameras.SaveChangesAsync(ct);
                return CameraServiceResult.Fail(CameraErrorCodes.Unreachable,
                    "Provider error", (int)sw.ElapsedMilliseconds);
            }
        }

        if (!result.Success)
        {
            _circuitBreaker.RecordFailure(camera.ProviderId);
            camera.MarkHealth(false, result.ErrorCode, DateTime.UtcNow);
            await _cameras.SaveChangesAsync(ct);
            return CameraServiceResult.Fail(result.ErrorCode ?? CameraErrorCodes.Unreachable,
                result.ErrorMessage, result.LatencyMs);
        }

        // FR-CAM-14: service-level re-validate (không tin provider)
        var jpeg = result.JpegBytes!;
        if (!JpegValidator.IsJpeg(jpeg))
        {
            camera.MarkHealth(false, CameraErrorCodes.InvalidResponse, DateTime.UtcNow);
            await _cameras.SaveChangesAsync(ct);
            return CameraServiceResult.Fail(CameraErrorCodes.InvalidResponse,
                "Provider returned non-JPEG", result.LatencyMs);
        }
        if (jpeg.Length > JpegValidator.MaxBytes)
        {
            camera.MarkHealth(false, CameraErrorCodes.TooLarge, DateTime.UtcNow);
            await _cameras.SaveChangesAsync(ct);
            return CameraServiceResult.Fail(CameraErrorCodes.TooLarge,
                "Snapshot exceeds 2 MB", result.LatencyMs);
        }

        // FR-CAM-11: upload R2
        var key = $"{keyPrefix}/{tenantId}/{cameraId}/{Guid.NewGuid():N}.jpg";
        var uploaded = await _r2.UploadObjectAsync(
            key, Convert.ToBase64String(jpeg), "image/jpeg");
        if (!uploaded)
        {
            camera.MarkHealth(false, CameraErrorCodes.InvalidResponse, DateTime.UtcNow);
            await _cameras.SaveChangesAsync(ct);
            return CameraServiceResult.Fail(CameraErrorCodes.InvalidResponse,
                "Snapshot upload failed", result.LatencyMs);
        }

        _circuitBreaker.RecordSuccess(camera.ProviderId);
        camera.MarkHealth(true, null, DateTime.UtcNow);
        await _cameras.SaveChangesAsync(ct);
        return CameraServiceResult.Ok(key, result.LatencyMs);
    }
}
