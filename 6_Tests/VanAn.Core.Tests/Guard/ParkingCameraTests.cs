using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Services.Resilience;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>A4: ParkingCamera entity + credential protector + repo tenant-scope + capture service + issue integration.</summary>
public class ParkingCameraEntityTests
{
    private static ParkingCamera NewCamera(TenantId? tenant = null) => new(
        tenant ?? new TenantId(Guid.NewGuid()), "GATE-1", "Cổng vào",
        "onvif", CameraTransport.GatewayDirect, "http://192.168.1.10",
        null, 1, "cipher-u", "cipher-p");

    [Fact]
    public void Ctor_Sets_SingleIdentity()
    {
        var cam = NewCamera();
        Assert.NotEqual(Guid.Empty, cam.Id);
    }

    [Fact]
    public void Ctor_Rejects_Empty_GateCode()
        => Assert.Throws<ArgumentException>(() => new ParkingCamera(
            new TenantId(Guid.NewGuid()), "", "x", "onvif",
            CameraTransport.GatewayDirect, "http://192.168.1.10", null, null, null, null));

    [Fact]
    public void UpdateConnection_Updates_Endpoint_But_Not_ProviderId()
    {
        var cam = NewCamera();
        cam.UpdateConnection("Mới", "http://192.168.1.11", null, 2, null, null);
        Assert.Equal("http://192.168.1.11", cam.Endpoint);
        Assert.Equal("onvif", cam.ProviderId);
    }

    [Fact]
    public void Disable_Enable_Toggles_IsEnabled()
    {
        var cam = NewCamera();
        cam.Disable();
        Assert.False(cam.IsEnabled);
        cam.Enable();
        Assert.True(cam.IsEnabled);
    }

    [Fact]
    public void MarkHealth_Records_LastHealth()
    {
        var cam = NewCamera();
        var now = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
        cam.MarkHealth(false, "CAM_UNREACHABLE", now);
        Assert.False(cam.LastHealthOk);
        Assert.Equal("CAM_UNREACHABLE", cam.LastErrorCode);
        Assert.Equal(now, cam.LastHealthAt);
        cam.MarkHealth(true, null, now);
        Assert.True(cam.LastHealthOk);
        Assert.Null(cam.LastErrorCode);
    }
}

public class CameraCredentialProtectorTests
{
    private static CameraCredentialProtector NewProtector()
        => new(new ServiceCollectionDataProtectionProvider());

    /// <summary>Minimal IDataProtectionProvider cho unit test (ephemeral keys).</summary>
    private sealed class ServiceCollectionDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => new FakeProtector(purpose);

        private sealed class FakeProtector : IDataProtector
        {
            private readonly string _purpose;
            public FakeProtector(string purpose) => _purpose = purpose;
            public IDataProtector CreateProtector(string purpose) => new FakeProtector(_purpose + ":" + purpose);
            public byte[] Protect(byte[] plaintext)
            {
                var p = System.Text.Encoding.UTF8.GetBytes(_purpose);
                var outb = new byte[p.Length + plaintext.Length];
                p.CopyTo(outb, 0);
                plaintext.CopyTo(outb, p.Length);
                return outb;
            }
            public byte[] Unprotect(byte[] protectedData)
            {
                var p = System.Text.Encoding.UTF8.GetBytes(_purpose);
                if (protectedData.Length < p.Length || !protectedData.AsSpan(0, p.Length).SequenceEqual(p))
                    throw new System.Security.Cryptography.CryptographicException("bad payload");
                return protectedData[p.Length..];
            }
        }
    }

    [Fact]
    public void Roundtrip_Works()
    {
        var p = NewProtector();
        var cipher = p.Protect("admin:secret");
        Assert.NotNull(cipher);
        Assert.NotEqual("admin:secret", cipher);
        Assert.Equal("admin:secret", p.Unprotect(cipher));
    }

    [Fact]
    public void Null_Passthrough()
    {
        var p = NewProtector();
        Assert.Null(p.Protect(null));
        Assert.Null(p.Unprotect(null));
    }

    [Fact]
    public void Corrupt_Cipher_Throws_CameraCredentialException()
    {
        var p = NewProtector();
        Assert.Throws<CameraCredentialException>(() => p.Unprotect("garbage-not-cipher"));
    }
}

