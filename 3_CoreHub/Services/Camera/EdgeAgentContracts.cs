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

    /// <summary>
    /// D2: gửi ClipRequest tới agent → agent cắt clip từ ring buffer + PUT thẳng
    /// lên presigned R2 URL → trả metadata (mediaKey/bytes/errorCode).
    /// Clip KHÔNG đi qua SignalR. Agent cũ không hiểu method → bỏ qua (timeout).
    /// </summary>
    Task<EdgeClipResponse> RequestClipAsync(
        Guid tenantId, Guid cameraId, DateTime fromUtc, DateTime toUtc,
        string uploadUrl, TimeSpan timeout, CancellationToken ct = default);

    /// <summary>Hub chuyển clip response từ agent → complete pending TCS.</summary>
    void CompleteClipResponse(EdgeClipResponse response);
}

/// <summary>
/// D2: request cloud → agent cắt clip [fromUtc, toUtc] từ segment ring buffer.
/// uploadUrl = presigned R2 PUT (TTL ngắn, scope đúng key) — clip PUT thẳng lên
/// R2, KHÔNG qua hub. CHỈ chứa cameraId — không credential camera.
/// </summary>
public sealed record EdgeClipRequest(
    string CorrelationId,
    Guid CameraId,
    DateTime FromUtc,
    DateTime ToUtc,
    string UploadUrl);

/// <summary>
/// D2: response agent → cloud. Chỉ metadata (mediaKey nhẹ) — payload nặng đã
/// đi qua presigned PUT. errorCode là CAM_CLIP_* / CAM_AGENT_*.
/// </summary>
public sealed record EdgeClipResponse(
    string CorrelationId,
    bool Success,
    string? MediaKey,
    long Bytes,
    string? ErrorCode,
    int LatencyMs);
