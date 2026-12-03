namespace VanAn.CoreHub.Services.Providers.Camera.HttpSnapshot;

/// <summary>A3: preset URL theo hãng. Placeholder: {host} {port} {channel}.</summary>
public static class SnapshotPresets
{
    /// <summary>Hikvision ISAPI: channel 1 → channels/101/picture.</summary>
    public const string Hikvision = "/ISAPI/Streaming/channels/{channel}01/picture";

    /// <summary>Dahua CGI: channel n → ?channel=n.</summary>
    public const string Dahua = "/cgi-bin/snapshot.cgi?channel={channel}";

    public static string? TryGetPreset(string presetId) => presetId switch
    {
        "hikvision" => Hikvision,
        "dahua" => Dahua,
        _ => null
    };
}