public class ParkingCameraRepositoryTests
{
    [Fact]
    public async Task GetById_CrossTenant_Returns_Null()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var tenantA = scope.TenantProvider!.TenantId;
        var repo = new ParkingCameraRepository(scope.Context);

        var cam = new ParkingCamera(new TenantId(tenantA), "G1", "Gate", "onvif",
            CameraTransport.GatewayDirect, "http://192.168.1.10", null, null, null, null);
        await repo.AddAsync(cam);
        await repo.SaveChangesAsync();

        Assert.NotNull(await repo.GetByIdAsync(cam.Id, tenantA));
        Assert.Null(await repo.GetByIdAsync(cam.Id, Guid.NewGuid())); // cross-tenant → null (INV-CAM-02)
    }

    [Fact]
    public async Task List_Only_Own_Tenant()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var tenantA = scope.TenantProvider!.TenantId;
        var repo = new ParkingCameraRepository(scope.Context);
        await repo.AddAsync(new ParkingCamera(new TenantId(tenantA), "G1", "a", "onvif",
            CameraTransport.GatewayDirect, "http://192.168.1.10", null, null, null, null));
        await repo.SaveChangesAsync();

        Assert.Single(await repo.ListAsync(tenantA));
        Assert.Empty(await repo.ListAsync(Guid.NewGuid()));
    }
}

public class CameraCaptureServiceTests
{
    private sealed class FakeBreaker : ICircuitBreakerService
    {
        public bool Open;
        public void RecordFailure(string providerId) { }
        public void RecordSuccess(string providerId) { }
        public bool IsOpen(string providerId) => Open;
        public CircuitBreakerState GetState(string providerId) => Open ? CircuitBreakerState.Open : CircuitBreakerState.Closed;
        public void Reset(string providerId) => Open = false;
        public int GetFailureCount(string providerId) => 0;
    }

