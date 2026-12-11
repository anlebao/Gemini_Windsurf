using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;

namespace VanAn.CoreHub.Services.IdentityDocument;

/// <summary>
/// DV-1 (2026-12-10): Customer Document Vault — giấy tờ gắn NGƯỜI (CustomerId =
/// Vạn An Network ID), tái sử dụng cross-flow (membership HTX, xác minh CTV,
/// đăng ký kinh doanh…). DB lưu R2 KEY — presigned URL sinh on-demand lúc đọc.
/// Dedup theo (CustomerId, Sha256). Review = SystemAdmin.
/// </summary>
public interface IIdentityDocumentService
{
    /// <summary>
    /// Đưa giấy tờ vào vault. Dedup: cùng (customerId, sha256) → trả entry cũ + deduplicated=true.
    /// Doc mới → Status Pending. Ownership: caller PHẢI là chủ (controller enforce X-Customer-Token).
    /// </summary>
    Task<IdentityDocumentAttachResult> AttachAsync(Guid customerId, AttachIdentityDocumentRequest request, CancellationToken ct = default);

    /// <summary>Danh sách giấy tờ của chính customer — kèm presigned URL (120') để preview.</summary>
    Task<IReadOnlyList<IdentityDocumentDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct = default);

    /// <summary>
    /// Doc mới nhất còn dùng được (Pending|Verified) theo loại — cho picker "Giấy tờ đã lưu".
    /// </summary>
    Task<IdentityDocumentDto?> GetReusableAsync(Guid customerId, IdentityDocumentType docType, CancellationToken ct = default);

    /// <summary>Presigned URL để chủ sở hữu xem doc (IDOR: doc.CustomerId phải == caller).</summary>
    Task<string?> GetOwnerUrlAsync(Guid documentId, Guid customerId, int ttlMinutes = 60, CancellationToken ct = default);

    /// <summary>
    /// Chủ sở hữu xóa giấy tờ (soft delete — ẩn khỏi mọi list/picker; R2 object
    /// purge sau bởi retention worker). IDOR: doc.CustomerId phải == caller.
    /// </summary>
    Task DeleteAsync(Guid documentId, Guid customerId, CancellationToken ct = default);

    /// <summary>
    /// Chủ sở hữu thay thế giấy tờ: doc cũ → Superseded (Rejected/Superseded giữ
    /// nguyên — đã terminal), doc mới attach (dedup áp dụng; trùng sha256 chính nó
    /// → no-op). IDOR: doc.CustomerId phải == caller.
    /// </summary>
    Task<IdentityDocumentAttachResult> ReplaceAsync(Guid documentId, Guid customerId, AttachIdentityDocumentRequest request, CancellationToken ct = default);

    /// <summary>Bytes nội dung cho chủ sở hữu — doc .enc decrypt server-side; plaintext → raw bytes.</summary>
    Task<IdentityDocumentContent?> GetOwnerContentAsync(Guid documentId, Guid customerId, CancellationToken ct = default);

    /// <summary>Bytes nội dung cho SysAdmin review — doc .enc decrypt server-side.</summary>
    Task<IdentityDocumentContent?> GetAdminContentAsync(Guid documentId, CancellationToken ct = default);

    /// <summary>
    /// Bytes nội dung cho HTX officer — chỉ khi doc được attach (VaultDocumentId)
    /// vào một membership application thuộc tenant của officer. Doc .enc decrypt
    /// server-side (officer presign key sẽ nhận ciphertext — bắt buộc qua đây).
    /// </summary>
    Task<IdentityDocumentContent?> GetOfficerContentAsync(Guid documentId, Guid htxTenantId, CancellationToken ct = default);

    /// <summary>SysAdmin duyệt: Pending → Verified.</summary>
    Task VerifyAsync(Guid documentId, Guid reviewerUserId, CancellationToken ct = default);

    /// <summary>SysAdmin từ chối: Pending → Rejected (reason bắt buộc).</summary>
    Task RejectAsync(Guid documentId, Guid reviewerUserId, string reason, CancellationToken ct = default);

    /// <summary>SysAdmin list — review queue (filter customerId/status optional).</summary>
    Task<IReadOnlyList<IdentityDocumentDto>> ListForReviewAsync(Guid? customerId, IdentityDocumentStatus? status, CancellationToken ct = default);
}

// ── DTOs ────────────────────────────────────────────────────────────────────

public sealed record AttachIdentityDocumentRequest(
    string DocType,          // IdentityDocumentType name — parse ở controller
    string R2Key,
    string? Sha256 = null,
    string? SourceFlow = null,
    Guid? SourceRefId = null,
    string? ConsentVersion = null,
    string? FileName = null,
    string? ContentType = null,
    long? FileSizeBytes = null);

public sealed record IdentityDocumentAttachResult(Guid DocumentId, bool Deduplicated);

/// <summary>Bytes + metadata của doc — dùng cho download endpoints (doc .enc decrypt sẵn).</summary>
public sealed record IdentityDocumentContent(byte[] Bytes, string ContentType, string? FileName);

public sealed record IdentityDocumentDto(
    Guid Id,
    Guid CustomerId,
    string DocType,
    string Status,
    string R2Key,
    string? Url,             // presigned 120' — sinh on-demand lúc đọc
    string? Sha256,
    string SourceFlow,
    Guid? SourceRefId,
    string? ReviewNote,
    DateTime? VerifiedAt,
    string? FileName,
    DateTime CreatedAt);
