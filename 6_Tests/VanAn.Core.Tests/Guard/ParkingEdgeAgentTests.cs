using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Services.Resilience;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Hubs;
using VanAn.Gateway.Services.Camera;
using VanAn.ParkingEdge;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.CoreHub.Tests.Guard;

/// <summary>B1: ParkingEdgeAgent entity — ctor/Touch/Disable/RotateKey.</summary>
public class ParkingEdgeAgentEntityTests
{
    [Fact]
    public void Constructor_Sets_Id_From_BusinessKey()
    {
        var a = new ParkingEdgeAgent(new TenantId(Guid.NewGuid()), "box-1", "hash");
        Assert.Equal(a.ParkingEdgeAgentId.Value, a.Id);
        Assert.True(a.IsEnabled);
        Assert.Null(a.LastSeenAt);
    }

    [Fact]
    public void Touch_Updates_LastSeenAt()
    {
        var a = new ParkingEdgeAgent(new TenantId(Guid.NewGuid()), "box-1", "hash");
        var at = DateTime.UtcNow;
        a.Touch(at);
        Assert.Equal(at, a.LastSeenAt);
    }

    [Fact]
    public void Disable_And_RotateKey()
    {
        var a = new ParkingEdgeAgent(new TenantId(Guid.NewGuid()), "box-1", "hash");
        a.Disable();
        Assert.False(a.IsEnabled);
        a.RotateKey("hash2");
        Assert.Equal("hash2", a.KeyHash);
    }
}

/// <summary>B1: repo — GetByIdAsync bypass tenant filter (key là credential).</summary>
public class ParkingEdgeAgentRepositoryTests
{
    [Fact]
    public async Task GetById_AnonymousTenant_FindsAgent()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var realTenant = scope.TenantProvider!.TenantId;
        scope.TenantProvider.SetTenant(Guid.Empty); // anonymous connection
        var repo = new ParkingEdgeAgentRepository(scope.Context);
        var agent = new ParkingEdgeAgent(new TenantId(realTenant), "box-1", "h");
        await repo.AddAsync(agent);
        await repo.SaveChangesAsync();

        var found = await repo.GetByIdAsync(agent.Id);
        Assert.NotNull(found);
    }

    [Fact]
    public async Task GetById_TenantScoped_CrossTenant_ReturnsNull()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var realTenant = scope.TenantProvider!.TenantId;
        var repo = new ParkingEdgeAgentRepository(scope.Context);
        var agent = new ParkingEdgeAgent(new TenantId(realTenant), "box-1", "h");
        await repo.AddAsync(agent);
        await repo.SaveChangesAsync();

        Assert.Null(await repo.GetByIdAsync(agent.Id, Guid.NewGuid()));
        Assert.NotNull(await repo.GetByIdAsync(agent.Id, realTenant));
    }
}

