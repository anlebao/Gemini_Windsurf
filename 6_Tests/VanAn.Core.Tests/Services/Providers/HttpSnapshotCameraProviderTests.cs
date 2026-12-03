using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Services.Providers.Camera.HttpSnapshot;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services.Providers;

public class HttpSnapshotCameraProviderTests
{
    private static readonly byte[] GoodJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 0xFF, 0xD9 };
    private const string Endpoint = "http://192.168.1.64";

    private static CameraTarget Target(
        string endpoint = Endpoint, string? template = null, int? channel = 1) =>
        new(Guid.NewGuid(), Guid.NewGuid(), endpoint, template, channel, "admin", "cam-pw-77");

    private static HttpSnapshotCameraProvider Provider(
        Func<HttpRequestMessage, HttpResponseMessage> handler,
        List<HttpRequestMessage>? captured = null,
        bool digestEmulation = false)
    {
        var inner = new RecordingHandler(handler, captured);
        HttpMessageHandler h = digestEmulation ? new DigestEmulatingHandler(inner) : inner;
        return new HttpSnapshotCameraProvider(
            new CameraEndpointValidator(),
            NullLogger<HttpSnapshotCameraProvider>.Instance,
            _ => new HttpClient(h, disposeHandler: false));
    }

    private static HttpResponseMessage Jpeg(byte[]? bytes = null) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes ?? GoodJpeg) };

    // ── Builder / presets ─────────────────────────────────────

    [Fact]
    public void Builder_GenericTemplate_SubstitutesHostAndChannel()
    {
        var uri = SnapshotUrlBuilder.Build(
            new Uri(Endpoint), "/snap.cgi?ch={channel}&h={host}", 2);
        Assert.Equal("http://192.168.1.64/snap.cgi?ch=2&h=192.168.1.64", uri.ToString());
        Assert.DoesNotContain("{", uri.ToString());
    }

    [Fact]
    public void Builder_HikvisionPreset_ProducesIsapiPath()
    {
        var uri = SnapshotUrlBuilder.Build(new Uri(Endpoint), SnapshotPresets.Hikvision, 1);
        Assert.Equal("http://192.168.1.64/ISAPI/Streaming/channels/101/picture", uri.ToString());
    }

    [Fact]
    public void Builder_DahuaPreset_ProducesCgiPath()
    {
        var uri = SnapshotUrlBuilder.Build(new Uri(Endpoint), SnapshotPresets.Dahua, 1);
        Assert.Equal("http://192.168.1.64/cgi-bin/snapshot.cgi?channel=1", uri.ToString());
    }

    [Fact]
    public void Builder_TemplateWithPassword_IsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            SnapshotUrlBuilder.Build(new Uri(Endpoint), "/snap.cgi?password={password}", 1));
        Assert.Throws<ArgumentException>(() =>
            SnapshotUrlBuilder.Build(new Uri(Endpoint), "/snap.cgi?password=x", 1));
    }

    // ── Capture flow ──────────────────────────────────────────

    [Fact]
    public async Task Capture_HappyPath_ReturnsJpeg()
    {
        var provider = Provider(_ => Jpeg());
        var result = await provider.CaptureAsync(Target(template: SnapshotPresets.Hikvision));

        Assert.True(result.Success);
        Assert.Equal(GoodJpeg, result.JpegBytes);
        Assert.Equal("http-snapshot", result.ProviderId);
    }

    [Fact]
    public async Task Capture_DigestChallenge_RetriesWithCredentials()
    {
        var captured = new List<HttpRequestMessage>();
        var provider = Provider(req =>
            req.Headers.Authorization is null
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Headers = { { "WWW-Authenticate", "Digest realm=\"cam\", nonce=\"abc\"" } }
                }
                : Jpeg(),
            captured, digestEmulation: true);

        var result = await provider.CaptureAsync(Target(template: "/snap"));

        Assert.True(result.Success);
        Assert.Equal(2, captured.Count);
        Assert.Null(captured[0].Headers.Authorization);
        Assert.NotNull(captured[1].Headers.Authorization);
    }

    [Fact]
    public async Task Capture_401_ReturnsAuthFailed()
    {
        var provider = Provider(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.AuthFailed, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_403_ReturnsAuthFailed()
    {
        var provider = Provider(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.AuthFailed, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_Timeout_ReturnsTimeout_NoThrow()
    {
        var provider = Provider(_ => throw new TaskCanceledException("timeout"));
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.Timeout, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_DnsFailure_ReturnsUnreachable()
    {
        var provider = Provider(_ => throw new HttpRequestException("DNS failed"));
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.Unreachable, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_HtmlErrorPage_ReturnsInvalidResponse()
    {
        var provider = Provider(_ => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("<html>login</html>", Encoding.UTF8, "text/html") });
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.InvalidResponse, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_PngBytes_ReturnsInvalidResponse()
    {
        var provider = Provider(_ => Jpeg(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.InvalidResponse, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_3Mb_ReturnsTooLarge()
    {
        var big = new byte[3 * 1024 * 1024];
        big[0] = 0xFF; big[1] = 0xD8; big[2] = 0xFF;
        var provider = Provider(_ => Jpeg(big));
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.TooLarge, result.ErrorCode);
    }

    [Fact]
    public async Task Capture_302Redirect_IsNotFollowed()
    {
        var hits = 0;
        var provider = Provider(req =>
        {
            hits++;
            return new HttpResponseMessage(HttpStatusCode.Found)
            { Headers = { Location = new Uri("http://10.0.0.9/other") } };
        });
        var result = await provider.CaptureAsync(Target(template: "/snap"));
        Assert.Equal(CameraErrorCodes.InvalidResponse, result.ErrorCode);
        Assert.Equal(1, hits); // không follow redirect
    }

    [Fact]
    public void Capabilities_AreCorrect()
    {
        var provider = Provider(_ => Jpeg());
        Assert.True(provider.Capabilities.SupportsSnapshot);
        Assert.False(provider.Capabilities.SupportsOnvif);
        Assert.False(provider.Capabilities.SupportsRtsp);
        Assert.Equal(2, provider.Capabilities.MaxConcurrentStreams);
    }

    [Fact]
    public async Task Capture_Password_NotInUrl_NotInError()
    {
        var captured = new List<HttpRequestMessage>();
        var provider = Provider(_ => Jpeg(), captured);
        var result = await provider.CaptureAsync(Target(template: "/snap?u=admin"));

        var url = captured.Single().RequestUri!.ToString();
        Assert.DoesNotContain("cam-pw-77", url);
        Assert.DoesNotContain("cam-pw-77", result.ErrorMessage ?? "");
    }

    // ── Helpers ───────────────────────────────────────────────

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        private readonly List<HttpRequestMessage>? _captured;

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> handler,
            List<HttpRequestMessage>? captured)
        { _handler = handler; _captured = captured; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            _captured?.Add(request);
            return Task.FromResult(_handler(request));
        }
    }

    /// <summary>
    /// Mô phỏng wire-behavior của HttpClientHandler: server trả 401 +
    /// WWW-Authenticate → client resend kèm Authorization (Digest).
    /// </summary>
    private sealed class DigestEmulatingHandler : DelegatingHandler
    {
        public DigestEmulatingHandler(HttpMessageHandler inner) : base(inner) { }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var resp = await base.SendAsync(request, ct);
            if (resp.StatusCode != HttpStatusCode.Unauthorized
                || !resp.Headers.WwwAuthenticate.Any())
                return resp;

            var retry = new HttpRequestMessage(request.Method, request.RequestUri);
            retry.Headers.Authorization =
                new AuthenticationHeaderValue("Digest", "username=\"admin\"");
            return await base.SendAsync(retry, ct);
        }
    }
}
