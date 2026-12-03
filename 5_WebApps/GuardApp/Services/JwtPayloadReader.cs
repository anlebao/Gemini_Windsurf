using System.Text;
using System.Text.Json;

namespace VanAn.GuardApp.Services;

/// <summary>F4: đọc claim từ JWT payload (không validate — server validate khi gọi API).</summary>
public static class JwtPayloadReader
{
    public static bool TryRead(string token, out Guid deviceId, out Guid tenantId)
    {
        deviceId = Guid.Empty;
        tenantId = Guid.Empty;

        var parts = token.Split('.');
        if (parts.Length < 2) return false;

        try
        {
            var json = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            deviceId = ReadGuid(root, "device_id");
            tenantId = ReadGuid(root, "tenant_id");

            return deviceId != Guid.Empty && tenantId != Guid.Empty;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }
    }

    private static Guid ReadGuid(JsonElement root, string name) =>
        root.TryGetProperty(name, out var property) &&
        Guid.TryParse(property.GetString(), out var value)
            ? value
            : Guid.Empty;

    private static byte[] Base64UrlDecode(string input)
    {
        var value = input.Replace('-', '+').Replace('_', '/');

        value = (value.Length % 4) switch
        {
            2 => value + "==",
            3 => value + "=",
            _ => value
        };

        return Convert.FromBase64String(value);
    }
}
