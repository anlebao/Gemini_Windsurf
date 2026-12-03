namespace VanAn.CoreHub.Services.Providers.Camera;

public sealed record CameraEndpointValidation(bool IsValid, string? ErrorCode, string? Reason)
{
    public static readonly CameraEndpointValidation Valid = new(true, null, null);
}

/// <summary>
/// SSRF guard (A4 §6) — validate mọi URI mà Gateway/agent sắp gọi:
/// endpoint do tenant nhập + snapshot URI do camera trả.
/// </summary>
public interface ICameraEndpointValidator
{
    /// <summary>Async: IP literal check trực tiếp, hostname → DNS resolve rồi check tất cả IP.</summary>
    Task<CameraEndpointValidation> ValidateAsync(Uri uri, CancellationToken ct = default);
}
