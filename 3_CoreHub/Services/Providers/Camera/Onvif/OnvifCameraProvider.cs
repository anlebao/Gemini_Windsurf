using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.Providers.Camera.Onvif;

/// <summary>
/// A2: ONVIF Profile S snapshot provider — GetCapabilities → GetProfiles →
/// GetSnapshotUri → GET JPEG. Stateless: profile cache nằm trong IMemoryCache
/// (service ngoài), credential chỉ trong CameraTarget.
/// </summary>
[Provider("onvif")]
public class OnvifCameraProvider : ICameraProvider
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProfileTtl = TimeSpan.FromMinutes(10);
    private const string Soap12 = "application/soap+xml";

    private readonly IMemoryCache _cache;
    private readonly ICameraEndpointValidator _endpointValidator;
    private readonly ILogger<OnvifCameraProvider> _logger;
    private readonly Func<CameraTarget, HttpClient> _clientFactory;

    public OnvifCameraProvider(
        IMemoryCache cache,
        ICameraEndpointValidator endpointValidator,
        ILogger<OnvifCameraProvider> logger)
        : this(cache, endpointValidator, logger, DefaultClientFactory)
    {
    }

    /// <summary>ctor cho test — inject HttpClient giả.</summary>
    public OnvifCameraProvider(
        IMemoryCache cache,
        ICameraEndpointValidator endpointValidator,
        ILogger<OnvifCameraProvider> logger,
        Func<CameraTarget, HttpClient> clientFactory)
    {
        _cache = cache;
        _endpointValidator = endpointValidator;
        _logger = logger;
        _clientFactory = clientFactory;
    }

    public string ProviderId => "onvif";
    public string ProviderName => "ONVIF Profile S";

    public CameraCapabilities Capabilities => new(
        SupportsSnapshot: true,
        SupportsRtsp: true,
        SupportsOnvif: true,
        SupportsPtz: false,
        SupportsEventPush: false,
        RequiresCloudAccount: false,
        MaxConcurrentStreams: 1,
        SnapshotLatencyMs: 1500,
        Transport: VanAn.Shared.Domain.CameraTransport.EdgeAgent);

    public async Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (!Uri.TryCreate(target.Endpoint, UriKind.Absolute, out var endpoint))
            {
                return Fail(target, sw, CameraErrorCodes.SsrfBlocked,
                    "Endpoint rejected: invalid URI");
            }

            var endpointCheck = await _endpointValidator.ValidateAsync(endpoint, ct);
            if (!endpointCheck.IsValid)
            {
                return Fail(target, sw, CameraErrorCodes.SsrfBlocked,
                    $"Endpoint rejected: {endpointCheck.Reason}");
            }

            try
            {
                return await CaptureOnceAsync(target, endpoint, sw, ct);
            }
            catch (OnvifInvalidProfileException)
            {
                // Profile token cũ bị camera từ chối — cache đã xoá, retry 1 lần
                return await CaptureOnceAsync(target, endpoint, sw, ct);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(target, sw, CameraErrorCodes.Timeout, "Camera timed out after 5s");
        }
        catch (OnvifAuthRequiredException)
        {
            return Fail(target, sw, CameraErrorCodes.AuthFailed, "Authentication failed");
        }
        catch (OnvifInvalidProfileException ex)
        {
            return Fail(target, sw, CameraErrorCodes.Unsupported, ex.Message);
        }
        catch (OnvifSoapFaultException ex)
        {
            return Fail(target, sw, CameraErrorCodes.Unsupported, ex.Message);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            return Fail(target, sw, CameraErrorCodes.AuthFailed, "Authentication failed");
        }
        catch (HttpRequestException)
        {
            return Fail(target, sw, CameraErrorCodes.Unreachable, "Camera unreachable");
        }
    }

    private async Task<CameraCaptureResult> CaptureOnceAsync(
        CameraTarget target, Uri endpoint, Stopwatch sw, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        var token = cts.Token;
        using var client = _clientFactory(target);

        // 1. Resolve (mediaXAddr, profileToken) — cache 10 phút
        var profile = await ResolveProfileAsync(client, endpoint, target, token)
            ?? throw new OnvifSoapFaultException("no media profile");

        // 2. GetSnapshotUri → URI do camera trả (host có thể khác endpoint)
        var snapUri = await GetSnapshotUriAsync(client, profile, target, token);

        // SSRF: validate lại URI camera trả về trước khi GET
        var snapCheck = await _endpointValidator.ValidateAsync(snapUri, token);
        if (!snapCheck.IsValid)
        {
            return Fail(target, sw, CameraErrorCodes.SsrfBlocked,
                $"Camera-returned snapshot URI rejected: {snapCheck.Reason}");
        }

        // 3. GET JPEG
        var bytes = await client.GetByteArrayAsync(snapUri, token);
        if (bytes.Length > JpegValidator.MaxBytes)
            return Fail(target, sw, CameraErrorCodes.TooLarge, "Snapshot exceeds 2 MB");
        if (!JpegValidator.IsJpeg(bytes))
            return Fail(target, sw, CameraErrorCodes.InvalidResponse, "Response is not JPEG");

        return CameraCaptureResult.Ok(bytes, (int)sw.ElapsedMilliseconds, ProviderId);
    }

    public async Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default)
    {
        var result = await CaptureAsync(target, ct);
        var reachable = result.Success
            || result.ErrorCode is not (CameraErrorCodes.Unreachable
                or CameraErrorCodes.SsrfBlocked
                or CameraErrorCodes.Timeout);
        return new CameraTestResult(reachable, result.Success,
            result.LatencyMs, result.ErrorCode, result.ErrorMessage);
    }

    // ── Flow steps ────────────────────────────────────────────

    private async Task<OnvifProfile?> ResolveProfileAsync(
        HttpClient client, Uri endpoint, CameraTarget target, CancellationToken ct)
    {
        var cacheKey = $"onvif:profile:{target.CameraId}";
        if (_cache.TryGetValue(cacheKey, out OnvifProfile? cached) && cached is not null)
            return cached;

        var profile = await ResolveProfileUncachedAsync(client, endpoint, target, ct);
        if (profile is not null)
            _cache.Set(cacheKey, profile, ProfileTtl);
        return profile;
    }

    private async Task<OnvifProfile?> ResolveProfileUncachedAsync(
        HttpClient client, Uri endpoint, CameraTarget target, CancellationToken ct)
    {
        var deviceService = new Uri(endpoint, "/onvif/device_service");

        var capsXml = await SoapCallAsync(client, deviceService, target,
            OnvifSoapClient.BuildGetCapabilities, ct);
        var mediaXAddr = OnvifSoapClient.ParseMediaXAddr(capsXml)
            ?? throw new OnvifSoapFaultException("GetCapabilities: no Media XAddr");

        var profilesXml = await SoapCallAsync(client, mediaXAddr, target,
            OnvifSoapClient.BuildGetProfiles, ct);
        var token = OnvifSoapClient.ParseFirstProfileToken(profilesXml)
            ?? throw new OnvifSoapFaultException("GetProfiles: empty profile list");

        return new OnvifProfile(mediaXAddr, token);
    }

    private async Task<Uri> GetSnapshotUriAsync(
        HttpClient client, OnvifProfile profile, CameraTarget target, CancellationToken ct)
    {
        var xml = await SoapCallAsync(client, profile.MediaXAddr, target,
            wsse => OnvifSoapClient.BuildGetSnapshotUri(profile.ProfileToken, wsse), ct);
        return OnvifSoapClient.ParseSnapshotUri(xml)
            ?? throw new OnvifSoapFaultException("GetSnapshotUri: no URI in response");
    }

    /// <summary>
    /// POST SOAP; nếu 401/403 hoặc Fault NotAuthorized → thử lại 1 lần với
    /// WS-Security UsernameToken. Fault InvalidArgVal → cache stale.
    /// </summary>
    private async Task<string> SoapCallAsync(
        HttpClient client, Uri url, CameraTarget target,
        Func<string?, string> envelopeBuilder, CancellationToken ct)
    {
        var (status, body) = await PostAsync(client, url, envelopeBuilder(null), ct);

        if (NeedsAuth(status, body))
        {
            (status, body) = await PostAsync(client, url,
                envelopeBuilder(SafeWsse(target)), ct);
            if (NeedsAuth(status, body))
                throw new OnvifAuthRequiredException();
        }

        if (OnvifSoapClient.IsInvalidArgValFault(body))
        {
            _cache.Remove($"onvif:profile:{target.CameraId}");
            throw new OnvifInvalidProfileException();
        }

        if (!status.HasValue || (int)status.Value >= 400 || OnvifSoapClient.IsFault(body))
            throw new OnvifSoapFaultException($"SOAP/HTTP error {(int?)status ?? 0}");

        return body;
    }

    private string SafeWsse(CameraTarget target)
    {
        var wsse = OnvifSoapClient.BuildWsseSecurity(
            target.Username ?? string.Empty, target.Password ?? string.Empty);
        // WSSE chứa digest — không bao giờ log chuỗi này
        return wsse;
    }

    private static bool NeedsAuth(HttpStatusCode? status, string body) =>
        status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
        || OnvifSoapClient.IsNotAuthorizedFault(body);

    private static async Task<(HttpStatusCode?, string)> PostAsync(
        HttpClient client, Uri url, string envelope, CancellationToken ct)
    {
        using var content = new StringContent(envelope, Encoding.UTF8, Soap12);
        using var resp = await client.PostAsync(url, content, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return (resp.StatusCode, body);
    }

    private static HttpClient DefaultClientFactory(CameraTarget target)
    {
        var handler = new HttpClientHandler
        {
            Credentials = string.IsNullOrEmpty(target.Username)
                ? null
                : new NetworkCredential(target.Username, target.Password),
            PreAuthenticate = false,
            AllowAutoRedirect = false
        };
        return new HttpClient(handler) { Timeout = Timeout };
    }

    private CameraCaptureResult Fail(CameraTarget target, Stopwatch sw, string code, string message)
    {
        _logger.LogWarning("ONVIF capture failed cameraId={CameraId} code={Code}: {Message}",
            target.CameraId, code, message);
        return CameraCaptureResult.Fail(code, message, (int)sw.ElapsedMilliseconds, ProviderId);
    }
}
