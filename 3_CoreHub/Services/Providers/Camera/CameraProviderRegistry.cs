using System.Reflection;

namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>
/// A1: camera provider registry — auto-discovery qua [Provider("id")],
/// copy khuôn EInvoiceProviderRegistry. Singleton.
/// </summary>
public class CameraProviderRegistry : ICameraProviderRegistry
{
    private readonly Dictionary<string, Type> _providers = new();

    public void RegisterProvider(string providerId, Type providerType)
    {
        if (!typeof(ICameraProvider).IsAssignableFrom(providerType))
            throw new ArgumentException(
                $"Type {providerType.Name} does not implement ICameraProvider", nameof(providerType));

        _providers[providerId] = providerType;
    }

    public bool IsProviderRegistered(string providerId) => _providers.ContainsKey(providerId);

    public Type GetProviderType(string providerId)
    {
        if (!_providers.TryGetValue(providerId, out var providerType))
            throw new ArgumentException(
                $"Provider '{providerId}' is not registered", nameof(providerId));
        return providerType;
    }

    public IEnumerable<string> GetRegisteredProviders() => _providers.Keys;

    public void AutoRegisterFromAssembly(Assembly assembly)
    {
        var providerTypes = assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(ICameraProvider).IsAssignableFrom(t))
            .Where(t => t.GetCustomAttribute<ProviderAttribute>() != null);

        foreach (var providerType in providerTypes)
        {
            var attribute = providerType.GetCustomAttribute<ProviderAttribute>()!;
            RegisterProvider(attribute.ProviderId, providerType);
        }
    }
}
