using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

public enum DeliveryEvidenceUploadStatus
{
    Ok,
    OrderNotFound,
    NotShipper,
    InvalidStage,
    InvalidFile,
    UploadFailed,
    /// <summary>D3: file video nhưng Delivery:EvidenceVideoEnabled OFF (default).</summary>
    VideoDisabled
}

public sealed record DeliveryEvidenceUploadResult(
    DeliveryEvidenceUploadStatus Status,
    DeliveryEvidence? Evidence);

public enum DeliveryEvidenceCaptureStatus
{
    Ok,
    OrderNotFound,
    /// <summary>Camera lỗi/không có — evidence missing nhưng KHÔNG block flow (D1-D6).</summary>
    Missing
}

public sealed record DeliveryEvidenceCaptureResult(
    DeliveryEvidenceCaptureStatus Status,
    DeliveryEvidence? Evidence,
    string? ErrorCode);

/// <summary>
/// D1 (slice 2): ghi nhận bằng chứng bàn giao — shipper upload (điện thoại) và
/// shop capture (camera bàn đóng gói). Evidence KHÔNG bao giờ block transition.
/// </summary>
public interface IDeliveryEvidenceService
{
    /// <summary>
    /// Shipper upload ảnh cho stage ShopHandover|Delivered. Caller phải là
    /// shipper của DeliveryTask đang gán cho order.
    /// </summary>
    Task<DeliveryEvidenceUploadResult> UploadShipperEvidenceAsync(
        Guid orderId,
        Guid shipperId,
        DeliveryEvidenceStage stage,
        byte[] data,
        string fileName,
        CancellationToken ct = default);

    /// <summary>
    /// Staff trigger camera bàn đóng gói (Purpose=Packing) → capture + ghi evidence.
    /// Camera lỗi/không có → Status=Missing (caller trả missing:true, không throw).
    /// </summary>
    Task<DeliveryEvidenceCaptureResult> CapturePackingEvidenceAsync(
        Guid tenantId,
        Guid orderId,
        Guid? cameraId,
        DeliveryEvidenceStage stage = DeliveryEvidenceStage.Packing,
        CancellationToken ct = default);

    /// <summary>
    /// D2: yêu cầu clip video [fromUtc,toUtc] từ edge ring buffer → agent PUT
    /// thẳng presigned R2 → evidence MediaType=video/mp4. Mọi lỗi → Missing,
    /// không throw (evidence không block flow).
    /// </summary>
    Task<DeliveryEvidenceCaptureResult> RequestClipAsync(
        Guid tenantId,
        Guid orderId,
        Guid? cameraId,
        DateTime fromUtc,
        DateTime toUtc,
        DeliveryEvidenceStage stage = DeliveryEvidenceStage.Packing,
        CancellationToken ct = default);
}
