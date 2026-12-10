using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Core.Tests.Community;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services;
using VanAn.Gateway.Services.Camera;
using VanAn.ParkingEdge;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.CoreHub.Tests.Guard;

/// <summary>
/// D2 §7 — video clip evidence (edge ffmpeg ring buffer → presigned R2 PUT).
/// TDD RED: segment recorder, ring-buffer janitor, clip extractor, dispatcher clip,
/// service RequestClipAsync, controller clip endpoint. Fake process + fake FS —
/// không chạy ffmpeg thật trong test.
/// </summary>
public class DeliveryEvidenceD2ClipTests
{
    // ── Fakes: process + storage + upload ────────────────────

    private sealed class FakeProcess : IRecorderProcess
    {
        public bool HasExited { get; set; }
        public int ExitCode { get; set; } = 0;
        public bool Killed { get; private set; }
        public Task<int> WaitForExitAsync(CancellationToken ct)
        { HasExited = true; return Task.FromResult(ExitCode); }
        public void Kill() { Killed = true; HasExited = true; }
        public void Dispose() { }
    }

    private sealed class FakeRunner : IRecorderProcessRunner
    {
        public readonly List<(string FileName, string Args)> Started = new();
        public readonly List<FakeProcess> Processes = new();
        public int NextExitCode;

        public IRecorderProcess Start(string fileName, string args)
        {
            Started.Add((fileName, args));
            var p = new FakeProcess { ExitCode = NextExitCode };
            Processes.Add(p);
            return p;
        }
    }

    private sealed class InMemorySegmentStore : ISegmentStore
    {
        public readonly Dictionary<string, byte[]> Files = new();
        public string Root { get; } = "/seg";

        public void Seed(Guid cameraId, DateTime startUtc, int size = 1024) =>
            Files[$"/seg/{cameraId}/{startUtc:yyyyMMdd-HHmmss}.mp4"] = new byte[size];

        public IReadOnlyList<SegmentFile> List(Guid cameraId)
        {
            var prefix = $"/seg/{cameraId}/";
            return Files.Keys.Where(k => k.StartsWith(prefix))
                .Select(k => new SegmentFile(k, SegmentFile.ParseStartUtc(k)))
                .Where(s => s.StartUtc != default)
                .OrderBy(s => s.StartUtc).ToList();
        }

        public Task<long> TotalBytesAsync(Guid cameraId, CancellationToken ct)
        {
            var prefix = $"/seg/{cameraId}/";
            long sum = Files.Where(kv => kv.Key.StartsWith(prefix)).Sum(kv => (long)kv.Value.Length);
            return Task.FromResult(sum);
        }

        public Task DeleteAsync(string path, CancellationToken ct)
        { Files.Remove(path); return Task.CompletedTask; }

        public Task<byte[]> ReadAllBytesAsync(string path, CancellationToken ct) =>
            Task.FromResult(Files.TryGetValue(path, out var b) ? b : Array.Empty<byte>());

        public string TempPath(string name) => $"/seg/tmp/{name}";

        public Task WriteAllBytesAsync(string path, byte[] data, CancellationToken ct)
        { Files[path] = data; return Task.CompletedTask; }
    }

    private sealed class FakeUploader : IR2Uploader
    {
        public bool Result = true;
        public readonly List<(string Url, byte[] Data, string ContentType)> Uploads = new();
        public Task<bool> UploadAsync(string url, byte[] data, string contentType, CancellationToken ct)
        { Uploads.Add((url, data, contentType)); return Task.FromResult(Result); }
    }

    private static EdgeCameraConfig Cam(Guid id, bool record = true, string? rtsp = "rtsp://cam/1") =>
        new() { CameraId = id, ProviderId = "onvif", Endpoint = "http://cam", Record = record, RtspUrl = rtsp };

    // ── T1–T3: SegmentRecorder ───────────────────────────────

