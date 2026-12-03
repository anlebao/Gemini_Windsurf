namespace VanAn.CoreHub.Services.Providers;

/// <summary>
/// ProviderAttribute - Attribute for auto-registration of providers.
/// Shared across provider domains (POS, EInvoice, Camera) — A0 retrofit.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class ProviderAttribute : Attribute
{
    public string ProviderId { get; }

    public ProviderAttribute(string providerId)
    {
        ProviderId = providerId;
    }
}
