using Microsoft.Extensions.DependencyInjection;

namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>
/// A1: factory resolve provider qua DI — trả cùng singleton instance cho
/// cùng providerId (INV-CAM-06: provider stateless, singleton an toàn).
/// </summary>
public class CameraProviderFactory : ICameraProviderFactory
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ICameraProviderRegistry _registry;

    public CameraProviderFactory(
        IServiceProvider serviceProvider,
        ICameraProviderRegistry registry)
    {
        _serviceProvider = serviceProvider;
        _registry = registry;
    }

    public ICameraProvider CreateProvider(string providerId)
    {
        var providerType = _registry.GetProviderType(providerId);
        return (ICameraProvider)_serviceProvider.GetRequiredService(providerType);
    }

    public bool IsProviderRegistered(string providerId) =>
        _registry.IsProviderRegistered(providerId);

    public IReadOnlyList<CameraProviderInfo> GetProviders() =>
        _registry.GetRegisteredProviders()
            .Select(id => CreateProvider(id))
            .Select(p => new CameraProviderInfo(p.ProviderId, p.ProviderName, p.Capabilities))
            .ToList();
}