    [Fact]
    public void T1_Recorder_SpawnsFfmpeg_SegmentArgs()
    {
        var camId = Guid.NewGuid();
        var map = new CameraMap(Guid.NewGuid(), new[] { Cam(camId) });
        var runner = new FakeRunner();
        var store = new InMemorySegmentStore();
        var rec = new SegmentRecorder(map, store, runner,
            NullLogger<SegmentRecorder>.Instance, new RecorderOptions());

        rec.StartAll();
        Assert.Single(runner.Started);
        var args = runner.Started[0].Args;
        Assert.Contains("-f segment", args);
        Assert.Contains("-segment_time 30", args);
        Assert.Contains("-c copy", args);
        Assert.Contains("rtsp://cam/1", args);
        Assert.Contains(camId.ToString(), args);
    }

    [Fact]
    public void T2_Recorder_Skips_Cameras_Without_Record_Or_Rtsp()
    {
        var map = new CameraMap(Guid.NewGuid(), new[]
        {
            Cam(Guid.NewGuid(), record: false),
            Cam(Guid.NewGuid(), record: true, rtsp: null)
        });
        var runner = new FakeRunner();
        var rec = new SegmentRecorder(map, new InMemorySegmentStore(), runner,
            NullLogger<SegmentRecorder>.Instance, new RecorderOptions());

        rec.StartAll();
        Assert.Empty(runner.Started);
    }

    [Fact]
    public void T3_Recorder_Watchdog_RestartsDeadProcess()
    {
        var camId = Guid.NewGuid();
        var map = new CameraMap(Guid.NewGuid(), new[] { Cam(camId) });
        var runner = new FakeRunner();
        var rec = new SegmentRecorder(map, new InMemorySegmentStore(), runner,
            NullLogger<SegmentRecorder>.Instance, new RecorderOptions());

        rec.StartAll();
        Assert.Single(runner.Started);

        runner.Processes[0].HasExited = true;
        rec.WatchdogTick(DateTime.UtcNow.AddSeconds(30));
        Assert.Equal(2, runner.Started.Count);
    }

    // ── T4–T5: RingBufferJanitor ─────────────────────────────

