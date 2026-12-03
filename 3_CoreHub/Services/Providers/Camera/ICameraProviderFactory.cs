namespace VanAn.CoreHub.Services.Providers.Camera;

public sealed record CameraProviderInfo(
    string ProviderId,
    string ProviderName,
    CameraCapabilities Capabilities);

public interface ICameraProviderFactory
{
    /// <summary>Resolve singleton provider instance theo providerId. FR-CAM-03: unknown → ArgumentException.</summary>
    ICameraProvider CreateProvider(string providerId);
    bool IsProviderRegistered(string providerId);
    /// <summary>FR-CAM-02: metadata các provider đã đăng ký.</summary>
    IReadOnlyList<CameraProviderInfo> GetProviders();
}
