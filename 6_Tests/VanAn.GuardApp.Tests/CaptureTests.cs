using VanAn.GuardApp.Services.Capture;
using Xunit;

namespace VanAn.GuardApp.Tests;

/// <summary>T2 (SRS §4.5, §5.2): BrowserDirect capture — URL builder, probe, vault, source.</summary>
public class CaptureTests
{
    // === Fakes ===

    private sealed class FakeCameraNet : ICameraNet
    {
        public CameraSupportInfo Support { get; set; } =
            new(IsSecureContext: true, IsIos: false, PageScheme: "https");
        public ImageLoadResult Image { get; set; } = new(Loaded: false);
        public FetchProbeResult Head { get; set; } = new(FetchOutcome.TypeError, null, null);
        public FetchSnapshotResult Snapshot { get; set; } = new(FetchOutcome.TypeError, null, null, null);
        public List<string> RequestedUrls { get; } = new();

        public Task<CameraSupportInfo> GetSupportAsync(CancellationToken ct = default) =>
            Task.FromResult(Support);

        public Task<ImageLoadResult> LoadImageAsync(string url, int timeoutMs, CancellationToken ct = default)
        {
            RequestedUrls.Add(url);
            return Task.FromResult(Image);
        }

        public Task<FetchProbeResult> FetchHeadAsync(string url, int timeoutMs, CancellationToken ct = default)
        {
            RequestedUrls.Add(url);
            return Task.FromResult(Head);
        }

        public Task<FetchSnapshotResult> FetchBytesAsync(string url, int timeoutMs, CancellationToken ct = default)
        {
            RequestedUrls.Add(url);
            return Task.FromResult(Snapshot);
        }
    }

    private sealed class InMemoryCredentialStore : ICameraCredentialStore
    {
        public Dictionary<string, string> Blobs { get; } = new();

        public Task<string?> GetAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(Blobs.TryGetValue(key, out var v) ? v : null);

        public Task SetAsync(string key, string blobJson, CancellationToken ct = default)
        {
            Blobs[key] = blobJson;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key, CancellationToken ct = default)
        {
            Blobs.Remove(key);
            return Task.CompletedTask;
        }
    }

    private static CameraEndpoint Ep(
        string template = SnapshotUrlBuilder.GenericTemplate,
        CameraAuthMode auth = CameraAuthMode.Anonymous,
        string channel = "1") =>
        new("192.168.1.64", 80, channel, auth, template);

    // === URL builder (6) ===

    [Fact]
    public void Build_GenericTemplate_Substitutes()
    {
        var url = SnapshotUrlBuilder.Build(SnapshotUrlBuilder.GenericTemplate, Ep());
        Assert.Equal("http://192.168.1.64:80/snapshot?ch=1", url);
    }

    [Fact]
    public void Build_HikvisionPreset()
    {
        var url = SnapshotUrlBuilder.Build(SnapshotUrlBuilder.HikvisionTemplate, Ep());
        Assert.Equal("http://192.168.1.64:80/ISAPI/Streaming/channels/101/picture", url);
    }

    [Fact]
    public void Build_DahuaPreset()
    {
        var url = SnapshotUrlBuilder.Build(SnapshotUrlBuilder.DahuaTemplate, Ep());
        Assert.Equal("http://192.168.1.64:80/cgi-bin/snapshot.cgi?channel=1", url);
    }

    [Fact]
    public void Build_QueryToken_AppendsUserPass()
    {
        var ep = Ep(auth: CameraAuthMode.QueryToken);
        var url = SnapshotUrlBuilder.ApplyAuth(
            SnapshotUrlBuilder.Build(ep.Template, ep), ep, "admin", "p@ss/1");
        Assert.Equal("http://192.168.1.64:80/snapshot?ch=1&user=admin&password=p%40ss%2F1", url);
    }

    [Fact]
    public void Build_TemplateWithPasswordPlaceholder_Rejected()
    {
        var ep = Ep(template: "http://{host}:{port}/snap?pw={password}");
        Assert.Throws<ArgumentException>(() => SnapshotUrlBuilder.Build(ep.Template, ep));
    }

    [Fact]
    public void Build_MissingChannel_Throws()
    {
        var ep = Ep(channel: " ");
        Assert.Throws<ArgumentException>(() => SnapshotUrlBuilder.Build(ep.Template, ep));
    }

    // === Probe (7) ===

    [Fact]
    public async Task Probe_ImageOkFetchFail_ReturnsCorsMissing()
    {
        var net = new FakeCameraNet { Image = new(true) };
        var result = await new CameraProbe(net).ProbeAsync("http://192.168.1.64:80/snap");
        Assert.Equal(CameraProbeCode.CorsMissing, result.Code);
    }

    [Fact]
    public async Task Probe_ImageFail_FetchFail_ReturnsUnreachable()
    {
        var net = new FakeCameraNet();
        var result = await new CameraProbe(net).ProbeAsync("http://192.168.1.64:80/snap");
        Assert.Equal(CameraProbeCode.Unreachable, result.Code);
    }

    [Fact]
    public async Task Probe_HttpsSelfSigned_ReturnsCertUntrusted()
    {
        var net = new FakeCameraNet();
        var result = await new CameraProbe(net).ProbeAsync("https://192.168.1.64:443/snap");
        Assert.Equal(CameraProbeCode.CertUntrusted, result.Code);
    }