    [Fact]
    public async Task T4_Janitor_DeletesSegments_OlderThanRetention()
    {
        var camId = Guid.NewGuid();
        var store = new InMemorySegmentStore();
        // Segment filename giữ tới giây — timestamps phải truncate mới so sánh được.
        var old = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var recent = DateTime.UtcNow.AddMinutes(-5);
        recent = new DateTime(recent.Ticks - recent.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        store.Seed(camId, old);
        store.Seed(camId, recent);

        var janitor = new RingBufferJanitor(store, NullLogger<RingBufferJanitor>.Instance,
            retentionHours: 72, maxStorageMb: 0, now: DateTime.UtcNow);
        await janitor.SweepAsync(new[] { camId }, CancellationToken.None);

        Assert.Empty(store.List(camId).Where(s => s.StartUtc == old));
        Assert.Single(store.List(camId).Where(s => s.StartUtc == recent));
    }

    [Fact]
    public async Task T5_Janitor_CapStorageMb_DeletesOldestFirst()
    {
        var camId = Guid.NewGuid();
        var store = new InMemorySegmentStore();
        var n0 = DateTime.UtcNow;
        var now = new DateTime(n0.Ticks - n0.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        for (var i = 0; i < 4; i++)
            store.Seed(camId, now.AddMinutes(-i), size: 2 * 1024 * 1024); // 8MB total

        var janitor = new RingBufferJanitor(store, NullLogger<RingBufferJanitor>.Instance,
            retentionHours: 72, maxStorageMb: 5, now: now);
        await janitor.SweepAsync(new[] { camId }, CancellationToken.None);

        var remaining = store.List(camId);
        Assert.True(remaining.Count <= 2, $"expected ≤2 files, got {remaining.Count}");
        Assert.DoesNotContain(remaining, s => s.StartUtc == now.AddMinutes(-3)); // oldest removed
    }

    // ── T6–T9: ClipExtractor ─────────────────────────────────

    [Fact]
    public async Task T6_Extractor_SelectsCoveringSegments_InOrder()
    {
        var camId = Guid.NewGuid();
        var store = new InMemorySegmentStore();
        var t0 = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        store.Seed(camId, t0.AddMinutes(-5));   // outside (ends before from)
        store.Seed(camId, t0);                // covers from
        store.Seed(camId, t0.AddSeconds(30)); // covers to
        store.Seed(camId, t0.AddMinutes(10)); // outside

        var runner = new FakeRunner();
        var ex = new ClipExtractor(store, runner, new FakeUploader(),
            NullLogger<ClipExtractor>.Instance, segmentSeconds: 30);
        var files = ex.SelectSegments(store.List(camId), t0.AddSeconds(10), t0.AddSeconds(50));

        Assert.Equal(2, files.Count);
        Assert.Equal(t0, files[0].StartUtc);
        Assert.Equal(t0.AddSeconds(30), files[1].StartUtc);
    }

    [Fact]
    public async Task T7_Extractor_NoFootage_ReturnsNoFootage()
    {
        var ex = new ClipExtractor(new InMemorySegmentStore(), new FakeRunner(), new FakeUploader(),
            NullLogger<ClipExtractor>.Instance, segmentSeconds: 30);
        var r = await ex.ExtractAsync(Guid.NewGuid(),
            DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(-4),
            "https://r2/up/x", CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.ClipNoFootage, r.ErrorCode);
    }

    [Fact]
    public async Task T8_Extractor_UploadFail_ReturnsUploadFailed()
    {
        var camId = Guid.NewGuid();
        var store = new InMemorySegmentStore();
        var t0 = DateTime.UtcNow.AddMinutes(-10);
        store.Seed(camId, t0);

        var runner = new FakeRunner();
        var up = new FakeUploader { Result = false };
        var ex = new ClipExtractor(store, runner, up,
            NullLogger<ClipExtractor>.Instance, segmentSeconds: 30);
        var r = await ex.ExtractAsync(camId, t0, t0.AddSeconds(20),
            "https://r2/up/x", CancellationToken.None);

        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.ClipUploadFailed, r.ErrorCode);
        Assert.Single(up.Uploads);
    }

    [Fact]
    public async Task T9_Extractor_ConcatArgs_ThenUploadsMp4()
    {
        var camId = Guid.NewGuid();
        var store = new InMemorySegmentStore();
        var t0 = DateTime.UtcNow.AddMinutes(-10);
        store.Seed(camId, t0);
        store.Seed(camId, t0.AddSeconds(30));

        var runner = new FakeRunner();
        var up = new FakeUploader();
        var ex = new ClipExtractor(store, runner, up,
            NullLogger<ClipExtractor>.Instance, segmentSeconds: 30);
        var r = await ex.ExtractAsync(camId, t0.AddSeconds(5), t0.AddSeconds(45),
            "https://r2/up/key.mp4", CancellationToken.None);

        Assert.True(r.Success, $"expected success, got {r.ErrorCode}");
        Assert.Contains(runner.Started, s => s.Args.Contains("-f concat"));
        Assert.Single(up.Uploads);
        Assert.Equal("video/mp4", up.Uploads[0].ContentType);
        Assert.Equal("https://r2/up/key.mp4", up.Uploads[0].Url);
    }

    // ── T10: Dispatcher clip ─────────────────────────────────

    [Fact]
    public async Task T10_Dispatcher_Clip_Offline_And_Timeout()
    {
        var d = new EdgeCaptureDispatcher(DispatcherHarness.Hub(), NullLogger<EdgeCaptureDispatcher>.Instance);
        var r = await d.RequestClipAsync(Guid.NewGuid(), Guid.NewGuid(),
            DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(-4),
            "https://r2/up/x", TimeSpan.FromSeconds(1));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.AgentOffline, r.ErrorCode);

        var tenant = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");
        r = await d.RequestClipAsync(tenant, Guid.NewGuid(),
            DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(-4),
            "https://r2/up/x", TimeSpan.FromMilliseconds(120));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.AgentTimeout, r.ErrorCode);
    }

    // ── T11–T12: Service RequestClipAsync ────────────────────

    private sealed class ClipHarness : IDisposable
    {
        public readonly TestContextScope Scope;
        public readonly VanAnDbContext Db;
        public readonly DeliveryEvidenceD2ClipTests.FakeR2 R2 = new();
        public readonly FakeDispatcher Dispatcher = new();
        public readonly FakeMetering Metering = new();
        public readonly Guid Tenant;
        public readonly ParkingCamera Camera;

        public ClipHarness()
        {
            Scope = VanAnDbContextTestFactory.Create();
            Db = Scope.Context;
            Tenant = Scope.ActiveTenantId;
            Camera = new ParkingCamera(new TenantId(Tenant), "PACK-1", "Bàn đóng gói",
                "onvif", CameraTransport.GatewayDirect, "http://192.168.1.60", purpose: CameraPurpose.Packing);
            Db.ParkingCameras.Add(Camera);

            var orderId = Guid.NewGuid();
            var order = new Order(new TenantId(Tenant), null, 0);
            SetProp(order, "Id", orderId);
            SetProp(order, "OrderId", new OrderId(orderId));
            SetProp(order, "OrderType", "DELIVERY");
            Db.Orders.Add(order);
            Db.SaveChanges();
        }

        public Guid OrderId => Db.Orders.Local.First().Id;

        public DeliveryEvidenceService Service =>
            new(Db, new DeliveryEvidenceRepository(Db), new ParkingCameraRepository(Db),
                new DeliveryEvidenceD2ClipTests.FakeCapture(), R2,
                NullLogger<DeliveryEvidenceService>.Instance, Dispatcher,
                Metering);

        public void Dispose() => Scope.Dispose();
    }

    [Fact]
    public async Task T11_Service_Clip_Success_CreatesVideoEvidence()
    {
        using var h = new ClipHarness();
        var from = DateTime.UtcNow.AddMinutes(-5);
        var r = await h.Service.RequestClipAsync(h.Tenant, h.OrderId, h.Camera.Id,
            from, from.AddSeconds(60), DeliveryEvidenceStage.Packing);

        Assert.Equal(DeliveryEvidenceCaptureStatus.Ok, r.Status);
        Assert.NotNull(r.Evidence);
        Assert.Equal("video/mp4", r.Evidence!.MediaType);
        Assert.StartsWith("delivery-evidence/", r.Evidence.MediaKey);
        Assert.EndsWith(".mp4", r.Evidence.MediaKey);
        Assert.Single(h.Dispatcher.Requests);
        Assert.Contains("delivery-evidence/", h.Dispatcher.Requests[0].UploadUrl);
    }

    [Fact]
    public async Task T12_Service_Clip_NoFootage_Missing_NotThrow()
    {
        using var h = new ClipHarness();
        h.Dispatcher.Result = new EdgeClipResponse("x", false, null, 0, CameraErrorCodes.ClipNoFootage, 5);
        var from = DateTime.UtcNow.AddMinutes(-5);
        var r = await h.Service.RequestClipAsync(h.Tenant, h.OrderId, h.Camera.Id,
            from, from.AddSeconds(30), DeliveryEvidenceStage.Packing);

        Assert.Equal(DeliveryEvidenceCaptureStatus.Missing, r.Status);
        Assert.Equal(CameraErrorCodes.ClipNoFootage, r.ErrorCode);
    }

    // ── T13: Controller clip endpoint ────────────────────────

    [Fact]
    public async Task T13_Controller_Clip_Validation_And_FlagGate()
    {
        using var h = new ClipHarness();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Delivery:EvidenceEnabled"] = "true",
            ["Delivery:ClipMaxSeconds"] = "90"
        }).Build();
        var controller = new DeliveryEvidenceController(
            h.Db, h.Service, new DeliveryEvidenceRepository(h.Db), h.R2,
            new FakeHttpFactory(Guid.NewGuid()), config,
            NullLogger<DeliveryEvidenceController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.ControllerContext.HttpContext.User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim("tenant_id", h.Tenant.ToString()) }, "test"));

        // to <= from → 400
        var now = DateTime.UtcNow;
        var bad = await controller.RequestClip(h.OrderId,
            new ClipEvidenceRequest { CameraId = h.Camera.Id, FromUtc = now, ToUtc = now }, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(bad);

        // duration > 90s → 400
        bad = await controller.RequestClip(h.OrderId,
            new ClipEvidenceRequest { CameraId = h.Camera.Id, FromUtc = now.AddMinutes(-10), ToUtc = now.AddMinutes(-10).AddSeconds(120) },
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(bad);

        // happy → Created với evidence video
        var ok = await controller.RequestClip(h.OrderId,
            new ClipEvidenceRequest { CameraId = h.Camera.Id, FromUtc = now.AddMinutes(-2), ToUtc = now.AddMinutes(-2).AddSeconds(30) },
            CancellationToken.None);
        Assert.IsType<CreatedResult>(ok);
    }

    // ── T14–T16: Metering flag (phí nền tảng) ────────────────

    [Fact]
    public async Task T14_Clip_Success_EmitsClipAndBytesUsage()
    {
        using var h = new ClipHarness();
        var from = DateTime.UtcNow.AddMinutes(-5);
        await h.Service.RequestClipAsync(h.Tenant, h.OrderId, h.Camera.Id,
            from, from.AddSeconds(60), DeliveryEvidenceStage.Packing);

        var codes = h.Metering.Events.Select(e => e.ServiceCode).ToList();
        Assert.Contains(DeliveryEvidenceService.ClipServiceCode, codes);
        Assert.Contains(DeliveryEvidenceService.ClipBytesServiceCode, codes);
        var bytesEvt = h.Metering.Events.First(e => e.ServiceCode == DeliveryEvidenceService.ClipBytesServiceCode);
        Assert.Equal(1234, bytesEvt.Quantity); // FakeDispatcher Result.Bytes
        Assert.Equal(h.Tenant, bytesEvt.TenantId);
    }

    [Fact]
    public async Task T15_Clip_MeteringDeny_Throws_NoDispatcherCall()
    {
        using var h = new ClipHarness();
        h.Metering.Check = new MeteringBalanceCheck(0, 5, Deny: true, null);
        var from = DateTime.UtcNow.AddMinutes(-5);
        await Assert.ThrowsAsync<MeteringDeniedException>(() =>
            h.Service.RequestClipAsync(h.Tenant, h.OrderId, h.Camera.Id,
                from, from.AddSeconds(30), DeliveryEvidenceStage.Packing));
        Assert.Empty(h.Dispatcher.Requests); // guard chặn trước khi gọi agent
    }

    [Fact]
    public async Task T16_Controller_Clip_MeteringDeny_Returns402()
    {
        using var h = new ClipHarness();
        h.Metering.Check = new MeteringBalanceCheck(0, 5, Deny: true, null);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Delivery:EvidenceEnabled"] = "true"
        }).Build();
        var controller = new DeliveryEvidenceController(
            h.Db, h.Service, new DeliveryEvidenceRepository(h.Db), h.R2,
            new FakeHttpFactory(Guid.NewGuid()), config,
            NullLogger<DeliveryEvidenceController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.ControllerContext.HttpContext.User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim("tenant_id", h.Tenant.ToString()) }, "test"));

        var now = DateTime.UtcNow;
        var res = await controller.RequestClip(h.OrderId,
            new ClipEvidenceRequest { CameraId = h.Camera.Id, FromUtc = now.AddMinutes(-2), ToUtc = now.AddMinutes(-2).AddSeconds(30) },
            CancellationToken.None);
        var obj = Assert.IsType<ObjectResult>(res);
        Assert.Equal(402, obj.StatusCode);
    }

    // ── Shared fakes ─────────────────────────────────────────

    public sealed class FakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public List<string> UploadedKeys = new();
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"https://r2/{key}?ttl={ttlMinutes}";
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => $"https://r2/up/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/{tenantId}/{Guid.NewGuid():N}.jpg";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType)
        { UploadedKeys.Add(key); return Task.FromResult(true); }
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default) => Task.FromResult(0);
    }

    public sealed class FakeCapture : ICameraCaptureService
    {
        public Task<CameraServiceResult> CaptureAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default) =>
            Task.FromResult(CameraServiceResult.Fail(CameraErrorCodes.NotFound));
        public Task<CameraServiceResult> TestAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default) =>
            Task.FromResult(CameraServiceResult.Fail(CameraErrorCodes.NotFound));
        public Task<CameraServiceResult> CaptureForAsync(Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct = default) =>
            Task.FromResult(CameraServiceResult.Fail(CameraErrorCodes.NotFound));
    }

    public sealed class FakeMetering : IMeteringClient
    {
        public readonly List<MeteringUsageEvent> Events = new();
        public MeteringBalanceCheck? Check;

        public Task<bool> RecordUsageAsync(MeteringUsageEvent evt, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { Events.Add(evt); return Task.FromResult(true); }
        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> events, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { Events.AddRange(events); return Task.FromResult(true); }
        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId, string serviceCode, MeteringTenantAttributes? attributes = null, CancellationToken ct = default) =>
            Task.FromResult(Check);
    }

    public sealed class FakeDispatcher : IEdgeCaptureDispatcher
    {
        public readonly List<EdgeClipRequest> Requests = new();
        public EdgeClipResponse Result = new("", true, "delivery-evidence/t/o/x.mp4", 1234, null, 5);

        public bool HasAgent(Guid tenantId) => true;
        public void RegisterAgent(Guid tenantId, string connectionId) { }
        public void UnregisterAgent(string connectionId) { }
        public Task<CameraCaptureResult> RequestCaptureAsync(Guid tenantId, Guid cameraId, TimeSpan timeout, CancellationToken ct = default) =>
            Task.FromResult(CameraCaptureResult.Fail(CameraErrorCodes.AgentOffline, "", 0, ""));
        public void CompleteResponse(EdgeCaptureResponse response) { }
        public Task<EdgeClipResponse> RequestClipAsync(Guid tenantId, Guid cameraId,
            DateTime fromUtc, DateTime toUtc, string uploadUrl, TimeSpan timeout, CancellationToken ct = default)
        { Requests.Add(new EdgeClipRequest("c", cameraId, fromUtc, toUtc, uploadUrl)); return Task.FromResult(Result); }
        public void CompleteClipResponse(EdgeClipResponse response) { }
    }

    private sealed class FakeHttpFactory : IHttpClientFactory
    {
        private readonly Guid _id;
        public FakeHttpFactory(Guid id) => _id = id;
        public HttpClient CreateClient(string name) =>
            new(new FakeHandler(_id)) { BaseAddress = new Uri("http://test") };
        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Guid _id;
            public FakeHandler(Guid id) => _id = id;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent($"{{\"customerId\":\"{_id}\"}}", Encoding.UTF8, "application/json") });
        }
    }

    private static void SetProp<T>(T obj, string propName, object value) =>
        typeof(T).GetProperty(propName)?.SetValue(obj, value);

    private static class DispatcherHarness
    {
        public static IHubContext<VanAn.Gateway.Hubs.ParkingEdgeHub> Hub()
        {
            var clients = new Moq.Mock<Microsoft.AspNetCore.SignalR.IHubClients>();
            clients.Setup(c => c.Client(Moq.It.IsAny<string>()))
                .Returns(new Moq.Mock<Microsoft.AspNetCore.SignalR.ISingleClientProxy>().Object);
            var hub = new Moq.Mock<IHubContext<VanAn.Gateway.Hubs.ParkingEdgeHub>>();
            hub.Setup(h => h.Clients).Returns(clients.Object);
            return hub.Object;
        }
    }
}
