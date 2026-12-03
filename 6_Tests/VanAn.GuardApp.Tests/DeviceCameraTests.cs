using Bunit;
using VanAn.GuardApp.Components.Layout;
using VanAn.GuardApp.Services.Capture;
using VanAn.GuardApp.Services.Offline;
using Xunit;

namespace VanAn.GuardApp.Tests;

/// <summary>T1 (SRS §4.6, §5.3): kiosk + device camera — source, auto-capture engine, kiosk mode.</summary>
public class DeviceCameraTests
{
    // === Fakes ===

    private sealed class FakeDeviceCamera : IDeviceCamera
    {
        public bool Supported { get; set; } = true;
        public CameraConstraints? LastConstraints { get; private set; }
        public string? LastVideoId { get; private set; }
        public int StartCalls { get; private set; }
        public CaptureFrame Frame { get; set; } =
            new(Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 9 }), 1280, 720);

        public Task<bool> IsSupportedAsync(CancellationToken ct = default) =>
            Task.FromResult(Supported);

        public Task StartAsync(string videoElementId, CameraConstraints constraints, CancellationToken ct = default)
        {
            StartCalls++;
            LastVideoId = videoElementId;
            LastConstraints = constraints;
            return Task.CompletedTask;
        }

        public Task<CaptureFrame> CaptureAsync(
            string videoElementId, int maxDimension, double jpegQuality, CancellationToken ct = default) =>
            Task.FromResult(Frame);

        public Task StopAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeKioskBridge : IKioskBridge
    {
        public List<string> Calls { get; } = new();
        public Task EnterFullscreenAsync(CancellationToken ct = default) { Calls.Add("fullscreen"); return Task.CompletedTask; }
        public Task RequestWakeLockAsync(CancellationToken ct = default) { Calls.Add("wakelock"); return Task.CompletedTask; }
        public Task ExitAsync(CancellationToken ct = default) { Calls.Add("exit"); return Task.CompletedTask; }
    }

    private sealed class InMemorySessionStore : IOfflineSessionStore
    {
        public Dictionary<Guid, LocalSession> Items { get; } = new();
        public Task SaveAsync(LocalSession s, CancellationToken ct = default) { Items[s.ClientSessionId] = s; return Task.CompletedTask; }
        public Task<LocalSession?> GetAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(Items.TryGetValue(id, out var s) ? s : null);
        public Task<List<LocalSession>> ListAsync(CancellationToken ct = default) => Task.FromResult(Items.Values.ToList());
        public Task<List<LocalSession>> GetPendingAsync(int max, CancellationToken ct = default) =>
            Task.FromResult(Items.Values.Where(s => s.SyncStatus == LocalSyncStatus.Pending).Take(max).ToList());
        public Task UpdateAsync(LocalSession s, CancellationToken ct = default) { Items[s.ClientSessionId] = s; return Task.CompletedTask; }
        public Task<int> CountPendingAsync(CancellationToken ct = default) =>
            Task.FromResult(Items.Values.Count(s => s.SyncStatus == LocalSyncStatus.Pending));
    }

    // === Source (2) ===

    [Fact]
    public async Task Camera_Start_RequestsEnvironmentFacing()
    {
        var cam = new FakeDeviceCamera();
        var source = new DeviceCameraSource(cam, "kioskVideo");

        _ = await source.CaptureAsync();

        Assert.NotNull(cam.LastConstraints);
        Assert.Equal("environment", cam.LastConstraints!.FacingMode);
        Assert.Equal("kioskVideo", cam.LastVideoId);
    }

    [Fact]
    public async Task Camera_Capture_ReturnsJpeg()
    {
        var cam = new FakeDeviceCamera();
        var source = new DeviceCameraSource(cam, "kioskVideo");

        var result = await source.CaptureAsync();

        Assert.True(result.Ok);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 9 }, result.Jpeg);
    }

    // === Auto-capture vote engine (2) ===

    [Fact]
    public void AutoCapture_ThreeVotes_Triggers()
    {
        var engine = new AutoCaptureEngine(minVotes: 3, minConfidence: 60.0);
        var t = DateTime.UtcNow;

        Assert.False(engine.AddVote("30A12345", 70, t));
        Assert.False(engine.AddVote("30A12345", 65, t.AddMilliseconds(800)));
        Assert.True(engine.AddVote("30A12345", 62, t.AddMilliseconds(1600)));
        Assert.Equal("30A12345", engine.CandidatePlate);
    }

    [Fact]
    public void AutoCapture_LowConfidence_DoesNotTrigger()
    {
        var engine = new AutoCaptureEngine(minVotes: 3, minConfidence: 60.0);
        var t = DateTime.UtcNow;

        Assert.False(engine.AddVote("30A12345", 40, t));
        Assert.False(engine.AddVote("30A12345", 55, t.AddMilliseconds(500)));
        Assert.False(engine.AddVote("30A12345", 50, t.AddMilliseconds(1000)));
        Assert.Null(engine.CandidatePlate);
    }

    // === Kiosk mode (3) ===

    [Fact]
    public async Task Kiosk_RequestsFullscreen()
    {
        var bridge = new FakeKioskBridge();
        await new KioskMode(bridge).EnterAsync();

        Assert.Contains("fullscreen", bridge.Calls);
    }

    [Fact]
    public async Task Kiosk_RequestsWakeLock()
    {
        var bridge = new FakeKioskBridge();
        await new KioskMode(bridge).EnterAsync();

        Assert.Contains("wakelock", bridge.Calls);
    }

    [Fact]
    public void Kiosk_HidesNavigation()
    {
        // KioskLayout không render .guard-nav — kiosk full-screen không lộ điều hướng.
        using var ctx = new TestContext();
        var cut = ctx.RenderComponent<KioskLayout>(p => p.Add(l => l.Body, "<p>x</p>"));

        Assert.Empty(cut.FindAll(".guard-nav"));
        Assert.Empty(cut.FindAll("nav"));
    }

    // === Offline queue (1) ===

    [Fact]
    public async Task Capture_SavesToOfflineQueue()
    {
        var cam = new FakeDeviceCamera();
        var source = new DeviceCameraSource(cam, "kioskVideo");
        var store = new InMemorySessionStore();

        var result = await source.CaptureAsync();
        Assert.True(result.Ok);

        var session = new LocalSession
        {
            ClientSessionId = Guid.NewGuid(),
            ShortCode = "K001",
            IssuedAtLocal = DateTime.UtcNow,
            SyncStatus = LocalSyncStatus.Pending
        };
        session.Photos.Add(new LocalPhoto
        {
            Slot = "plate",
            Base64Data = Convert.ToBase64String(result.Jpeg!)
        });
        await store.SaveAsync(session);

        var pending = await store.GetPendingAsync(10);
        var saved = Assert.Single(pending);
        var photo = Assert.Single(saved.Photos);
        Assert.Equal("plate", photo.Slot);
        Assert.Equal(Convert.ToBase64String(result.Jpeg!), photo.Base64Data);
    }
}
