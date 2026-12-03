namespace VanAn.GuardApp.Services.Capture;

/// <summary>
/// T2: build snapshot URL từ template + endpoint. Credential KHÔNG đặt trong template —
/// chỉ thêm qua <see cref="ApplyAuth"/> theo auth mode (tránh credential rơi vào path/log).
/// </summary>
public static class SnapshotUrlBuilder
{
    public const string GenericTemplate = "http://{host}:{port}/snapshot?ch={channel}";
    public const string HikvisionTemplate = "http://{host}:{port}/ISAPI/Streaming/channels/{channel}01/picture";
    public const string DahuaTemplate = "http://{host}:{port}/cgi-bin/snapshot.cgi?channel={channel}";

    public static readonly IReadOnlyDictionary<string, string> Presets =
        new Dictionary<string, string>
        {
            ["generic"] = GenericTemplate,
            ["hikvision"] = HikvisionTemplate,
            ["dahua"] = DahuaTemplate
        };

    public static string Build(string template, CameraEndpoint endpoint)
    {
        if (string.IsNullOrWhiteSpace(template))
            throw new ArgumentException("Snapshot URL template is required.", nameof(template));

        // Credential chỉ được đi qua ApplyAuth — template chứa placeholder credential bị reject
        // để tránh credential lọt vào nơi không kiểm soát (log, cache, screenshot URL).
        if (template.Contains("{user}", StringComparison.OrdinalIgnoreCase) ||
            template.Contains("{password}", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(
                "Credential placeholders are not allowed in snapshot templates — use auth mode instead.",
                nameof(template));

        if (string.IsNullOrWhiteSpace(endpoint.Host))
            throw new ArgumentException("Camera host is required.", nameof(endpoint));

        var url = template
            .Replace("{host}", endpoint.Host.Trim(), StringComparison.OrdinalIgnoreCase)
            .Replace("{port}", endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StringComparison.OrdinalIgnoreCase);

        if (url.Contains("{channel}", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(endpoint.Channel))
                throw new ArgumentException("Camera channel is required by this template.", nameof(endpoint));
            url = url.Replace("{channel}", Uri.EscapeDataString(endpoint.Channel.Trim()),
                StringComparison.OrdinalIgnoreCase);
        }

        return url;
    }

    /// <summary>Thêm credential vào query string theo auth mode (simple request — không preflight).</summary>
    public static string ApplyAuth(string url, CameraEndpoint endpoint, string? user, string? password)
    {
        if (endpoint.Auth == CameraAuthMode.Anonymous)
            return url;

        var separator = url.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return $"{url}{separator}user={Uri.EscapeDataString(user ?? string.Empty)}" +
               $"&password={Uri.EscapeDataString(password ?? string.Empty)}";
    }
}
