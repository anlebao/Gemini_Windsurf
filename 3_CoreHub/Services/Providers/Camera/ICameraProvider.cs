using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>A1: capabilities snapshot — tách Provider khỏi Transport.</summary>
public record CameraCapabilities(
    bool SupportsSnapshot,
    bool SupportsRtsp,
    bool SupportsOnvif,
    bool SupportsPtz,
    bool SupportsEventPush,
    bool RequiresCloudAccount,
    int MaxConcurrentStreams,
    int SnapshotLatencyMs,
    CameraTransport Transport);

/// <summary>
/// A1: mục tiêu capture — credential plaintext CHỈ trong bộ nhớ sau giải mã.
/// ToString redact password (INV-CAM-03).
/// </summary>
public sealed record CameraTarget(
    Guid TenantId,
    Guid CameraId,
    string Endpoint,
    string? SnapshotUrlTemplate,
    int? ChannelId,
    string? Username,
    string? Password)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append($"{nameof(TenantId)} = {TenantId}, ");
        builder.Append($"{nameof(CameraId)} = {CameraId}, ");
        builder.Append($"{nameof(Endpoint)} = {Endpoint}, ");
        builder.Append($"{nameof(SnapshotUrlTemplate)} = {SnapshotUrlTemplate}, ");
        builder.Append($"{nameof(ChannelId)} = {ChannelId}, ");
        builder.Append($"{nameof(Username)} = {Username}, ");
        builder.Append($"{nameof(Password)} = {(Password is null ? "null" : "***")}");
        return true;
    }
}

public record CameraCaptureResult(
    bool Success,
    byte[]? JpegBytes,
    string? ErrorCode,
    string? ErrorMessage,
    int LatencyMs,
    string ProviderId)
{
    public static CameraCaptureResult Ok(byte[] jpeg, int latencyMs, string providerId) =>
        new(true, jpeg, null, null, latencyMs, providerId);

    public static CameraCaptureResult Fail(string code, string message, int latencyMs, string providerId) =>
        new(false, null, code, message, latencyMs, providerId);
}

public record CameraTestResult(
    bool Reachable,
    bool SnapshotOk,
    int LatencyMs,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>
/// A1: camera provider contract — STATELESS (INV-CAM-06).
/// Provider không giữ field mutable per-camera; mọi input qua CameraTarget.
/// </summary>
public interface ICameraProvider
{
    string ProviderId { get; }
    string ProviderName { get; }
    CameraCapabilities Capabilities { get; }
    Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default);
    Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default);
}

/// <summary>INV-CAM-04: provider trả Fail, không throw cho lỗi nghiệp vụ.</summary>
public static class CameraErrorCodes
{
    public const string Disabled = "CAM_DISABLED";
    public const string NotFound = "CAM_NOT_FOUND";
    public const string Timeout = "CAM_TIMEOUT";
    public const string AuthFailed = "CAM_AUTH_FAILED";
    public const string Unreachable = "CAM_UNREACHABLE";
    public const string InvalidResponse = "CAM_INVALID_RESPONSE";
    public const string TooLarge = "CAM_TOO_LARGE";
    public const string SsrfBlocked = "CAM_SSRF_BLOCKED";
    public const string Unsupported = "CAM_UNSUPPORTED";
    // Sprint B (edge agent) — khai báo sớm để contract không phải sửa lần 2
    public const string AgentOffline = "CAM_AGENT_OFFLINE";
    public const string AgentTimeout = "CAM_AGENT_TIMEOUT";
    // Sprint D2 (video clip) — recorder/extractor error codes
    public const string ClipNoFootage = "CAM_CLIP_NO_FOOTAGE";
    public const string ClipUploadFailed = "CAM_CLIP_UPLOAD_FAILED";
    public const string RtspUnreachable = "CAM_RTSP_UNREACHABLE";
}