/// <summary>B1 §8.1: dispatcher — offline/timeout/response/too-large/no-password.</summary>
public class EdgeCaptureDispatcherTests
{
    private static EdgeCaptureDispatcher NewDispatcher(
        out Mock<ISingleClientProxy> proxy, out List<EdgeCaptureRequest> sent)
    {
        var captured = new List<EdgeCaptureRequest>();
        sent = captured;
        proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(p => p.SendCoreAsync("CaptureRequest",
                It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, args, _) =>
                captured.Add((EdgeCaptureRequest)args[0]))
            .Returns(Task.CompletedTask);

        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Client(It.IsAny<string>())).Returns(proxy.Object);
        var hub = new Mock<IHubContext<ParkingEdgeHub>>();
        hub.Setup(h => h.Clients).Returns(clients.Object);
        return new EdgeCaptureDispatcher(hub.Object, NullLogger<EdgeCaptureDispatcher>.Instance);
    }

    [Fact]
    public async Task Dispatcher_AgentOffline_ReturnsAgentOffline()
    {
        var d = NewDispatcher(out _, out _);
        var r = await d.RequestCaptureAsync(Guid.NewGuid(), Guid.NewGuid(), TimeSpan.FromSeconds(1));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.AgentOffline, r.ErrorCode);
    }

    [Fact]
    public async Task Dispatcher_Timeout_ReturnsAgentTimeout()
    {
        var d = NewDispatcher(out _, out _);
        var tenant = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");
        var r = await d.RequestCaptureAsync(tenant, Guid.NewGuid(), TimeSpan.FromMilliseconds(150));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.AgentTimeout, r.ErrorCode);
    }

    [Fact]
    public async Task Dispatcher_AgentConnected_ReturnsCapture()
    {
        var d = NewDispatcher(out _, out var sent);
        var tenant = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");

        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xD9 };
        var task = d.RequestCaptureAsync(tenant, Guid.NewGuid(), TimeSpan.FromSeconds(5));
        var req = await WaitForAsync(() => sent.FirstOrDefault());
        d.CompleteResponse(new EdgeCaptureResponse(
            req!.CorrelationId, true, Convert.ToBase64String(jpeg), null, 42));

        var r = await task;
        Assert.True(r.Success);
        Assert.Equal(jpeg, r.JpegBytes);
        Assert.Equal(42, r.LatencyMs);
    }

    [Fact]
    public async Task Dispatcher_ResponseTooLarge_Rejected()
    {
        var d = NewDispatcher(out _, out var sent);
        var tenant = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");
        var task = d.RequestCaptureAsync(tenant, Guid.NewGuid(), TimeSpan.FromSeconds(5));
        var req = await WaitForAsync(() => sent.FirstOrDefault());
        var big = Convert.ToBase64String(new byte[2 * 1024 * 1024 + 1]);
        d.CompleteResponse(new EdgeCaptureResponse(req!.CorrelationId, true, big, null, 1));
        var r = await task;
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.TooLarge, r.ErrorCode);
    }

    [Fact]
    public async Task Dispatcher_AgentError_MapsErrorCode()
    {
        var d = NewDispatcher(out _, out var sent);
        var tenant = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");
        var task = d.RequestCaptureAsync(tenant, Guid.NewGuid(), TimeSpan.FromSeconds(5));
        var req = await WaitForAsync(() => sent.FirstOrDefault());
        d.CompleteResponse(new EdgeCaptureResponse(req!.CorrelationId, false, null,
            CameraErrorCodes.Unreachable, 10));
        var r = await task;
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.Unreachable, r.ErrorCode);
    }

    [Fact]
    public async Task Dispatcher_Payload_DoesNotContainPassword()
    {
        var d = NewDispatcher(out _, out var sent);
        var tenant = Guid.NewGuid();
        var camId = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");
        var task = d.RequestCaptureAsync(tenant, camId, TimeSpan.FromSeconds(5));
        var req = await WaitForAsync(() => sent.FirstOrDefault());
        var json = JsonSerializer.Serialize(req);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("endpoint", json, StringComparison.OrdinalIgnoreCase);
        d.CompleteResponse(new EdgeCaptureResponse(req!.CorrelationId, false, null, "x", 0));
        await task;
    }

    [Fact]
    public void Dispatcher_UnknownCorrelation_NoThrow()
    {
        var d = NewDispatcher(out _, out _);
        d.CompleteResponse(new EdgeCaptureResponse("nope", true, "AAAA", null, 0)); // no throw
    }

    [Fact]
    public void Dispatcher_Unregister_RemovesAgent()
    {
        var d = NewDispatcher(out _, out _);
        var tenant = Guid.NewGuid();
        d.RegisterAgent(tenant, "conn-1");
        Assert.True(d.HasAgent(tenant));
        d.UnregisterAgent("conn-1");
        Assert.False(d.HasAgent(tenant));
    }

    private static async Task<T?> WaitForAsync<T>(Func<T?> probe) where T : class
    {
        for (var i = 0; i < 100; i++)
        {
            var v = probe();
            if (v is not null) return v;
            await Task.Delay(20);
        }
        return null;
    }
}

