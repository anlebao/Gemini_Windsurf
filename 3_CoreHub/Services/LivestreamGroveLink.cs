namespace VanAn.CoreHub.Services;

/// <summary>
/// LIVESTREAM SELLER UX (SRS_Livestream_SellerUX_v1.0 FR-UX1): Larix Grove deep-link builder.
/// Seller quét QR / tap link → Larix Broadcaster import sẵn connection (publish URL đã nhúng
/// secret) + encoder preset — không phải gõ rtmp:// hay stream key.
/// Spec: https://softvelum.com/larix/grove/ — larix://set/v1/?conn[][url]=...&enc[vid][*]=...
/// Pure/static — deterministic, 100% unit-testable.
/// </summary>
public static class LivestreamGroveLink
{
    /// <summary>Preset encoder khóa cứng v1 (seller không được chọn — O4):
    /// 720p · 30fps · 1500kbps · H.264 · keyframe 2s · ABR log-descend (mạng 4G yếu)
    /// · audio 128kbps stereo 48kHz.</summary>
    private static readonly (string Key, string Value)[] EncoderPreset =
    [
        ("enc[vid][res]", "1280x720"),
        ("enc[vid][fps]", "30"),
        ("enc[vid][bitrate]", "1500"),
        ("enc[vid][format]", "avc"),
        ("enc[vid][keyframe]", "2"),
        ("enc[vid][adaptiveBitrate]", "1"),
        ("enc[aud][bitrate]", "128"),
        ("enc[aud][channels]", "2"),
        ("enc[aud][samples]", "48000"),
    ];

    /// <summary>Build Grove deep-link từ publish URL (rtmp(s)://... đã nhúng ?secret=sk_).
    /// <paramref name="connName"/>: tên connection trong app (default "VanAn Live").</summary>
    /// <exception cref="ArgumentException">publishUrl rỗng hoặc không phải rtmp(s)://</exception>
    public static string BuildUrl(string publishUrl, string? connName = null)
    {
        if (string.IsNullOrWhiteSpace(publishUrl)
            || !(publishUrl.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase)
                 || publishUrl.StartsWith("rtmps://", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("publishUrl phải là rtmp(s):// URL.", nameof(publishUrl));
        }

        var name = string.IsNullOrWhiteSpace(connName) ? "VanAn Live" : connName.Trim();
        var parts = new List<string>(16)
        {
            Param("conn[][url]", publishUrl),
            Param("conn[][name]", name),
            Param("conn[][overwrite]", "on"),
            Param("conn[][active]", "on"),
            Param("conn[][mode]", "va"),
        };
        parts.AddRange(EncoderPreset.Select(p => Param(p.Key, p.Value)));
        return "larix://set/v1/?" + string.Join('&', parts);
    }

    private static string Param(string key, string value)
        => $"{key}={Uri.EscapeDataString(value)}";
}
