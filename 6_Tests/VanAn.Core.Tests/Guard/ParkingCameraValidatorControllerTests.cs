using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Controllers;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>A4 §7.3: SSRF endpoint validator — LAN-only, chặn metadata/loopback/userinfo/public.</summary>
public class CameraEndpointValidatorTests
{
    private readonly CameraEndpointValidator _validator = new();

    private async Task<CameraEndpointValidation> Check(string url)
        => await _validator.ValidateAsync(new Uri(url));

    [Fact]
    public async Task Allow_Private_192168()
        => Assert.True((await Check("http://192.168.1.50/onvif")).IsValid);

    [Fact]
    public async Task Allow_Private_10()
        => Assert.True((await Check("http://10.0.0.5")).IsValid);

    [Fact]
    public async Task Allow_Private_17216()
        => Assert.True((await Check("https://172.16.9.9")).IsValid);

    [Fact]
    public async Task Block_Public_Ip()
    {
        var r = await Check("http://8.8.8.8");
        Assert.False(r.IsValid);
        Assert.Equal(CameraErrorCodes.SsrfBlocked, r.ErrorCode);
    }

    [Fact]
    public async Task Block_Metadata_169254()
        => Assert.False((await Check("http://169.254.169.254/latest/meta-data")).IsValid);

    [Fact]
    public async Task Block_Loopback_127()
        => Assert.False((await Check("http://127.0.0.1:8080")).IsValid);

    [Fact]
    public async Task Block_UserInfo_In_Url()
        => Assert.False((await Check("http://admin:pass@192.168.1.5")).IsValid);

    [Fact]
    public async Task Block_NonHttp_Scheme()
        => Assert.False((await Check("rtsp://192.168.1.5/stream")).IsValid);

    [Fact]
    public async Task Block_Hostname_Localhost_Resolves_Loopback()
        => Assert.False((await Check("http://localhost")).IsValid);

    [Fact]
    public async Task Block_Unresolvable_Hostname()
        => Assert.False((await Check("http://nonexistent.invalid.tld")).IsValid);

    [Fact]
    public async Task Block_ZeroNet_And_Multicast()
    {
        Assert.False((await Check("http://0.1.2.3")).IsValid);
        Assert.False((await Check("http://239.1.1.1")).IsValid);
    }
}

/// <summary>A4 §7.5: controller — ProviderId immutable, DTO không chứa password, disable không xoá, SSRF 400.</summary>
public class ParkingCameraControllerTests
{
    private static Guid Tenant; // gán từ scope.TenantProvider trong Build — phải khớp EF query filter

    private sealed class FakeProtector : ICameraCredentialProtector
    {
        public string? Protect(string? plaintext) => plaintext is null ? null : $"enc({plaintext})";
        public string? Unprotect(string? cipher) => cipher;
    }

    private sealed class StubFactory : ICameraProviderFactory
    {
        public ICameraProvider CreateProvider(string providerId) => throw new ArgumentException("no");
        public IReadOnlyList<CameraProviderInfo> GetProviders() =>
            new List<CameraProviderInfo> { new("onvif", "ONVIF", null!) };
        public bool IsProviderRegistered(string providerId) => providerId == "onvif";
    }

    private sealed class StubCapture : ICameraCaptureService
    {
        public Task<CameraServiceResult> CaptureAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
            => Task.FromResult(CameraServiceResult.Ok("parking/t/c/k.jpg", 12));
        public Task<CameraServiceResult> TestAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
            => Task.FromResult(CameraServiceResult.Ok("parking-preview/t/c/k.jpg", 12));
        public Task<CameraServiceResult> CaptureForAsync(Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct = default)
            => Task.FromResult(CameraServiceResult.Ok($"{keyPrefix}/t/c/k.jpg", 12));
    }

