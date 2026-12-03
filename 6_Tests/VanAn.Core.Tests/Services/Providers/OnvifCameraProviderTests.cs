using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Services.Providers.Camera.Onvif;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services.Providers;

public class OnvifCameraProviderTests
{
    private static readonly byte[] GoodJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 0xFF, 0xD9 };
    private const string Endpoint = "http://192.168.1.64";

    private static CameraTarget Target(string endpoint = Endpoint) =>
        new(Guid.NewGuid(), Guid.NewGuid(), endpoint, null, 1, "admin", "cam-secret-42");

    private static OnvifCameraProvider Provider(Func<HttpRequestMessage, HttpResponseMessage> handler,
        List<HttpRequestMessage>? captured = null)
    {
        var fake = new RecordingHandler(handler, captured);
        return new OnvifCameraProvider(
            new MemoryCache(new MemoryCacheOptions()),
            new CameraEndpointValidator(),
            NullLogger<OnvifCameraProvider>.Instance,
            _ => new HttpClient(fake, disposeHandler: false));
    }

    private static HttpResponseMessage Xml(string body) =>
        new(HttpStatusCode.OK)
        { Content = new StringContent(body, Encoding.UTF8, "application/soap+xml") };

    private static HttpResponseMessage Jpeg(byte[] bytes) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static HttpResponseMessage HappyPath(HttpRequestMessage req)
    {
        var body = req.Content?.ReadAsStringAsync().Result ?? "";
        if (body.Contains("GetCapabilities")) return Xml(OnvifFixtureXml.GetCapabilitiesOk);
        if (body.Contains("GetProfiles")) return Xml(OnvifFixtureXml.GetProfilesOk);
        if (body.Contains("GetSnapshotUri")) return Xml(OnvifFixtureXml.GetSnapshotUriOk);
        return Jpeg(GoodJpeg); // snapshot GET (không content)
    }

    // ── Builder/parser unit tests ─────────────────────────────

    [Fact]
    public void Onvif_BuildGetCapabilities_ContainsCorrectAction()
    {
        var xml = OnvifSoapClient.BuildGetCapabilities();
        Assert.Contains("tds:GetCapabilities", xml);
        Assert.Contains("http://www.onvif.org/ver10/device/wsdl", xml);
        Assert.Contains("Media", xml);
    }

    [Fact]
    public void Onvif_ParseCapabilities_ExtractsMediaXAddr()
    {
        var x = OnvifSoapClient.ParseMediaXAddr(OnvifFixtureXml.GetCapabilitiesOk);
        Assert.Equal("http://192.168.1.64/onvif/media_service", x?.ToString());
    }

    [Fact]
    public void Onvif_ParseProfiles_ExtractsFirstToken()
    {
        Assert.Equal("Profile_1",
            OnvifSoapClient.ParseFirstProfileToken(OnvifFixtureXml.GetProfilesOk));
    }

    [Fact]
    public void Onvif_ParseSnapshotUri_ExtractsUri()
    {
        var uri = OnvifSoapClient.ParseSnapshotUri(OnvifFixtureXml.GetSnapshotUriOk);
        Assert.Equal("http://192.168.1.64/onvif-http/snapshot?auth=abc", uri?.ToString());
    }

    // ── Flow tests ────────────────────────────────────────────

    [Fact]
    public async Task Onvif_Capture_HappyPath_ReturnsJpeg()
    {
        var provider = Provider(HappyPath);
        var result = await provider.CaptureAsync(Target());

        Assert.True(result.Success);
        Assert.Equal(GoodJpeg, result.JpegBytes);
        Assert.Equal("onvif", result.ProviderId);
        Assert.True(result.LatencyMs >= 0);
    }

    [Fact]
    public async Task Onvif_HttpAuthFails_RetriesWithWsSecurity_Succeeds()
    {
        var captured = new List<HttpRequestMessage>();
        var snapshotCalls = 0;
        var provider = Provider(req =>
        {
            snapshotCalls++;
            var body = req.Content?.ReadAsStringAsync().Result ?? "";
            // lần đầu: trả fault NotAuthorized
            if (snapshotCalls == 1) return Xml(OnvifFixtureXml.FaultNotAuthorized);
            return HappyPath(req);
        }, captured);

        var result = await provider.CaptureAsync(Target());
        Assert.True(result.Success);

        var bodies = captured.Select(r => r.Content?.ReadAsStringAsync().Result ?? "").ToList();
        Assert.DoesNotContain("UsernameToken", bodies[0]); // lần 1: HTTP auth only
        Assert.Contains("UsernameToken", bodies[1]);       // lần 2: WS-Security
        Assert.Null(captured[1].Headers.Authorization);    // không gửi HTTP creds lần 2
    }

    [Fact]
    public async Task Onvif_Capture_401BothWays_ReturnsAuthFailed()
    {
        var provider = Provider(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.AuthFailed, result.ErrorCode);
    }

    [Fact]
    public async Task Onvif_Capture_HttpTimeout_ReturnsTimeout_NoThrow()
    {
        var provider = Provider(_ => throw new TaskCanceledException("timeout"));
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.Timeout, result.ErrorCode);
    }

    [Fact]
    public async Task Onvif_Capture_ConnectionRefused_ReturnsUnreachable()
    {
        var provider = Provider(_ => throw new HttpRequestException("connection refused"));
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.Unreachable, result.ErrorCode);
    }

    [Fact]
    public async Task Onvif_Capture_NonJpeg_ReturnsInvalidResponse()
    {
        var provider = Provider(req =>
        {
            var body = req.Content?.ReadAsStringAsync().Result ?? "";
            if (body.Contains("GetCapabilities")) return Xml(OnvifFixtureXml.GetCapabilitiesOk);
            if (body.Contains("GetProfiles")) return Xml(OnvifFixtureXml.GetProfilesOk);
            if (body.Contains("GetSnapshotUri")) return Xml(OnvifFixtureXml.GetSnapshotUriOk);
            return new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("\x89PNG\r\n\x1a\n")) };
        });
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.InvalidResponse, result.ErrorCode);
    }

    [Fact]
    public async Task Onvif_Capture_TooLarge_ReturnsTooLarge()
    {
        var big = new byte[3 * 1024 * 1024];
        big[0] = 0xFF; big[1] = 0xD8; big[2] = 0xFF;
        var provider = Provider(req =>
        {
            var body = req.Content?.ReadAsStringAsync().Result ?? "";
            if (body.Contains("GetCapabilities")) return Xml(OnvifFixtureXml.GetCapabilitiesOk);
            if (body.Contains("GetProfiles")) return Xml(OnvifFixtureXml.GetProfilesOk);
            if (body.Contains("GetSnapshotUri")) return Xml(OnvifFixtureXml.GetSnapshotUriOk);
            return Jpeg(big);
        });
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.TooLarge, result.ErrorCode);
    }

    [Fact]
    public async Task Onvif_Capture_EmptyProfiles_ReturnsUnsupported()
    {
        var provider = Provider(req =>
        {
            var body = req.Content!.ReadAsStringAsync().Result;
            if (body.Contains("GetCapabilities")) return Xml(OnvifFixtureXml.GetCapabilitiesOk);
            if (body.Contains("GetProfiles")) return Xml(OnvifFixtureXml.GetProfilesEmpty);
            return Xml(OnvifFixtureXml.GetSnapshotUriOk);
        });
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.Unsupported, result.ErrorCode);
    }

    [Fact]
    public void Onvif_Capabilities_AreCorrect()
    {
        var provider = Provider(HappyPath);
        Assert.True(provider.Capabilities.SupportsSnapshot);
        Assert.True(provider.Capabilities.SupportsOnvif);
        Assert.True(provider.Capabilities.SupportsRtsp);
        Assert.Equal(1, provider.Capabilities.MaxConcurrentStreams);
    }

    [Fact]
    public async Task Onvif_SecondCapture_UsesCachedProfile()
    {
        var capsCount = 0;
        var profilesCount = 0;
        var provider = Provider(req =>
        {
            var body = req.Content?.ReadAsStringAsync().Result ?? "";
            if (body.Contains("GetCapabilities")) { capsCount++; return Xml(OnvifFixtureXml.GetCapabilitiesOk); }
            if (body.Contains("GetProfiles")) { profilesCount++; return Xml(OnvifFixtureXml.GetProfilesOk); }
            if (body.Contains("GetSnapshotUri")) return Xml(OnvifFixtureXml.GetSnapshotUriOk);
            return Jpeg(GoodJpeg);
        });

        var target = Target();
        await provider.CaptureAsync(target);
        await provider.CaptureAsync(target);

        Assert.Equal(1, capsCount);
        Assert.Equal(1, profilesCount);
    }

    [Fact]
    public async Task Onvif_Password_NeverAppearsInErrorMessage()
    {
        var provider = Provider(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var result = await provider.CaptureAsync(Target());
        Assert.DoesNotContain("cam-secret-42", result.ErrorMessage ?? "");
    }

    [Fact]
    public async Task Onvif_SnapshotUriPublicIp_ReturnsSsrfBlocked()
    {
        var provider = Provider(req =>
        {
            var body = req.Content!.ReadAsStringAsync().Result;
            if (body.Contains("GetCapabilities")) return Xml(OnvifFixtureXml.GetCapabilitiesOk);
            if (body.Contains("GetProfiles")) return Xml(OnvifFixtureXml.GetProfilesOk);
            if (body.Contains("GetSnapshotUri")) return Xml(OnvifFixtureXml.GetSnapshotUriPublicIp);
            return Jpeg(GoodJpeg);
        });
        var result = await provider.CaptureAsync(Target());
        Assert.Equal(CameraErrorCodes.SsrfBlocked, result.ErrorCode);
    }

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
            // capture content trước khi dispose (test đọc lại sau)
            var clone = new HttpRequestMessage(request.Method, request.RequestUri)
            {
                Content = request.Content is null
                    ? null
                    : new StringContent(request.Content.ReadAsStringAsync().Result)
            };
            foreach (var h in request.Headers)
                clone.Headers.TryAddWithoutValidation(h.Key, h.Value);
            _captured?.Add(clone);
            return Task.FromResult(_handler(request));
        }
    }
}
