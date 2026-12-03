using VanAn.CoreHub.Services.Providers.Camera;

namespace VanAn.CoreHub.Services.Camera;

/// <summary>
/// B1: request cloud → agent. CHỈ chứa cameraId — KHÔNG BAO GIỜ chứa endpoint,
/// username, password (credential camera ở lại edge — card §2, §6).
/// </summary>
public sealed record EdgeCaptureRequest(string CorrelationId, Guid CameraId);

/// <summary>
/// B1: response agent → cloud. JpegBase64 nullable khi fail; errorCode là CAM_*.
/// Response > 2 MB bị dispatcher từ chối → CAM_TOO_LARGE.
/// </summary>
public sealed record EdgeCaptureResponse(
    string CorrelationId,
    bool Success,
    string? JpegBase64,
    string? ErrorCode,
    int LatencyMs);

/// <summary>
/// B1: dispatch capture request tới edge agent qua SignalR hub, đợi response
/// theo correlationId. Singleton; impl ở Gateway (cần IHubContext).
/// </summary>
public interface IEdgeCaptureDispatcher
{
    /// <summary>Agent của tenant đang connected?</summary>
    bool HasAgent(Guid tenantId);

    /// <summary>Đăng ký connection (hub OnConnected sau khi auth OK).</summary>
    void RegisterAgent(Guid tenantId, string connectionId);

    /// <summary>Gỡ connection (hub OnDisconnected).</summary>
    void UnregisterAgent(string connectionId);

    /// <summary>
    /// Gửi CaptureRequest tới agent của tenant + đợi response.
    /// Agent offline → Fail(CAM_AGENT_OFFLINE); quá timeout → Fail(CAM_AGENT_TIMEOUT).
    /// </summary>
    Task<CameraCaptureResult> RequestCaptureAsync(
        Guid tenantId, Guid cameraId, TimeSpan timeout, CancellationToken ct = default);

    /// <summary>Hub chuyển response từ agent vào đây → complete pending TCS.</summary>
    void CompleteResponse(EdgeCaptureResponse response);
}
