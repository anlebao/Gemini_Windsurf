using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate
{
    /// <summary>
    /// DV-1 (2026-12-10): Loại giấy tờ trong Customer Document Vault.
    /// Giấy tờ định danh/pháp lý mà customer (buyer / shop owner / CTV) đã upload —
    /// tái sử dụng được ở mọi luồng onboarding/xác minh sau.
    /// </summary>
    public enum IdentityDocumentType
    {
        IdCardFront = 1,      // CCCD/CMND mặt trước
        IdCardBack = 2,       // CCCD/CMND mặt sau
        BusinessLicense = 3,  // Giấy phép kinh doanh (GPKD)
        Signature = 4,        // Chữ ký online vẽ tay (evidence — KHÔNG chữ ký số)
        PaperForm = 5,        // Form giấy đã ký tay scan/ảnh
        Portrait = 6,         // Ảnh chân dung (KYC)
        Other = 7
    }

    /// <summary>
    /// DV-1: Trạng thái giấy tờ vault. Pending → Verified (SysAdmin duyệt) | Rejected (kèm lý do).
    /// Superseded — doc mới cùng loại thay thế (giữ lịch sử, không xóa vật lý).
    /// </summary>
    public enum IdentityDocumentStatus
    {
        Pending = 0,
        Verified = 1,
        Rejected = 2,
        Superseded = 3
    }

    /// <summary>
    /// DV-1 (2026-12-10): Customer Document Vault — giấy tờ gắn NGƯỜI (CustomerId =
    /// Vạn An Network ID), KHÔNG gắn transaction (claim/application). Tái sử dụng
    /// cross-flow: xin vào HTX, xác minh CTV, đăng ký kinh doanh…
    ///
    /// - TenantId = PlatformIds.PlatformTenant (pseudo …c1e1 — platform-level,
    ///   KHÔNG FK Tenants; precedent BusinessRegistrationCase pre-tenant).
    /// - CustomerId = logical FK Customers.Id (plain Guid — precedent LinkedTenantId).
    /// - R2Key = object key; KHÔNG lưu presigned URL (TTL 7 ngày — bug đã fix Phase 0).
    /// - Sha256 → dedup (CustomerId, Sha256) + toàn vẹn bằng chứng.
    /// - PII nhạy cảm (NĐ 13/2023): ConsentVersion ghi lại version điều khoản đã đồng ý;
    ///   retention/purge = Phase 3.
    /// </summary>
    public class CustomerIdentityDocument : BaseEntity
    {
        public Guid CustomerId { get; private set; }            // Vạn An Network ID
        public IdentityDocumentType DocType { get; private set; }
        public string R2Key { get; private set; } = string.Empty;
        public string? Sha256 { get; private set; }
        public IdentityDocumentStatus Status { get; private set; } = IdentityDocumentStatus.Pending;
        public Guid? VerifiedByUserId { get; private set; }
        public DateTime? VerifiedAt { get; private set; }
        public string? ReviewNote { get; private set; }
        public string SourceFlow { get; private set; } = string.Empty;  // "membership"|"claim"|"onboarding"|"manual"
        public Guid? SourceRefId { get; private set; }                  // applicationId/claimId nguồn
        public string ConsentVersion { get; private set; } = string.Empty;
        public string? FileName { get; private set; }
        public string? ContentType { get; private set; }
        public long? FileSizeBytes { get; private set; }

        // EF Core requires parameterless constructor
        private CustomerIdentityDocument() { }

        /// <summary>Đưa giấy tờ vào vault (mặc định Pending — chờ SysAdmin verify).</summary>
        public static CustomerIdentityDocument Create(
            Guid customerId,
            IdentityDocumentType docType,
            string r2Key,
            string? sha256,
            string sourceFlow,
            Guid? sourceRefId = null,
            string? consentVersion = null,
            string? fileName = null,
            string? contentType = null,
            long? fileSizeBytes = null)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            ArgumentException.ThrowIfNullOrWhiteSpace(r2Key);
            ArgumentException.ThrowIfNullOrWhiteSpace(sourceFlow);

            var doc = new CustomerIdentityDocument
            {
                CustomerId = customerId,
                DocType = docType,
                R2Key = r2Key,
                Sha256 = sha256,
                SourceFlow = sourceFlow,
                SourceRefId = sourceRefId,
                ConsentVersion = consentVersion ?? string.Empty,
                FileName = fileName,
                ContentType = contentType,
                FileSizeBytes = fileSizeBytes
            };
            doc.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return doc;
        }

        /// <summary>SysAdmin xác minh: Pending → Verified. Verified doc tái dùng không cần review lại.</summary>
        public void MarkVerified(Guid reviewerUserId)
        {
            if (Status != IdentityDocumentStatus.Pending)
                throw new InvalidOperationException($"Cannot verify document in status {Status}. Only Pending documents can be verified.");
            if (reviewerUserId == Guid.Empty)
                throw new ArgumentException("ReviewerUserId cannot be empty.", nameof(reviewerUserId));

            Status = IdentityDocumentStatus.Verified;
            VerifiedByUserId = reviewerUserId;
            VerifiedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>SysAdmin từ chối: Pending → Rejected (lý do bắt buộc — audit).</summary>
        public void MarkRejected(Guid reviewerUserId, string reason)
        {
            if (Status != IdentityDocumentStatus.Pending)
                throw new InvalidOperationException($"Cannot reject document in status {Status}. Only Pending documents can be rejected.");
            if (reviewerUserId == Guid.Empty)
                throw new ArgumentException("ReviewerUserId cannot be empty.", nameof(reviewerUserId));
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);

            Status = IdentityDocumentStatus.Rejected;
            VerifiedByUserId = reviewerUserId;
            VerifiedAt = DateTime.UtcNow;
            ReviewNote = reason;
            UpdateAudit();
        }

        /// <summary>Doc mới cùng loại thay thế → Superseded (giữ lịch sử, không xóa).</summary>
        public void MarkSuperseded()
        {
            if (Status is IdentityDocumentStatus.Rejected or IdentityDocumentStatus.Superseded)
                throw new InvalidOperationException($"Cannot supersede document in status {Status}.");

            Status = IdentityDocumentStatus.Superseded;
            UpdateAudit();
        }

        /// <summary>Chủ sở hữu xóa giấy tờ khỏi vault — soft delete (ẩn khỏi mọi query; R2 purge qua retention worker).</summary>
        public void SoftDelete() => MarkAsDeleted();

        // ── Query helpers ─────────────────────────────────────────────────────
        public bool IsUsable() => Status is IdentityDocumentStatus.Pending or IdentityDocumentStatus.Verified;
    }
}
