namespace VanAn.CoreHub.Services.Camera;

public sealed record CameraServiceResult(
    bool Success,
    string? PhotoKey,
    string? ErrorCode,
    string? ErrorMessage,
    int LatencyMs)
{
    public static CameraServiceResult Ok(string photoKey, int latencyMs) =>
        new(true, photoKey, null, null, latencyMs);

    public static CameraServiceResult Fail(string code, string? message = null, int latencyMs = 0) =>
        new(false, null, code, message, latencyMs);
}

/// <summary>
/// A4: orchestrate capture — load camera tenant-scoped, decrypt credential,
/// circuit breaker, gọi provider, validate JPEG, upload R2, MarkHealth.
/// </summary>
public interface ICameraCaptureService
{
    /// <summary>Capture + upload evidence (`parking/` key). FR-CAM-11.</summary>
    Task<CameraServiceResult> CaptureAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default);

    /// <summary>Test kết nối — capture + upload preview (`parking-preview/` key, TTL 5' ở controller).</summary>
    Task<CameraServiceResult> TestAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default);

    /// <summary>D1-D2: capture + upload với key prefix tuỳ ý (`delivery-evidence/`...).</summary>
    Task<CameraServiceResult> CaptureForAsync(Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct = default);
}
