namespace VanAn.CoreHub.Services.Providers.Camera.HttpSnapshot;

/// <summary>
/// A3: build URL snapshot từ endpoint + template.
/// Chỉ thay {host} {port} {channel} — TUYỆT ĐỐI không thay password vào URL
/// (URL bị log bởi proxy/HttpClient/camera).
/// </summary>
public static class SnapshotUrlBuilder
{
    /// <summary>
    /// endpoint = "http://192.168.1.64[:port]" (đã qua endpoint validator).
    /// template null/empty → dùng endpoint như URL đầy đủ.
    /// Template bắt đầu "/" → ghép vào origin; absolute → trả nguyên.
    /// </summary>
    /// <exception cref="ArgumentException">template chứa {password}/password=</exception>
    public static Uri Build(Uri endpoint, string? template, int? channelId)
    {
        if (string.IsNullOrWhiteSpace(template))
            return endpoint;

        if (template.Contains("{password}", StringComparison.OrdinalIgnoreCase)
            || template.Contains("password=", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Snapshot URL template must not contain password — use username/password fields");
        }

        var channel = channelId ?? 1;
        var resolved = template
            .Replace("{host}", endpoint.Host, StringComparison.OrdinalIgnoreCase)
            .Replace("{port}", endpoint.Port.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{channel}", channel.ToString(), StringComparison.OrdinalIgnoreCase);

        if (resolved.StartsWith('/'))
            return new Uri(endpoint.GetLeftPart(UriPartial.Authority) + resolved);

        if (Uri.TryCreate(resolved, UriKind.Absolute, out var abs))
            return abs;

        // template không bắt đầu "/" và không absolute → coi như path
        return new Uri(endpoint.GetLeftPart(UriPartial.Authority) + "/" + resolved);
    }
}