/// <summary>B1 §8.2: EdgeCameraExecutor — pure capture, không cần SignalR.</summary>
public class EdgeCameraExecutorTests
{
    private sealed class FactoryStub : ICameraProviderFactory
    {
        public Func<CameraTarget, Task<CameraCaptureResult>>? OnCapture;
        public bool ThrowOnCreate;
        public ICameraProvider CreateProvider(string providerId)
        {
            if (ThrowOnCreate) throw new ArgumentException("not registered");
            return new ProviderStub(OnCapture);
        }
        public IReadOnlyList<CameraProviderInfo> GetProviders() => Array.Empty<CameraProviderInfo>();
        public bool IsProviderRegistered(string providerId) => true;
    }

    private sealed class ProviderStub : ICameraProvider
    {
        private readonly Func<CameraTarget, Task<CameraCaptureResult>>? _onCapture;
        public ProviderStub(Func<CameraTarget, Task<CameraCaptureResult>>? onCapture) => _onCapture = onCapture;
        public string ProviderId => "stub";
        public string ProviderName => "stub";
        public CameraCapabilities Capabilities => new(true, false, false, false, false, false, 1, 10, CameraTransport.EdgeAgent);
        public Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default) =>
            _onCapture?.Invoke(target) ?? Task.FromResult(
                CameraCaptureResult.Ok(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xD9 }, 5, ProviderId));
        public Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default) =>
            Task.FromResult(new CameraTestResult(true, true, 1, null, null));
    }

    private static EdgeCameraExecutor NewExecutor(CameraMap map, FactoryStub factory) =>
        new(map, factory, NullLogger<EdgeCameraExecutor>.Instance);

    private static CameraMap NewMap(Guid cameraId) =>
        new(Guid.NewGuid(), new[]
        {
            new EdgeCameraConfig
            {
                CameraId = cameraId, ProviderId = "stub",
                Endpoint = "http://192.168.1.10", Username = "u", Password = "secret-pw"
            }
        });

    [Fact]
    public async Task Agent_UnknownCameraId_ReturnsUnsupported()
    {
        var ex = NewExecutor(NewMap(Guid.NewGuid()), new FactoryStub());
        var r = await ex.ExecuteAsync(new EdgeCaptureRequest("c1", Guid.NewGuid()));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.Unsupported, r.ErrorCode);
        Assert.Equal("c1", r.CorrelationId);
    }

    [Fact]
    public async Task Agent_KnownCamera_CapturesAndResponds()
    {
        var camId = Guid.NewGuid();
        var ex = NewExecutor(NewMap(camId), new FactoryStub());
        var r = await ex.ExecuteAsync(new EdgeCaptureRequest("c2", camId));
        Assert.True(r.Success);
        Assert.NotNull(r.JpegBase64);
        Assert.True(Convert.FromBase64String(r.JpegBase64!).Length > 0);
    }

    [Fact]
    public async Task Agent_ProviderFail_ReturnsErrorCode_NoThrow()
    {
        var camId = Guid.NewGuid();
        var f = new FactoryStub
        {
            OnCapture = _ => Task.FromResult(CameraCaptureResult.Fail(CameraErrorCodes.AuthFailed, "401", 3, "stub"))
        };
        var ex = NewExecutor(NewMap(camId), f);
        var r = await ex.ExecuteAsync(new EdgeCaptureRequest("c3", camId));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.AuthFailed, r.ErrorCode);
        Assert.Null(r.JpegBase64);
    }

    [Fact]
    public async Task Agent_ProviderThrows_MappedNotPropagated()
    {
        var camId = Guid.NewGuid();
        var f = new FactoryStub { OnCapture = _ => throw new InvalidOperationException("boom") };
        var ex = NewExecutor(NewMap(camId), f);
        var r = await ex.ExecuteAsync(new EdgeCaptureRequest("c4", camId));
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.Unreachable, r.ErrorCode);
    }
}

