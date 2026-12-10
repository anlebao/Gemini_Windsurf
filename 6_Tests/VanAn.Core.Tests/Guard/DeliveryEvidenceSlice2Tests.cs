using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Core.Tests.Community; // FakeOrderWorkflowService + FakeTenantProvider (shared fakes)
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.CoreHub.Tests.Guard;

/// <summary>D1 slice 2 §7.2 + §7.3 — upload/capture API + transition wiring.</summary>
public class DeliveryEvidenceSlice2Tests
{
    // ── Fakes ────────────────────────────────────────────────

    private sealed class FakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public bool UploadResult = true;
        public List<string> UploadedKeys = new();
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"https://r2/{key}?ttl={ttlMinutes}";
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => $"https://r2/up/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/{tenantId}/{Guid.NewGuid():N}.jpg";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType)
        { UploadedKeys.Add(key); return Task.FromResult(UploadResult); }
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class FakeCapture : ICameraCaptureService
    {
        public CameraServiceResult NextResult = CameraServiceResult.Ok("delivery-evidence/t/c/x.jpg", 10);
        public string? LastKeyPrefix;
        public int CaptureForCalls;
        public Task<CameraServiceResult> CaptureAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
            => Task.FromResult(NextResult);
        public Task<CameraServiceResult> TestAsync(Guid tenantId, Guid cameraId, CancellationToken ct = default)
            => Task.FromResult(NextResult);
        public Task<CameraServiceResult> CaptureForAsync(Guid tenantId, Guid cameraId, string keyPrefix, CancellationToken ct = default)
        { LastKeyPrefix = keyPrefix; CaptureForCalls++; return Task.FromResult(NextResult); }
    }

    private sealed class FakeHttpFactory(Guid customerId) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(new FakeMeHandler(customerId)) { BaseAddress = new Uri("http://shoperp-stub") };
        private sealed class FakeMeHandler(Guid id) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent($"{{\"customerId\":\"{id}\"}}", Encoding.UTF8, "application/json") });
        }
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public readonly List<string> Messages = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    // ── Harness ──────────────────────────────────────────────

    private sealed class Harness : IDisposable
    {
        public readonly TestContextScope Scope;
        public readonly VanAnDbContext Db;
        public readonly FakeR2 R2 = new();
        public readonly FakeCapture Capture = new();
        public readonly Guid Tenant;
        public readonly Guid Shipper = Guid.NewGuid();
        public const string TokenSecret = "test-evidence-secret-0123456789";

        public Harness()
        {
            Scope = VanAnDbContextTestFactory.Create();
            Db = Scope.Context;
            Tenant = Scope.ActiveTenantId;
        }

        public DeliveryEvidenceService Service =>
            new(Db, new DeliveryEvidenceRepository(Db), new ParkingCameraRepository(Db), Capture, R2,
                NullLogger<DeliveryEvidenceService>.Instance);

        /// <summary>D3: service với config (video flag) + metering fake.</summary>
        public DeliveryEvidenceService ServiceWith(
            Microsoft.Extensions.Configuration.IConfiguration? config,
            DeliveryEvidenceD2ClipTests.FakeMetering? metering = null) =>
            new(Db, new DeliveryEvidenceRepository(Db), new ParkingCameraRepository(Db), Capture, R2,
                NullLogger<DeliveryEvidenceService>.Instance,
                metering: metering, configuration: config);

        public DeliveryEvidenceController Controller(Dictionary<string, string?>? extraConfig = null)
        {
            var dict = new Dictionary<string, string?>
            {
                ["Delivery:EvidenceEnabled"] = "true",
                ["Delivery:EvidenceTokenSecret"] = TokenSecret
            };
            if (extraConfig is not null)
                foreach (var kv in extraConfig) dict[kv.Key] = kv.Value;
            var config = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
            var svc = new DeliveryEvidenceService(
                Db, new DeliveryEvidenceRepository(Db), new ParkingCameraRepository(Db), Capture, R2,
                NullLogger<DeliveryEvidenceService>.Instance, configuration: config);
            var c = new DeliveryEvidenceController(
                Db, svc, new DeliveryEvidenceRepository(Db), R2,
                new FakeHttpFactory(Shipper), config,
                NullLogger<DeliveryEvidenceController>.Instance);
            c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            return c;
        }

        public void AsShipper(DeliveryEvidenceController c) =>
            c.HttpContext.Request.Headers["X-Customer-Token"] = "tok";

        public void AsStaff(DeliveryEvidenceController c) =>
            c.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim("tenant_id", Tenant.ToString()) }, "test"));

        public Order SeedOrder(Guid? customerId = null, string? deviceId = null)
        {
            var orderId = Guid.NewGuid();
            var order = new Order(new TenantId(Tenant), null, 0);
            SetProp(order, "Id", orderId);
            SetProp(order, "OrderId", new OrderId(orderId));
            SetProp(order, "OrderType", "DELIVERY");
            SetProp(order, "Status", new OrderStatusId("delivering"));
            if (deviceId != null) SetProp(order, "CustomerDeviceId", deviceId);
            Db.Orders.Add(order);
            if (customerId.HasValue)
            {
                // FK Orders.CustomerId → Customers.Id — seed customer row với Id đúng.
                var cust = new Customer(new TenantId(Tenant), "Khách test", "0900000001");
                SetProp(cust, "Id", customerId.Value);
                SetProp(cust, "CustomerId", new CustomerId(customerId.Value));
                Db.Customers.Add(cust);
                SetProp(order, "CustomerId", customerId.Value);
            }
            return order;
        }

        public DeliveryTask SeedTask(Guid orderId, Guid? shipperId = null)
        {
            var task = new DeliveryTask(new TenantId(Tenant), orderId, shipperId ?? Shipper, 10.8, 106.7, 10.81, 106.71);
            Db.DeliveryTasks.Add(task);
            return task;
        }

        public void SeedShipperRole(Guid customerId) =>
            Db.CommunityRoles.Add(new CommunityRole(new TenantId(Tenant), customerId, CommunityRoleType.Shipper, Guid.NewGuid()));

        public ParkingCamera SeedPackingCamera(bool enabled = true, CameraPurpose purpose = CameraPurpose.Packing)
        {
            var cam = new ParkingCamera(new TenantId(Tenant), "PACK-1", "Bàn đóng gói", "onvif",
                CameraTransport.GatewayDirect, "http://192.168.1.60", purpose: purpose);
            if (!enabled) cam.Disable();
            Db.ParkingCameras.Add(cam);
            return cam;
        }

        public void Dispose() => Scope.Dispose();
    }

    private static void SetProp<T>(T obj, string propName, object value) =>
        typeof(T).GetProperty(propName)?.SetValue(obj, value);

    private static FormFile JpegFile(long bytes = 1024, string name = "photo.jpg") =>
        new(new MemoryStream(new byte[bytes]), 0, bytes, "file", name);

    // ── §7.2 Upload + capture API ────────────────────────────

    // T6: shipper upload ảnh → 201 + mediaKey delivery-evidence/
    [Fact(DisplayName = "T6: Shipper upload → 201 + mediaKey delivery-evidence/")]
    public async Task T6_Upload_ShipperPhoto_Created_WithKeyPrefix()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        var task = h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller();
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, JpegFile(), "ShopHandover", default);

        var created = Assert.IsType<CreatedResult>(result);
        Assert.Contains("delivery-evidence/", created.Value!.ToString());
        var saved = h.Db.DeliveryEvidences.Single();
        Assert.Equal(DeliveryEvidenceStage.ShopHandover, saved.Stage);
        Assert.Equal(DeliveryEvidenceSource.ShipperPhone, saved.Source);
        Assert.Equal(task.Id, saved.DeliveryTaskId);
        Assert.Equal(h.Shipper, saved.CapturedBy);
    }

    // T7: upload >10MB / non-image → 400
    [Fact(DisplayName = "T7: Upload >10MB → 400")]
    public async Task T7a_Upload_TooLarge_Returns400()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller();
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, JpegFile(11 * 1024 * 1024), "ShopHandover", default);
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact(DisplayName = "T7: Upload non-image (.exe) → 400")]
    public async Task T7b_Upload_NonImage_Returns400()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller();
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, JpegFile(100, "evil.exe"), "ShopHandover", default);
        Assert.IsType<BadRequestObjectResult>(result);
    }

    // T8: shipper không phải của task → 403
    [Fact(DisplayName = "T8: Shipper không của task → 403")]
    public async Task T8_Upload_NotShipperOfTask_Returns403()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id, shipperId: Guid.NewGuid()); // task thuộc shipper khác
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller();
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, JpegFile(), "ShopHandover", default);
        Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, ((ObjectResult)result).StatusCode);
    }

    // T9: capture camera lỗi → missing:true, không throw
    [Fact(DisplayName = "T9: Capture camera lỗi → missing:true (không block)")]
    public async Task T9_Capture_CameraFails_ReturnsMissing()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedPackingCamera();
        await h.Db.SaveChangesAsync();
        h.Capture.NextResult = CameraServiceResult.Fail("CAM_UNREACHABLE", "timeout");

        var c = h.Controller();
        h.AsStaff(c);
        var result = await c.CaptureEvidence(order.Id, new CaptureEvidenceRequest(null), default);

        var ok = Assert.IsType<OkObjectResult>(result);
        var missing = ok.Value!.GetType().GetProperty("missing")!.GetValue(ok.Value);
        Assert.Equal(true, missing);
        Assert.Empty(h.Db.DeliveryEvidences);
    }

    // T10: capture reuse CameraCaptureService → prefix delivery-evidence + evidence saved
    [Fact(DisplayName = "T10: Capture dùng CaptureForAsync prefix delivery-evidence → 201 + evidence")]
    public async Task T10_Capture_ReusesCaptureService_WithPrefix()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        var cam = h.SeedPackingCamera();
        await h.Db.SaveChangesAsync();
        h.Capture.NextResult = CameraServiceResult.Ok("delivery-evidence/t/o/abc.jpg", 15);

        var c = h.Controller();
        h.AsStaff(c);
        var result = await c.CaptureEvidence(order.Id, new CaptureEvidenceRequest(cam.Id), default);

        var created = Assert.IsType<CreatedResult>(result);
        Assert.Equal("delivery-evidence", h.Capture.LastKeyPrefix);
        Assert.Equal(1, h.Capture.CaptureForCalls);
        var saved = h.Db.DeliveryEvidences.Single();
        Assert.Equal("delivery-evidence/t/o/abc.jpg", saved.MediaKey);
        Assert.Equal(DeliveryEvidenceStage.Packing, saved.Stage);
        Assert.Equal(DeliveryEvidenceSource.ShopCamera, saved.Source);
        Assert.Equal(cam.Id, saved.CapturedBy);
    }

    // T11: evidence list trả presigned URL + mediaKey
    [Fact(DisplayName = "T11: GET list → presigned url + mediaKey")]
    public async Task T11_List_ReturnsPresigned_AndMediaKey()
    {
        using var h = new Harness();
        var order = h.SeedOrder(customerId: h.Shipper); // caller = customer-of-order
        h.SeedTask(order.Id);
        h.Db.DeliveryEvidences.Add(new DeliveryEvidence(new TenantId(h.Tenant), order.Id, null,
            DeliveryEvidenceStage.Packing, DeliveryEvidenceSource.ShopCamera,
            "delivery-evidence/t/o/1.jpg", "image/jpeg", Guid.NewGuid()));
        await h.Db.SaveChangesAsync();

        var c = h.Controller();
        h.AsShipper(c); // customer token resolves → customerId = Shipper guid (owner của order)
        var result = await c.ListEvidence(order.Id, default);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("https://r2/delivery-evidence/", json);
        Assert.Contains("delivery-evidence/t/o/1.jpg", json); // mediaKey trả kèm
        Assert.Contains("Packing", json);
    }

    // T12: QR token sai / hết hạn → 404
    [Fact(DisplayName = "T12: /d/{token} sai chữ ký → 404")]
    public async Task T12a_QrToken_BadSignature_404()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        await h.Db.SaveChangesAsync();
        var c = h.Controller();
        var bad = DeliveryEvidenceTokenSigner.CreateToken(order.Id, Guid.NewGuid(), "wrong-secret");
        Assert.IsType<NotFoundResult>(await c.GetByQrToken(bad, default));
    }

    [Fact(DisplayName = "T12: /d/{token} hết hạn → 404")]
    public async Task T12b_QrToken_Expired_404()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        await h.Db.SaveChangesAsync();
        var c = h.Controller();
        var expired = DeliveryEvidenceTokenSigner.CreateToken(
            order.Id, Guid.NewGuid(), Harness.TokenSecret, ttlMinutes: 15,
            nowUtc: DateTime.UtcNow.AddMinutes(-30));
        Assert.IsType<NotFoundResult>(await c.GetByQrToken(expired, default));
    }

    [Fact(DisplayName = "T12: /d/{token} hợp lệ → 302 presigned")]
    public async Task T12c_QrToken_Valid_Redirects()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        var ev = new DeliveryEvidence(new TenantId(h.Tenant), order.Id, null,
            DeliveryEvidenceStage.Packing, DeliveryEvidenceSource.ShopCamera,
            "delivery-evidence/t/o/qr.jpg", "image/jpeg", Guid.NewGuid());
        h.Db.DeliveryEvidences.Add(ev);
        await h.Db.SaveChangesAsync();

        var token = DeliveryEvidenceTokenSigner.CreateToken(order.Id, ev.Id, Harness.TokenSecret);
        var c = h.Controller();
        var redirect = Assert.IsType<RedirectResult>(await c.GetByQrToken(token, default));
        Assert.Contains("https://r2/delivery-evidence/t/o/qr.jpg", redirect.Url);
    }

    // ── §7.3 Transition wiring ───────────────────────────────

    // T13: MarkPickedUp không có evidence → vẫn transition OK (+ warning)
    [Fact(DisplayName = "T13: PickedUp không evidence → transition OK, chỉ warn")]
    public async Task T13_PickedUp_NoEvidence_StillTransitions()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        await h.Db.SaveChangesAsync();

        var logger = new ListLogger<DeliveryWorkflowService>();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Delivery:EvidenceEnabled"] = "true" })
            .Build();
        var svc = new DeliveryWorkflowService(h.Db, new FakeOrderWorkflowService(h.Db),
            new FakeTenantProvider(), logger, config);

        var result = await svc.TransitionStatusAsync(order.Id, DeliveryTaskStatus.PickedUp);

        Assert.NotNull(result);
        Assert.Equal(DeliveryTaskStatus.PickedUp, result!.Status);
        Assert.Contains(logger.Messages, m => m.Contains("evidence", StringComparison.OrdinalIgnoreCase));
    }

    // T14: có evidence đúng stage → không warn
    [Fact(DisplayName = "T14: Có evidence ShopHandover → không warn")]
    public async Task T14_PickedUp_WithEvidence_NoWarning()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.Db.DeliveryEvidences.Add(new DeliveryEvidence(new TenantId(h.Tenant), order.Id, null,
            DeliveryEvidenceStage.ShopHandover, DeliveryEvidenceSource.ShipperPhone,
            "delivery-evidence/t/o/s.jpg", "image/jpeg", h.Shipper));
        await h.Db.SaveChangesAsync();

        var logger = new ListLogger<DeliveryWorkflowService>();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Delivery:EvidenceEnabled"] = "true" })
            .Build();
        var svc = new DeliveryWorkflowService(h.Db, new FakeOrderWorkflowService(h.Db),
            new FakeTenantProvider(), logger, config);

        var result = await svc.TransitionStatusAsync(order.Id, DeliveryTaskStatus.PickedUp);

        Assert.NotNull(result);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("evidence", StringComparison.OrdinalIgnoreCase));
    }

    // T15: customer của order đọc evidence; user lạ → 403
    [Fact(DisplayName = "T15: Customer-of-order đọc list OK; user lạ → 403")]
    public async Task T15_List_CustomerOfOrder_Ok_Stranger_403()
    {
        using var h = new Harness();
        var customer = Guid.NewGuid();
        var order = h.SeedOrder(customerId: customer);
        h.SeedTask(order.Id, shipperId: Guid.NewGuid());
        h.Db.DeliveryEvidences.Add(new DeliveryEvidence(new TenantId(h.Tenant), order.Id, null,
            DeliveryEvidenceStage.Delivered, DeliveryEvidenceSource.ShipperPhone,
            "delivery-evidence/t/o/d.jpg", "image/jpeg", Guid.NewGuid()));
        await h.Db.SaveChangesAsync();

        // Customer của đơn (token → customerId = customer)
        var c1 = new DeliveryEvidenceController(
            h.Db, h.Service, new DeliveryEvidenceRepository(h.Db), h.R2,
            new FakeHttpFactory(customer),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Delivery:EvidenceEnabled"] = "true", ["Delivery:EvidenceTokenSecret"] = Harness.TokenSecret }).Build(),
            NullLogger<DeliveryEvidenceController>.Instance)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        c1.HttpContext.Request.Headers["X-Customer-Token"] = "tok";
        Assert.IsType<OkObjectResult>(await c1.ListEvidence(order.Id, default));

        // User lạ (token → customer khác, không phải shipper)
        var stranger = Guid.NewGuid();
        var c2 = new DeliveryEvidenceController(
            h.Db, h.Service, new DeliveryEvidenceRepository(h.Db), h.R2,
            new FakeHttpFactory(stranger),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Delivery:EvidenceEnabled"] = "true", ["Delivery:EvidenceTokenSecret"] = Harness.TokenSecret }).Build(),
            NullLogger<DeliveryEvidenceController>.Instance)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        c2.HttpContext.Request.Headers["X-Customer-Token"] = "tok";
        var denied = await c2.ListEvidence(order.Id, default);
        Assert.IsType<ObjectResult>(denied);
        Assert.Equal(403, ((ObjectResult)denied).StatusCode);
    }


    // ── D3 §: shipper video upload (MediaRecorder/file, ≤50MB, flag-gated) ──

    private static FormFile VideoFile(long bytes = 1024, string name = "clip.mp4") =>
        new(new MemoryStream(new byte[bytes]), 0, bytes, "file", name);

    [Fact(DisplayName = "D3-T20a: video .mp4 + EvidenceVideoEnabled → 201 video/mp4")]
    public async Task T20a_Upload_VideoMp4_FlagOn_Created_VideoMediaType()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller(new() { ["Delivery:EvidenceVideoEnabled"] = "true" });
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, VideoFile(), "ShopHandover", default);

        Assert.IsType<CreatedResult>(result);
        var saved = h.Db.DeliveryEvidences.Single();
        Assert.Equal("video/mp4", saved.MediaType);
        Assert.Equal(DeliveryEvidenceSource.ShipperPhone, saved.Source);
        Assert.Contains("delivery-evidence/", h.R2.UploadedKeys.Single());
    }

    [Fact(DisplayName = "D3-T20b: video .mp4 khi flag OFF → 400 EVID_VIDEODISABLED")]
    public async Task T20b_Upload_Video_FlagOff_400()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller(); // EvidenceVideoEnabled absent = off
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, VideoFile(), "ShopHandover", default);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("VIDEODISABLED", bad.Value!.ToString());
        Assert.Empty(h.Db.DeliveryEvidences);
    }

    [Fact(DisplayName = "D3-T20c: video 51MB + flag ON → 400")]
    public async Task T20c_Upload_Video51MB_400()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller(new() { ["Delivery:EvidenceVideoEnabled"] = "true" });
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, VideoFile(51L * 1024 * 1024), "Delivered", default);
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact(DisplayName = "D3-T20d: .webm + flag ON → video/webm")]
    public async Task T20d_Upload_Webm_FlagOn_VideoWebm()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var c = h.Controller(new() { ["Delivery:EvidenceVideoEnabled"] = "true" });
        h.AsShipper(c);
        var result = await c.UploadEvidence(order.Id, VideoFile(1024, "clip.webm"), "Delivered", default);

        Assert.IsType<CreatedResult>(result);
        Assert.Equal("video/webm", h.Db.DeliveryEvidences.Single().MediaType);
    }

    [Fact(DisplayName = "D3-T20e: video upload → metering emit clip codes (không phải photo)")]
    public async Task T20e_Upload_Video_EmitsClipMeteringCodes()
    {
        using var h = new Harness();
        var order = h.SeedOrder();
        h.SeedTask(order.Id);
        h.SeedShipperRole(h.Shipper);
        await h.Db.SaveChangesAsync();

        var metering = new DeliveryEvidenceD2ClipTests.FakeMetering();
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Delivery:EvidenceVideoEnabled"] = "true" }).Build();
        var svc = h.ServiceWith(config, metering);

        var data = new byte[2048];
        var r = await svc.UploadShipperEvidenceAsync(order.Id, h.Shipper,
            DeliveryEvidenceStage.Delivered, data, "clip.mp4", default);

        Assert.Equal(DeliveryEvidenceUploadStatus.Ok, r.Status);
        var codes = metering.Events.Select(e => e.ServiceCode).ToList();
        Assert.Contains(DeliveryEvidenceService.ClipServiceCode, codes);
        Assert.Contains(DeliveryEvidenceService.ClipBytesServiceCode, codes);
        Assert.DoesNotContain(DeliveryEvidenceService.PhotoServiceCode, codes);
        Assert.Equal(data.Length, (int)metering.Events
            .First(e => e.ServiceCode == DeliveryEvidenceService.ClipBytesServiceCode).Quantity);
    }
}
