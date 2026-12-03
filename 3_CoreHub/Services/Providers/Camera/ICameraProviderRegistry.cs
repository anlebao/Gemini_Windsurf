using System.Reflection;

namespace VanAn.CoreHub.Services.Providers.Camera;

public interface ICameraProviderRegistry
{
    void RegisterProvider(string providerId, Type providerType);
    bool IsProviderRegistered(string providerId);
    Type GetProviderType(string providerId);
    IEnumerable<string> GetRegisteredProviders();
    void AutoRegisterFromAssembly(Assembly assembly);
}
