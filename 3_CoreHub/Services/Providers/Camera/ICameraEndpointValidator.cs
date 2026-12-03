namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>
/// SSRF guard — validate mọi URI mà Gateway/agent sắp gọi (endpoint do tenant
/// nhập + snapshot URI do camera trả). A2 dùng trước; A4 tái dùng cho entity.
/// </summary>
public interface ICameraEndpointValidator
{
    /// <summary>true nếu URI được phép gọi. reason mô tả khi bị chặn.</summary>
    bool IsAllowed(Uri uri, out string? reason);
}
