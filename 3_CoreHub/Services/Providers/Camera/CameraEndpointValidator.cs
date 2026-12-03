using System.Net;
using System.Net.Sockets;

namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>
/// Chỉ cho phép http(s) + host là IP literal trong dải private RFC1918
/// (10/8, 172.16/12, 192.168/16). Chặn: public, loopback, link-local
/// (169.254.169.254 = cloud metadata), multicast, hostname cần DNS.
/// </summary>
public class CameraEndpointValidator : ICameraEndpointValidator
{
    public bool IsAllowed(Uri uri, out string? reason)
    {
        reason = null;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = $"scheme '{uri.Scheme}' not allowed";
            return false;
        }

        if (!IPAddress.TryParse(uri.Host, out var ip))
        {
            reason = "host must be an IP literal";
            return false;
        }

        if (ip.AddressFamily != AddressFamily.InterNetwork)
        {
            reason = "only IPv4 private addresses allowed";
            return false;
        }

        var b = ip.GetAddressBytes();
        var allowed =
            b[0] == 10 ||
            (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
            (b[0] == 192 && b[1] == 168);

        if (!allowed)
            reason = $"address {ip} is not in private LAN range";

        return allowed;
    }
}