    [Fact]
    public async Task Probe_HttpOnHttpsPage_ReturnsMixedContentBlocked()
    {
        var net = new FakeCameraNet
        {
            Support = new(IsSecureContext: true, IsIos: true, PageScheme: "https")
        };
        var result = await new CameraProbe(net).ProbeAsync("http://192.168.1.64:80/snap");
        Assert.Equal(CameraProbeCode.MixedContentBlocked, result.Code);
    }

    [Fact]
    public async Task Probe_NonJpeg_ReturnsInvalidResponse()
    {
        var net = new FakeCameraNet
        {
            Head = new(FetchOutcome.Ok, 200, "text/html")
        };
        var result = await new CameraProbe(net).ProbeAsync("http://192.168.1.64:80/snap");
        Assert.Equal(CameraProbeCode.InvalidResponse, result.Code);
    }

    [Fact]
    public async Task Probe_Timeout_ReturnsTimeout()
    {
        var net = new FakeCameraNet
        {
            Head = new(FetchOutcome.Timeout, null, null)
        };
        var result = await new CameraProbe(net).ProbeAsync("http://192.168.1.64:80/snap");
        Assert.Equal(CameraProbeCode.Timeout, result.Code);
    }

    [Fact]
    public async Task Probe_Ok_ReturnsOkWithLatency()
    {
        var net = new FakeCameraNet
        {
            Image = new(true),
            Head = new(FetchOutcome.Ok, 200, "image/jpeg")
        };
        var result = await new CameraProbe(net).ProbeAsync("http://192.168.1.64:80/snap");
        Assert.Equal(CameraProbeCode.Ok, result.Code);
        Assert.NotNull(result.LatencyMs);
    }

    // === Vault (4) ===

    [Fact]
    public async Task Vault_RoundTrip()
    {
        var store = new InMemoryCredentialStore();
        var vault = new CredentialVault(store);

        await vault.SaveAsync("cam-1", "admin", "secret-pw", "1234");
        var creds = await vault.LoadAsync("cam-1", "1234");

        Assert.NotNull(creds);
        Assert.Equal("admin", creds!.User);
        Assert.Equal("secret-pw", creds.Password);
    }

    [Fact]
    public async Task Vault_WrongPin_Fails()
    {
        var store = new InMemoryCredentialStore();
        var vault = new CredentialVault(store);

        await vault.SaveAsync("cam-1", "admin", "secret-pw", "1234");
        var creds = await vault.LoadAsync("cam-1", "9999");

        Assert.Null(creds);
    }

    [Fact]
    public async Task Vault_TamperedCipher_Fails()
    {
        var store = new InMemoryCredentialStore();
        var vault = new CredentialVault(store);

        await vault.SaveAsync("cam-1", "admin", "secret-pw", "1234");
        var blob = store.Blobs["cam-cam-1"];
        // Lật 1 ký tự giữa blob (rơi vào vùng tag/cipher b64) → GCM auth fail.
        var chars = blob.ToCharArray();
        var mid = chars.Length / 2;
        chars[mid] = chars[mid] == 'A' ? 'B' : 'A';
        store.Blobs["cam-cam-1"] = new string(chars);

        var creds = await vault.LoadAsync("cam-1", "1234");
        Assert.Null(creds);
    }

    [Fact]
    public async Task Vault_DoesNotPersistPlaintext()
    {
        var store = new InMemoryCredentialStore();
        var vault = new CredentialVault(store);

        await vault.SaveAsync("cam-1", "admin", "secret-pw", "1234");

        var blob = store.Blobs["cam-cam-1"];
        Assert.DoesNotContain("secret-pw", blob);
        Assert.DoesNotContain("admin", blob);
    }

    // === Source (4) ===

    [Fact]
    public async Task Capture_Ok_ReturnsJpeg()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };
        var net = new FakeCameraNet
        {
            Snapshot = new(FetchOutcome.Ok, 200, "image/jpeg", Convert.ToBase64String(jpeg))
        };
        var source = new BrowserSnapshotSource(net, Ep(), user: null, password: null);

        var result = await source.CaptureAsync();

        Assert.True(result.Ok);
        Assert.Equal(jpeg, result.Jpeg);
    }

    [Fact]
    public async Task Capture_ProbeFail_ReturnsErrorCode()
    {
        var net = new FakeCameraNet { Image = new(true) };
        var source = new BrowserSnapshotSource(net, Ep(), user: null, password: null);

        var result = await source.CaptureAsync();

        Assert.False(result.Ok);
        Assert.Equal(CameraProbeCode.CorsMissing, result.Error);
    }

    [Fact]
    public async Task Capture_DoesNotSendCredentialToGateway()
    {
        var jpeg = new byte[] { 0xFF, 0xD8 };
        var net = new FakeCameraNet
        {
            Snapshot = new(FetchOutcome.Ok, 200, "image/jpeg", Convert.ToBase64String(jpeg))
        };
        var ep = Ep(auth: CameraAuthMode.QueryToken);
        // Không có HttpClient/gateway trong constructor — credential chỉ đi vào URL camera.
        var source = new BrowserSnapshotSource(net, ep, user: "admin", password: "pw");

        var result = await source.CaptureAsync();

        Assert.True(result.Ok);
        var cameraUrl = Assert.Single(net.RequestedUrls);
        Assert.StartsWith("http://192.168.1.64:80/", cameraUrl);
        Assert.Contains("user=admin", cameraUrl);
    }

    [Fact]
    public async Task Capture_Fallback_WhenDisabled()
    {
        var net = new FakeCameraNet();
        var source = new BrowserSnapshotSource(net, Ep(), user: null, password: null, enabled: false);

        var result = await source.CaptureAsync();

        Assert.False(result.Ok);
        Assert.Empty(net.RequestedUrls);
    }
}
