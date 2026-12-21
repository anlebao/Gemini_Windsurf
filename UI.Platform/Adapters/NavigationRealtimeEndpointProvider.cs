using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using VanAn.UI.Platform.Core.Interfaces;

namespace VanAn.UI.Platform.Adapters;

/// <summary>
/// Realtime Platform P4 (F4): default <see cref="IRealtimeEndpointProvider"/> — resolves the Gateway
/// base URL from configuration first, then falls back to deriving it from the current app origin
/// (see <see cref="RealtimeEndpointUrls"/>).
///
/// 2026-12-21 (chat bug): same-origin derivation only works when the host's nginx proxies
/// /api/realtime/ + /hubs/ → Gateway (true for KhachLink's inner nginx, NOT for ShopERP on
/// app2.* or custom domains — /api/ there belongs to ShopERP itself). Every host already carries
/// a correct Gateway:BaseUrl (internal on Blazor Server, public on WASM), so prefer it.
/// Resolution order: Realtime:GatewayBaseUrl → Gateway:BaseUrl → origin derivation.
/// </summary>
public class NavigationRealtimeEndpointProvider(NavigationManager navigation, IConfiguration? configuration = null) : IRealtimeEndpointProvider
{
    private readonly NavigationManager _navigation = navigation;
    private readonly IConfiguration? _configuration = configuration;

    public string GetGatewayBaseUrl()
    {
        var configured = _configuration?["Realtime:GatewayBaseUrl"];
        if (string.IsNullOrWhiteSpace(configured))
            configured = _configuration?["Gateway:BaseUrl"];
        return !string.IsNullOrWhiteSpace(configured)
            ? configured.TrimEnd('/')
            : RealtimeEndpointUrls.DeriveGatewayBaseUrl(_navigation.BaseUri);
    }

    public string GetMessagingHubUrl()
        => $"{GetGatewayBaseUrl().TrimEnd('/')}/hubs/messaging";

    public string GetTrackingHubUrl()
        => $"{GetGatewayBaseUrl().TrimEnd('/')}/hubs/tracking";
}
