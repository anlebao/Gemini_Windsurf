using VanAn.CoreHub.Services;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// LIVESTREAM SELLER UX (SRS_Livestream_SellerUX_v1.0 §6): Larix Grove deep-link builder.
/// Spec: https://softvelum.com/larix/grove/ — larix://set/v1/?conn[][url]=...&enc[vid][*]=...
/// </summary>
public class LivestreamGroveLinkTests
{
    private const string PublishUrl = "rtmp://live.timlathay.com/live/11111111-2222-3333-4444-555555555555?secret=sk_ABC";

    // ── T1: build cơ bản ─────────────────────────────────────────

    [Fact(DisplayName = "T1a: prefix larix://set/v1/ + conn url encoded + name + overwrite/active/mode")]
    public void Build_Basic_ContainsAllConnParams()
    {
        var url = LivestreamGroveLink.BuildUrl(PublishUrl, "VanAn Live abc123");

        Assert.StartsWith("larix://set/v1/?", url);
        Assert.Contains($"conn[][url]={Uri.EscapeDataString(PublishUrl)}", url);
        Assert.Contains($"conn[][name]={Uri.EscapeDataString("VanAn Live abc123")}", url);
        Assert.Contains("conn[][overwrite]=on", url);
        Assert.Contains("conn[][active]=on", url);
        Assert.Contains("conn[][mode]=va", url);
    }

    [Fact(DisplayName = "T1b: conn url lộ plaintext sau khi decode — publishUrl nguyên vẹn")]
    public void Build_DecodeConnUrl_ReturnsOriginalPublishUrl()
    {
        var url = LivestreamGroveLink.BuildUrl(PublishUrl);
        var marker = "conn[][url]=";
        var start = url.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = url.IndexOf('&', start);
        var encoded = end < 0 ? url[start..] : url[start..end];
        Assert.Equal(PublishUrl, Uri.UnescapeDataString(encoded));
    }

    // ── T2: preset khóa cứng ─────────────────────────────────────

    [Fact(DisplayName = "T2: encoder preset 720p/30fps/1500k/avc/keyframe2/ABR + audio 128/2ch/48k")]
    public void Build_ContainsLockedPreset()
    {
        var url = LivestreamGroveLink.BuildUrl(PublishUrl);

        Assert.Contains("enc[vid][res]=1280x720", url);
        Assert.Contains("enc[vid][fps]=30", url);
        Assert.Contains("enc[vid][bitrate]=1500", url);
        Assert.Contains("enc[vid][format]=avc", url);
        Assert.Contains("enc[vid][keyframe]=2", url);
        Assert.Contains("enc[vid][adaptiveBitrate]=1", url);
        Assert.Contains("enc[aud][bitrate]=128", url);
        Assert.Contains("enc[aud][channels]=2", url);
        Assert.Contains("enc[aud][samples]=48000", url);
    }

    // ── T3: encode round-trip ký tự đặc biệt ─────────────────────

    [Fact(DisplayName = "T3: secret chứa ký tự đặc biệt (+, &, =, unicode) — encode an toàn")]
    public void Build_SpecialChars_RoundTrips()
    {
        var nasty = "rtmp://live.timlathay.com/live/x?secret=sk_+a&b=cả";
        var url = LivestreamGroveLink.BuildUrl(nasty);
        var marker = "conn[][url]=";
        var start = url.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = url.IndexOf('&', start);
        var encoded = end < 0 ? url[start..] : url[start..end];
        Assert.Equal(nasty, Uri.UnescapeDataString(encoded));
    }

    // ── T4: connName default + unicode ───────────────────────────

    [Fact(DisplayName = "T4a: connName null/empty → default 'VanAn Live'")]
    public void Build_NullName_UsesDefault()
    {
        var url = LivestreamGroveLink.BuildUrl(PublishUrl, null);
        Assert.Contains($"conn[][name]={Uri.EscapeDataString("VanAn Live")}", url);
        var url2 = LivestreamGroveLink.BuildUrl(PublishUrl, "  ");
        Assert.Contains($"conn[][name]={Uri.EscapeDataString("VanAn Live")}", url2);
    }

    [Fact(DisplayName = "T4b: connName unicode/space → encoded")]
    public void Build_UnicodeName_Encoded()
    {
        var url = LivestreamGroveLink.BuildUrl(PublishUrl, "Vạn An Café");
        Assert.Contains($"conn[][name]={Uri.EscapeDataString("Vạn An Café")}", url);
    }

    // ── T5: guard ────────────────────────────────────────────────

    [Theory(DisplayName = "T5: publishUrl rỗng hoặc không phải rtmp(s):// → ArgumentException")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://live.timlathay.com/live/x")]
    [InlineData("live.timlathay.com/live/x")]
    public void Build_InvalidPublishUrl_Throws(string? bad)
    {
        Assert.Throws<ArgumentException>(() => LivestreamGroveLink.BuildUrl(bad!));
    }

    [Fact(DisplayName = "T5b: rtmps:// cũng hợp lệ")]
    public void Build_Rtmps_Ok()
    {
        var pub = "rtmps://live.timlathay.com/live/x?secret=sk_1";
        var url = LivestreamGroveLink.BuildUrl(pub);
        Assert.Contains($"conn[][url]={Uri.EscapeDataString(pub)}", url);
    }
}
