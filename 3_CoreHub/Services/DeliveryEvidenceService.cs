using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services;

/// <summary>
/// D1 (slice 2): delivery evidence write-path — shipper upload + packing camera capture.
/// Ràng buộc cứng §9: evidence KHÔNG bao giờ block flow — mọi lỗi camera/upload
/// trả Missing/failure result, không throw.
/// </summary>
public class DeliveryEvidenceService(
    IVanAnDbContext dbContext,
    IDeliveryEvidenceRepository evidences,
    IParkingCameraRepository cameras,
    ICameraCaptureService captureService,
    IR2StorageService r2,
    ILogger<DeliveryEvidenceService> logger,
    IEdgeCaptureDispatcher? dispatcher = null,
    IMeteringClient? metering = null,
    IMeteringTenantAttributeResolver? attributeResolver = null,
    Microsoft.Extensions.Configuration.IConfiguration? configuration = null) : IDeliveryEvidenceService
{
    public const string R2KeyPrefix = "delivery-evidence";
    private const long MaxBytes = 10 * 1024 * 1024; // card §7.2 T7: >10MB → 400
    private const long MaxVideoBytes = 50 * 1024 * 1024; // D3 card: video cap 50MB
    private static readonly TimeSpan ClipTimeout = TimeSpan.FromSeconds(30); // card §4: >capture timeout
    private const int ClipUploadUrlTtlMinutes = 10;

    // Phí nền tảng: rate-card service codes — flag metering cho chức năng evidence.
    // MeterOnly card → chỉ đếm; Deny card + hết ví → 402 trước action (flow vẫn không block).
    public const string PhotoServiceCode = "delivery.evidence.photo";
    public const string PhotoBytesServiceCode = "delivery.evidence.photo.bytes";
    public const string ClipServiceCode = "delivery.evidence.clip";
    public const string ClipBytesServiceCode = "delivery.evidence.clip.bytes";

    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    /// <summary>D3: video shipper quay — chấp nhận mp4/webm/mov khi flag
    /// Delivery:EvidenceVideoEnabled ON (default OFF → VideoDisabled).</summary>
    private static readonly HashSet<string> AllowedVideoExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".webm", ".mov" };

    public async Task<DeliveryEvidenceUploadResult> UploadShipperEvidenceAsync(
        Guid orderId,
        Guid shipperId,
        DeliveryEvidenceStage stage,
        byte[] data,
        string fileName,
        CancellationToken ct = default)
    {
        // Shipper chỉ chụp 2 chặng giao — Packing là camera shop (tránh shipper tự gán packing evidence).
        if (stage is not (DeliveryEvidenceStage.ShopHandover or DeliveryEvidenceStage.Delivered))
            return new(DeliveryEvidenceUploadStatus.InvalidStage, null);

        var ext = Path.GetExtension(fileName ?? "")?.ToLowerInvariant() ?? "";
        var isVideo = AllowedVideoExtensions.Contains(ext);
        if (!isVideo && !AllowedExtensions.Contains(ext))
            return new(DeliveryEvidenceUploadStatus.InvalidFile, null);

        // D3: video cần flag Delivery:EvidenceVideoEnabled — default OFF (D3 §ràng buộc).
        var videoOn = bool.TryParse(configuration?["Delivery:EvidenceVideoEnabled"], out var v) && v;
        if (isVideo && !videoOn)
            return new(DeliveryEvidenceUploadStatus.VideoDisabled, null);

        var maxBytes = isVideo ? MaxVideoBytes : MaxBytes;
        if (data.Length == 0 || data.Length > maxBytes)
            return new(DeliveryEvidenceUploadStatus.InvalidFile, null);

        // Latest non-cancelled task cho order — shipper phải là chủ task (T8: sai shipper → 403).
        var task = await dbContext.DeliveryTasks
            .IgnoreQueryFilters()
            .Where(t => t.OrderId == orderId && t.Status != DeliveryTaskStatus.Cancelled)
            .OrderByDescending(t => t.AssignedAt)
            .FirstOrDefaultAsync(ct);
        if (task is null)
            return new(DeliveryEvidenceUploadStatus.OrderNotFound, null);
        if (task.ShipperId != shipperId)
            return new(DeliveryEvidenceUploadStatus.NotShipper, null);

        var tenantId = task.TenantId.Value;

        // Phí nền tảng: deny-guard fail-open — chỉ chặn khi rate-card Deny + hết ví.
        // Metering sập → check null → pass (D1-D6: flow không bị block bởi metering).
        await MeteringDenyGuard.CheckOrThrowAsync(
            metering!, attributeResolver, tenantId,
            isVideo ? ClipServiceCode : PhotoServiceCode, ct);

        var key = $"{R2KeyPrefix}/{tenantId}/{orderId}/{Guid.NewGuid():N}{ext}";
        var mediaType = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            _ => "image/jpeg"
        };

        if (!await r2.UploadObjectAsync(key, Convert.ToBase64String(data), mediaType))
            return new(DeliveryEvidenceUploadStatus.UploadFailed, null);

        var evidence = new DeliveryEvidence(
            task.TenantId, orderId, task.Id, stage,
            DeliveryEvidenceSource.ShipperPhone, key, mediaType, shipperId);
        await evidences.AddAsync(evidence, ct);
        await evidences.SaveChangesAsync(ct);

        logger.LogInformation("DeliveryEvidence uploaded: Order {OrderId} stage {Stage} by shipper {ShipperId} → {Key}",
            orderId, stage, shipperId, key);

        // Phí nền tảng: ghi usage SAU persist thành công, fire-and-forget (G9).
        if (metering is not null)
        {
            var occurred = DateTime.UtcNow;
            var mainCode = isVideo ? ClipServiceCode : PhotoServiceCode;
            var bytesCode = isVideo ? ClipBytesServiceCode : PhotoBytesServiceCode;
            _ = metering.RecordUsageBatchAsync([
                new MeteringUsageEvent(tenantId, mainCode, 1, isVideo ? "clip" : "photo", occurred,
                    $"evidence:{evidence.Id}", RequestedBy: shipperId.ToString(),
                    TaskRef: evidence.Id.ToString(),
                    MetadataJson: $"{{\"orderId\":\"{orderId}\",\"stage\":\"{stage}\",\"source\":\"shipper\"}}"),
                new MeteringUsageEvent(tenantId, bytesCode, data.Length, "byte", occurred,
                    $"evidence:{evidence.Id}:bytes", RequestedBy: shipperId.ToString(),
                    TaskRef: evidence.Id.ToString())
            ], ct: CancellationToken.None);
        }

        return new(DeliveryEvidenceUploadStatus.Ok, evidence);
    }

    public async Task<DeliveryEvidenceCaptureResult> CapturePackingEvidenceAsync(
        Guid tenantId,
        Guid orderId,
        Guid? cameraId,
        DeliveryEvidenceStage stage = DeliveryEvidenceStage.Packing,
        CancellationToken ct = default)
    {
        // Order phải thuộc tenant caller — anti-enum (sai tenant = không tìm thấy).
        var orderExists = await dbContext.Orders
            .IgnoreQueryFilters()
            .AnyAsync(o => o.Id == orderId && o.TenantId == new TenantId(tenantId), ct);
        if (!orderExists)
            return new(DeliveryEvidenceCaptureStatus.OrderNotFound, null, null);

        // Phí nền tảng: deny-guard fail-open trước khi tiêu tốn camera/egress.
        await MeteringDenyGuard.CheckOrThrowAsync(
            metering!, attributeResolver, tenantId, PhotoServiceCode, ct);

        ParkingCamera? camera;
        if (cameraId.HasValue)
        {
            var cam = await cameras.GetByIdAsync(cameraId.Value, tenantId, ct);
            camera = cam is { Purpose: CameraPurpose.Packing, IsEnabled: true } ? cam : null;
        }
        else
        {
            camera = (await cameras.ListAsync(tenantId, ct))
                .FirstOrDefault(c => c.Purpose == CameraPurpose.Packing && c.IsEnabled);
        }

        if (camera is null)
        {
            logger.LogWarning("DeliveryEvidence capture: no packing camera for tenant {TenantId} (order {OrderId})",
                tenantId, orderId);
            return new(DeliveryEvidenceCaptureStatus.Missing, null, "CAM_NO_PACKING_CAMERA");
        }

        // D1-D2: reuse capture pipeline với key prefix riêng.
        var result = await captureService.CaptureForAsync(tenantId, camera.Id, R2KeyPrefix, ct);
        if (!result.Success || result.PhotoKey is null)
        {
            logger.LogWarning("DeliveryEvidence capture failed: camera {CameraId} order {OrderId} code {Code}",
                camera.Id, orderId, result.ErrorCode);
            return new(DeliveryEvidenceCaptureStatus.Missing, null, result.ErrorCode);
        }

        // Gắn task hiện tại nếu đã có (packing có thể trước khi shipper accept).
        var task = await dbContext.DeliveryTasks
            .IgnoreQueryFilters()
            .Where(t => t.OrderId == orderId && t.Status != DeliveryTaskStatus.Cancelled)
            .OrderByDescending(t => t.AssignedAt)
            .FirstOrDefaultAsync(ct);

        var evidence = new DeliveryEvidence(
            camera.TenantId, orderId, task?.Id, stage,
            DeliveryEvidenceSource.ShopCamera, result.PhotoKey, "image/jpeg", camera.Id);
        await evidences.AddAsync(evidence, ct);
        await evidences.SaveChangesAsync(ct);

        logger.LogInformation("DeliveryEvidence captured: Order {OrderId} stage {Stage} camera {CameraId} → {Key}",
            orderId, stage, camera.Id, result.PhotoKey);

        // Phí nền tảng: usage sau persist, fire-and-forget — camera bytes không đo
        // được qua capture pipeline nên chỉ đếm số lần chụp.
        if (metering is not null)
        {
            _ = metering.RecordUsageAsync(new MeteringUsageEvent(
                tenantId, PhotoServiceCode, 1, "photo", DateTime.UtcNow,
                $"evidence:{evidence.Id}", TaskRef: evidence.Id.ToString(),
                MetadataJson: $"{{\"orderId\":\"{orderId}\",\"stage\":\"{stage}\",\"source\":\"camera\"}}"),
                ct: CancellationToken.None);
        }

        return new(DeliveryEvidenceCaptureStatus.Ok, evidence, null);
    }

    /// <summary>
    /// D2: yêu cầu clip video từ edge ring buffer. Cloud chỉ gửi cameraId + range +
    /// presigned PUT URL (TTL ngắn, scope đúng key) — credential camera không qua
    /// hub; clip bytes không qua hub. Mọi lỗi → Missing, KHÔNG throw (D1-D6).
    /// </summary>
    public async Task<DeliveryEvidenceCaptureResult> RequestClipAsync(
        Guid tenantId,
        Guid orderId,
        Guid? cameraId,
        DateTime fromUtc,
        DateTime toUtc,
        DeliveryEvidenceStage stage = DeliveryEvidenceStage.Packing,
        CancellationToken ct = default)
    {
        var orderExists = await dbContext.Orders
            .IgnoreQueryFilters()
            .AnyAsync(o => o.Id == orderId && o.TenantId == new TenantId(tenantId), ct);
        if (!orderExists)
            return new(DeliveryEvidenceCaptureStatus.OrderNotFound, null, null);

        // Phí nền tảng: deny-guard fail-open — clip tốn egress + R2 PUT nên check
        // trước khi gửi request xuống agent.
        await MeteringDenyGuard.CheckOrThrowAsync(
            metering!, attributeResolver, tenantId, ClipServiceCode, ct);

        ParkingCamera? camera;
        if (cameraId.HasValue)
        {
            var cam = await cameras.GetByIdAsync(cameraId.Value, tenantId, ct);
            camera = cam is { Purpose: CameraPurpose.Packing, IsEnabled: true } ? cam : null;
        }
        else
        {
            camera = (await cameras.ListAsync(tenantId, ct))
                .FirstOrDefault(c => c.Purpose == CameraPurpose.Packing && c.IsEnabled);
        }

        if (camera is null)
        {
            logger.LogWarning("DeliveryEvidence clip: no packing camera for tenant {TenantId} (order {OrderId})",
                tenantId, orderId);
            return new(DeliveryEvidenceCaptureStatus.Missing, null, "CAM_NO_PACKING_CAMERA");
        }

        if (dispatcher is null)
        {
            // Dispatcher không đăng ký (context không có hub) — same Missing semantics.
            return new(DeliveryEvidenceCaptureStatus.Missing, null, CameraErrorCodes.AgentOffline);
        }

        var key = $"{R2KeyPrefix}/{tenantId}/{orderId}/{Guid.NewGuid():N}.mp4";
        var uploadUrl = r2.GetPresignedUploadUrl(key, "video/mp4", ClipUploadUrlTtlMinutes);
        var resp = await dispatcher.RequestClipAsync(
            tenantId, camera.Id, fromUtc, toUtc, uploadUrl, ClipTimeout, ct);

        if (!resp.Success)
        {
            logger.LogWarning("DeliveryEvidence clip failed: camera {CameraId} order {OrderId} code {Code}",
                camera.Id, orderId, resp.ErrorCode);
            return new(DeliveryEvidenceCaptureStatus.Missing, null, resp.ErrorCode);
        }

        var task = await dbContext.DeliveryTasks
            .IgnoreQueryFilters()
            .Where(t => t.OrderId == orderId && t.Status != DeliveryTaskStatus.Cancelled)
            .OrderByDescending(t => t.AssignedAt)
            .FirstOrDefaultAsync(ct);

        var evidence = new DeliveryEvidence(
            camera.TenantId, orderId, task?.Id, stage,
            DeliveryEvidenceSource.ShopCamera, key, "video/mp4", camera.Id);
        await evidences.AddAsync(evidence, ct);
        await evidences.SaveChangesAsync(ct);

        logger.LogInformation("DeliveryEvidence clip: Order {OrderId} stage {Stage} camera {CameraId} → {Key} ({Bytes}B)",
            orderId, stage, camera.Id, key, resp.Bytes);

        // Phí nền tảng: clip count + clip bytes (storage là cost lever chính —
        // mirror chat.message+chat.bytes). Fire-and-forget sau persist.
        if (metering is not null)
        {
            var occurred = DateTime.UtcNow;
            _ = metering.RecordUsageBatchAsync([
                new MeteringUsageEvent(tenantId, ClipServiceCode, 1, "clip", occurred,
                    $"evidence:{evidence.Id}", TaskRef: evidence.Id.ToString(),
                    MetadataJson: $"{{\"orderId\":\"{orderId}\",\"stage\":\"{stage}\",\"seconds\":{(toUtc - fromUtc).TotalSeconds:0}}}"),
                new MeteringUsageEvent(tenantId, ClipBytesServiceCode, resp.Bytes, "byte", occurred,
                    $"evidence:{evidence.Id}:bytes", TaskRef: evidence.Id.ToString())
            ], ct: CancellationToken.None);
        }

        return new(DeliveryEvidenceCaptureStatus.Ok, evidence, null);
    }
}
