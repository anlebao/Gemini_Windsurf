using VanAn.CoreHub.Services.Providers;
using VanAn.CoreHub.Services.Providers.EInvoice;
using VanAn.CoreHub.Services.Providers.POS;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>A0 retrofit: ProviderAttribute tách ra namespace Providers dùng chung.</summary>
public class ProviderAttributeTests
{
    [Fact]
    public void ProviderAttribute_StoresProviderId()
    {
        var attr = new ProviderAttribute("onvif");
        Assert.Equal("onvif", attr.ProviderId);
    }

    [Fact]
    public void ProviderAttribute_IsClassOnly()
    {
        var usage = typeof(ProviderAttribute)
            .GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Cast<AttributeUsageAttribute>()
            .Single();
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }

    [Fact]
    public void EInvoiceRegistry_AutoRegister_StillFindsViettelAndMisa()
    {
        var registry = new EInvoiceProviderRegistry();
        registry.AutoRegisterFromAssembly(typeof(ViettelEInvoiceProvider).Assembly);

        var ids = registry.GetRegisteredProviders().ToList();
        Assert.Contains("viettel", ids);
        Assert.Contains("misa", ids);
    }

    [Fact]
    public void POSRegistry_AutoRegister_StillFindsSapoAndKiotViet()
    {
        var registry = new POSProviderRegistry();
        registry.AutoRegisterFromAssembly(typeof(POSProviderRegistry).Assembly);

        var ids = registry.GetRegisteredProviders().ToList();
        Assert.Contains("sapo", ids);
        Assert.Contains("kiotviet", ids);
    }

    [Fact]
    public void ProviderAttribute_LivesInSharedNamespace()
    {
        Assert.Equal("VanAn.CoreHub.Services.Providers", typeof(ProviderAttribute).Namespace);
    }
}