/// <summary>B1 §8.3: CameraCaptureService transport=EdgeAgent → dispatcher, không decrypt.</summary>
public class EdgeAgentCapturePathTests
{
    private sealed class DispatcherStub : IEdgeCaptureDispatcher
    {
        public Func<Task<CameraCaptureResult>>? OnRequest;
        public bool Called;
        public bool HasAgent(Guid tenantId) => true;
        public void RegisterAgent(Guid tenantId, string connectionId) { }
        public void UnregisterAgent(string connectionId) { }
        public void CompleteResponse(EdgeCaptureResponse response) { }
        public Task<CameraCaptureResult> RequestCaptureAsync(
            Guid tenantId, Guid cameraId, TimeSpan timeout, CancellationToken ct = default)
        {
            Called = true;
            return OnRequest?.Invoke() ?? Task.FromResult(
                CameraCaptureResult.Ok(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xD9 }, 9, "edge-agent"));
        }
        public Task<EdgeClipResponse> RequestClipAsync(
            Guid tenantId, Guid cameraId, DateTime fromUtc, DateTime toUtc,
            string uploadUrl, TimeSpan timeout, CancellationToken ct = default) =>
            Task.FromResult(new EdgeClipResponse("", false, null, 0, CameraErrorCodes.AgentOffline, 0));
        public void CompleteClipResponse(EdgeClipResponse response) { }
    }

    private sealed class ThrowingProtector : ICameraCredentialProtector
    {
        public string? Protect(string? plaintext) => plaintext;
        public string? Unprotect(string? cipher) =>
            throw new InvalidOperationException("MUST NOT decrypt for EdgeAgent transport");
    }

    private sealed class FakeBreaker : ICircuitBreakerService
    {
        public void RecordFailure(string providerId) { }
        public void RecordSuccess(string providerId) { }
        public bool IsOpen(string providerId) => false;
        public CircuitBreakerState GetState(string providerId) => CircuitBreakerState.Closed;
        public void Reset(string providerId) { }
        public int GetFailureCount(string providerId) => 0;
    }

    private sealed class FakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"https://r2/{key}";
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => $"https://r2u/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/{tenantId}/k.jpg";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType) => Task.FromResult(true);
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class FactoryStub : ICameraProviderFactory
    {
        public ICameraProvider CreateProvider(string providerId) =>
            throw new InvalidOperationException("MUST NOT create provider for EdgeAgent transport");
        public IReadOnlyList<CameraProviderInfo> GetProviders() => Array.Empty<CameraProviderInfo>();
        public bool IsProviderRegistered(string providerId) => true;
    }

    private static async Task<(CameraCaptureService svc, ParkingCamera cam, DispatcherStub dsp)> Setup(
        Func<Task<CameraCaptureResult>>? onRequest = null)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var tenant = scope.TenantProvider!.TenantId;
        var repo = new ParkingCameraRepository(scope.Context);
        var cam = new ParkingCamera(new TenantId(tenant), "G1", "Gate", "onvif",
            CameraTransport.EdgeAgent, "edge://agent", null, null, null, null);
        await repo.AddAsync(cam);
        await repo.SaveChangesAsync();
        var dsp = new DispatcherStub { OnRequest = onRequest };
        var svc = new CameraCaptureService(repo, new FactoryStub(), new ThrowingProtector(),
            new FakeBreaker(), new FakeR2(), NullLogger<CameraCaptureService>.Instance, dsp);
        return (svc, cam, dsp);
    }

    [Fact]
    public async Task Capture_TransportEdgeAgent_DispatchesToHub()
    {
        var (svc, cam, dsp) = await Setup();
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.True(dsp.Called);
        Assert.True(r.Success);
        Assert.StartsWith("parking/", r.PhotoKey);
    }

    [Fact]
    public async Task Capture_AgentOffline_DoesNotThrow_ReturnsFail()
    {
        var (svc, cam, _) = await Setup(() => Task.FromResult(
            CameraCaptureResult.Fail(CameraErrorCodes.AgentOffline, "offline", 0, "edge-agent")));
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.False(r.Success);
        Assert.Equal(CameraErrorCodes.AgentOffline, r.ErrorCode);
    }
}