    private sealed class FakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public bool UploadOk = true;
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"https://r2/{key}";
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => $"https://r2up/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/{tenantId}/{Guid.NewGuid():N}.jpg";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType) => Task.FromResult(UploadOk);
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class FakeFactory : ICameraProviderFactory
    {
        public bool ThrowOnCreate;
        public ICameraProvider CreateProvider(string providerId)
        {
            if (ThrowOnCreate) throw new ArgumentException("not registered");
            return new CaptureProviderStub();
        }
        public IReadOnlyList<CameraProviderInfo> GetProviders() => Array.Empty<CameraProviderInfo>();
        public bool IsProviderRegistered(string providerId) => true;
    }

    private sealed class CaptureProviderStub : ICameraProvider
    {
        public static byte[]? OverrideJpeg;
        public static bool Throw;
        public string ProviderId => "fake-cam";
        public string ProviderName => "stub";
        public CameraCapabilities Capabilities => new(true, false, false, false, false, false, 1, 10, CameraTransport.GatewayDirect);
        public Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default)
        {
            if (Throw) throw new InvalidOperationException("boom");
            if (target.Endpoint.Contains("bad"))
                return Task.FromResult(CameraCaptureResult.Fail(CameraErrorCodes.Unreachable, "no route", 5, ProviderId));
            return Task.FromResult(CameraCaptureResult.Ok(OverrideJpeg ?? new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 0xFF, 0xD9 }, 7, ProviderId));
        }
        public Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default)
            => Task.FromResult(new CameraTestResult(true, true, 7, null, null));
    }

    private sealed class NullProtector : ICameraCredentialProtector
    {
        public string? Protect(string? plaintext) => plaintext;
        public string? Unprotect(string? cipher) => cipher;
    }

    private static async Task<(CameraCaptureService svc, ParkingCamera cam, ParkingCameraRepository repo, FakeBreaker breaker, FakeR2 r2)> Setup(
        string endpoint = "http://192.168.1.10")
    {
        var scope = VanAnDbContextTestFactory.Create();
        var tenant = scope.TenantProvider!.TenantId;
        var repo = new ParkingCameraRepository(scope.Context);
        var cam = new ParkingCamera(new TenantId(tenant), "G1", "Gate", "fake-cam",
            CameraTransport.GatewayDirect, endpoint, null, null, "u", "p");
        await repo.AddAsync(cam);
        await repo.SaveChangesAsync();
        var breaker = new FakeBreaker();
        var r2 = new FakeR2();
        var svc = new CameraCaptureService(repo, new FakeFactory(), new NullProtector(), breaker, r2,
            NullLogger<CameraCaptureService>.Instance);
        // scope leaked intentionally for test lifetime simplicity — in-memory DB dies with test
        return (svc, cam, repo, breaker, r2);
    }

    [Fact]
    public async Task Capture_Success_Uploads_Parking_Key()
    {
        var (svc, cam, _, _, _) = await Setup();
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.True(r.Success);
        Assert.StartsWith("parking/", r.PhotoKey);
    }

    [Fact]
    public async Task Capture_CameraNotFound_Returns_NotFound()
    {
        var (svc, _, _, _, _) = await Setup();
        var r = await svc.CaptureAsync(Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal(CameraErrorCodes.NotFound, r.ErrorCode);
    }

    [Fact]
    public async Task Capture_Disabled_Camera_Returns_Disabled()
    {
        var (svc, cam, repo, _, _) = await Setup();
        cam.Disable();
        await repo.SaveChangesAsync();
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.Equal(CameraErrorCodes.Disabled, r.ErrorCode);
    }

    [Fact]
    public async Task Capture_CircuitOpen_Skips_Provider()
    {
        var (svc, cam, _, breaker, _) = await Setup();
        breaker.Open = true;
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.Equal(CameraErrorCodes.Disabled, r.ErrorCode);
    }

    [Fact]
    public async Task Capture_ProviderFail_Marks_Health()
    {
        var (svc, cam, repo, _, _) = await Setup("http://192.168.1.bad");
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.Equal(CameraErrorCodes.Unreachable, r.ErrorCode);
        Assert.False(cam.LastHealthOk);
        Assert.Equal(CameraErrorCodes.Unreachable, cam.LastErrorCode);
    }

    [Fact]
    public async Task Capture_ProviderThrow_Mapped_Not_Propagated()
    {
        var (svc, cam, _, _, _) = await Setup();
        CaptureProviderStub.Throw = true;
        try
        {
            var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
            Assert.False(r.Success);
            Assert.Equal(CameraErrorCodes.Unreachable, r.ErrorCode);
        }
        finally { CaptureProviderStub.Throw = false; }
    }

    [Fact]
    public async Task Capture_NonJpeg_From_Provider_Rejected()
    {
        var (svc, cam, _, _, _) = await Setup();
        CaptureProviderStub.OverrideJpeg = new byte[] { 1, 2, 3, 4 };
        try
        {
            var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
            Assert.Equal(CameraErrorCodes.InvalidResponse, r.ErrorCode);
        }
        finally { CaptureProviderStub.OverrideJpeg = null; }
    }

    [Fact]
    public async Task Capture_UploadFail_Returns_Error()
    {
        var (svc, cam, _, _, r2) = await Setup();
        r2.UploadOk = false;
        var r = await svc.CaptureAsync(cam.TenantId.Value, cam.Id);
        Assert.Equal(CameraErrorCodes.InvalidResponse, r.ErrorCode);
    }

    [Fact]
    public async Task Test_Uses_Preview_Key_Prefix()
    {
        var (svc, cam, _, _, _) = await Setup();
        var r = await svc.TestAsync(cam.TenantId.Value, cam.Id);
        Assert.StartsWith("parking-preview/", r.PhotoKey);
    }
}

