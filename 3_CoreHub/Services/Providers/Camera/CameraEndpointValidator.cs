using System.Net;
using System.Net.Sockets;

namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>
/// A4 §6: scheme http(s) + userinfo rỗng + host là IP private
/// (CIDR trong config, default RFC1918 10/8 · 172.16/12 · 192.168/16).
/// Hostname → DNS resolve, check TẤT CẢ địa chỉ.
/// Chặn cứng: 127/8, 169.254/16, 0/8, multicast, IPv6 ::1 + fe80::/10.
/// </summary>
public class CameraEndpointValidator : ICameraEndpointValidator
{
    private static readonly string[] DefaultCidrs =
        { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" };

    private readonly (byte[] network, int prefix)[] _allowed;

    public CameraEndpointValidator(IEnumerable<string>? allowedCidrs = null)
    {
        _allowed = (allowedCidrs?.ToArray() is { Length: > 0 } c ? c : DefaultCidrs)
            .Select(ParseCidr).ToArray();
    }

    public async Task<CameraEndpointValidation> ValidateAsync(Uri uri, CancellationToken ct = default)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return Blocked($"scheme '{uri.Scheme}' not allowed");

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return Blocked("credentials in URL not allowed");

        if (string.IsNullOrWhiteSpace(uri.Host))
            return Blocked("host is empty");

        if (IPAddress.TryParse(uri.Host, out var literal))
            return CheckIp(literal);

        // Hostname → resolve DNS, check TẤT CẢ địa chỉ
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.Host, ct);
        }
        catch
        {
            return Blocked($"hostname '{uri.Host}' cannot be resolved");
        }

        if (addresses.Length == 0)
            return Blocked($"hostname '{uri.Host}' resolved to no address");

        foreach (var ip in addresses)
        {
            var check = CheckIp(ip);
            if (!check.IsValid)
                return Blocked($"hostname '{uri.Host}' resolves to {ip}: {check.Reason}");
        }

        return CameraEndpointValidation.Valid;
    }

    private CameraEndpointValidation CheckIp(IPAddress ip)
    {
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IsLoopback(ip))
                return Blocked("IPv6 loopback not allowed");
            var v6 = ip.GetAddressBytes();
            if (v6[0] == 0xFE && (v6[1] & 0xC0) == 0x80)
                return Blocked("IPv6 link-local not allowed");
            return Blocked("only IPv4 private addresses allowed");
        }

        var b = ip.GetAddressBytes();

        // Chặn cứng: loopback, link-local/metadata, 0/8, multicast
        if (b[0] == 127)
            return Blocked("loopback address not allowed");
        if (b[0] == 169 && b[1] == 254)
            return Blocked("link-local/metadata address not allowed");
        if (b[0] == 0)
            return Blocked("0.0.0.0/8 not allowed");
        if (b[0] >= 224)
            return Blocked("multicast/reserved address not allowed");

        return InAllowedRanges(b)
            ? CameraEndpointValidation.Valid
            : Blocked($"address {ip} is not in private LAN range");
    }

    private bool InAllowedRanges(byte[] ip)
    {
        foreach (var (network, prefix) in _allowed)
        {
            var fullBytes = prefix / 8;
            var bits = prefix % 8;
            var match = true;
            for (var i = 0; i < fullBytes && match; i++)
                match = ip[i] == network[i];
            if (match && bits > 0)
            {
                var mask = (byte)(0xFF << (8 - bits));
                match = (ip[fullBytes] & mask) == (network[fullBytes] & mask);
            }
            if (match) return true;
        }
        return false;
    }

    private static (byte[], int) ParseCidr(string cidr)
    {
        var parts = cidr.Split('/');
        var addr = IPAddress.Parse(parts[0]).GetAddressBytes();
        return (addr, int.Parse(parts[1]));
    }

    private static CameraEndpointValidation Blocked(string reason) =>
        new(false, CameraErrorCodes.SsrfBlocked, reason);
}