    private sealed class StubR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"https://r2/{key}?ttl={ttlMinutes}";
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => $"u/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/x.jpg";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType) => Task.FromResult(true);
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default) => Task.FromResult(0);
    }

    private static ParkingCameraController Build(TestContextScope scope, out ParkingCameraRepository repo)
    {
        Tenant = scope.TenantProvider!.TenantId;
        repo = new ParkingCameraRepository(scope.Context);
        var audit = new Mock<IAuditTrailService>();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Parking:CameraEnabled"] = "true" })
            .Build();
        var controller = new ParkingCameraController(
            repo, new StubFactory(), new FakeProtector(), new CameraEndpointValidator(),
            new StubCapture(), new StubR2(), audit.Object, config,
            NullLogger<ParkingCameraController>.Instance);

        var claims = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim("tenant_id", Tenant.ToString()) }, "test"));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claims }
        };
        return controller;
    }

    private static ParkingCameraUpsertRequest Req(string endpoint = "http://192.168.1.60") => new(
        "GATE-1", "Cổng", "onvif", CameraTransport.GatewayDirect,
        endpoint, null, 1, "admin", "secret");

    [Fact]
    public async Task ListProviders_Returns_Registered()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var ok = Assert.IsType<OkObjectResult>(c.ListProviders());
        Assert.NotNull(ok.Value);
    }

    [Fact]
    public async Task Create_Response_Never_Contains_Password()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var ok = Assert.IsType<OkObjectResult>(await c.Create(Req(), default));
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.DoesNotContain("secret", json);
        Assert.DoesNotContain("assword", json.Split("HasPassword")[0]); // no Password field value
    }

    [Fact]
    public async Task Create_Ssrf_Public_Endpoint_Returns_400()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var result = await c.Create(Req("http://169.254.169.254"), default);
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("CAM_SSRF_BLOCKED", bad.Value!.ToString());
    }

    [Fact]
    public async Task Create_Unknown_Provider_Returns_400()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var req = Req() with { ProviderId = "nope" };
        Assert.IsType<BadRequestObjectResult>(await c.Create(req, default));
    }

    [Fact]
    public async Task Update_Changing_ProviderId_Returns_400()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var created = Assert.IsType<OkObjectResult>(await c.Create(Req(), default));
        var dto = Assert.IsType<ParkingCameraDto>(created.Value);

        var bad = await c.Update(dto.Id, Req() with { ProviderId = "http-snapshot" }, default);
        Assert.IsType<BadRequestObjectResult>(bad);
    }

    [Fact]
    public async Task Disable_Keeps_Record_In_List()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var created = Assert.IsType<OkObjectResult>(await c.Create(Req(), default));
        var dto = Assert.IsType<ParkingCameraDto>(created.Value);

        Assert.IsType<OkObjectResult>(await c.Disable(dto.Id, default));
        var list = Assert.IsType<OkObjectResult>(await c.List(default));
        Assert.Single((IEnumerable<ParkingCameraDto>)list.Value!);
    }

    [Fact]
    public async Task Delete_Removes_Record()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var created = Assert.IsType<OkObjectResult>(await c.Create(Req(), default));
        var dto = Assert.IsType<ParkingCameraDto>(created.Value);

        Assert.IsType<NoContentResult>(await c.Delete(dto.Id, default));
        var list = Assert.IsType<OkObjectResult>(await c.List(default));
        Assert.Empty((IEnumerable<ParkingCameraDto>)list.Value!);
    }

    [Fact]
    public async Task Capture_Returns_PhotoKey()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out _);
        var created = Assert.IsType<OkObjectResult>(await c.Create(Req(), default));
        var dto = Assert.IsType<ParkingCameraDto>(created.Value);

        var ok = Assert.IsType<OkObjectResult>(await c.Capture(dto.Id, default));
        Assert.Contains("parking/", ok.Value!.ToString());
    }

    [Fact]
    public async Task CrossTenant_Get_Returns_404()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var c = Build(scope, out var repo);
        // Seed camera dưới tenant khác qua repo (bypass controller filter)
        var other = new ParkingCamera(new TenantId(Guid.NewGuid()), "GX", "x", "onvif",
            CameraTransport.GatewayDirect, "http://192.168.1.9", null, null, null, null);
        await repo.AddAsync(other);
        await repo.SaveChangesAsync();

        Assert.IsType<NotFoundResult>(await c.Get(other.Id, default));
    }

    [Fact]
    public void ProviderId_Has_No_Public_Setter()
    {
        var prop = typeof(ParkingCamera).GetProperty(nameof(ParkingCamera.ProviderId))!;
        Assert.False(prop.SetMethod?.IsPublic == true);
    }
}