public class GuardServiceCameraCaptureTests
{
    private sealed class StubCapture : ICameraCaptureService
    {
        public CameraServiceResult Next = CameraServiceResult.Ok("parking/t/c/x.jpg", 10);
        public int Calls;
        public Task<CameraServiceResult> CaptureAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Next);
        }
        public Task<CameraServiceResult> TestAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
            => Task.FromResult(Next);
        public Task<CameraServiceResult> CaptureForAsync(Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct = default)
            => Task.FromResult(Next);
    }

    private static async Task<(GuardService svc, StubCapture cap, VehicleSessionRepository sessions, Guid tenant)> Setup(bool flagOn)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var tenant = scope.TenantProvider!.TenantId;
        var sessions = new VehicleSessionRepository(scope.Context, NullLogger<VehicleSessionRepository>.Instance);
        var scanLogs = new GuardScanLogRepository(scope.Context, NullLogger<GuardScanLogRepository>.Instance);
        var r2 = new CameraCaptureServiceTestsFakeR2();
        var cap = new StubCapture();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Parking:CameraCaptureEnabled"] = flagOn ? "true" : "false" })
            .Build();
        var svc = new GuardService(sessions, scanLogs, r2, NullLogger<GuardService>.Instance,
            cameraCapture: cap, configuration: config);
        return (svc, cap, sessions, tenant);
    }

    private sealed class CameraCaptureServiceTestsFakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"u/{key}";
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => $"u/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/{tenantId}/{Guid.NewGuid():N}.jpg";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType) => Task.FromResult(true);
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default) => Task.FromResult(0);
    }

    [Fact]
    public async Task Issue_With_Camera_Success_Uses_Camera_PhotoKey()
    {
        var (svc, cap, sessions, tenant) = await Setup(flagOn: true);
        var cameraId = Guid.NewGuid();
        var result = await svc.IssueAsync(tenant, Guid.NewGuid(),
            new IssueRequest("51A-12345", null, null, null, cameraId));

        Assert.Equal(1, cap.Calls);
        Assert.False(result.EvidenceMissing);
        var session = (await sessions.GetByIdAsync(result.SessionId, tenant))!;
        Assert.Equal("parking/t/c/x.jpg", session.PlatePhotoKey);
    }

    [Fact]
    public async Task Issue_Camera_Failure_Still_Issues_With_EvidenceMissing()
    {
        var (svc, cap, _, tenant) = await Setup(flagOn: true);
        cap.Next = CameraServiceResult.Fail(CameraErrorCodes.Unreachable, "down", 3);
        var result = await svc.IssueAsync(tenant, Guid.NewGuid(),
            new IssueRequest("51A-12345", null, null, null, Guid.NewGuid()));

        Assert.True(result.EvidenceMissing);
        Assert.Equal(CameraErrorCodes.Unreachable, result.CaptureErrorCode);
        Assert.NotEqual(Guid.Empty, result.SessionId); // vẫn issue (G5-3)
    }

    [Fact]
    public async Task Issue_FlagOff_Skips_Camera()
    {
        var (svc, cap, _, tenant) = await Setup(flagOn: false);
        var result = await svc.IssueAsync(tenant, Guid.NewGuid(),
            new IssueRequest("51A-12345", "plates/x.jpg", null, null, Guid.NewGuid()));

        Assert.Equal(0, cap.Calls);
        Assert.False(result.EvidenceMissing);
    }

    [Fact]
    public async Task Issue_CameraFail_But_Client_Photo_Present_Not_Missing()
    {
        var (svc, cap, _, tenant) = await Setup(flagOn: true);
        cap.Next = CameraServiceResult.Fail(CameraErrorCodes.Timeout, null, 0);
        var result = await svc.IssueAsync(tenant, Guid.NewGuid(),
            new IssueRequest("51A-12345", "plates/manual.jpg", null, null, Guid.NewGuid()));

        Assert.False(result.EvidenceMissing); // client photo đã có → không missing
        Assert.Equal(CameraErrorCodes.Timeout, result.CaptureErrorCode);
    }
}
