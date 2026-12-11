using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;

namespace VanAn.CoreHub.Services.IdentityDocument;

/// <summary>
/// DV-1 (2026-12-10): Customer Document Vault — implementation.
/// StorageReference convention: DB lưu R2 KEY; presigned URL sinh on-demand.
/// Back-compat helper ResolveRef: value bắt đầu "http" → passthrough (dữ liệu cũ);
/// ngược lại → presign (pattern TenantSearchService / storefront banner).
/// </summary>
public class IdentityDocumentService(
    IVanAnDbContext dbContext,
    ILogger<IdentityDocumentService> logger,
    IR2StorageService? r2Storage = null,
    Microsoft.Extensions.Configuration.IConfiguration? configuration = null) : IIdentityDocumentService
{
    private const int PresignedTtlMinutes = 120;

    public async Task<IdentityDocumentAttachResult> AttachAsync(
        Guid customerId, AttachIdentityDocumentRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<IdentityDocumentType>(request.DocType, ignoreCase: true, out var docType))
            throw new ArgumentException($"Invalid DocType: {request.DocType}.");

        // Dedup theo SHA-256 — cùng file upload lại → trả entry cũ (idempotent).
        // Chỉ dedup vào doc CÒN DÙNG ĐƯỢC (Pending|Verified, chưa xóa) — Rejected/
        // Superseded/deleted là terminal; re-upload file giống phải tạo entry mới
        // (doc cũ có thể đã bị retention purge khỏi R2 → ref hỏng).
        if (!string.IsNullOrWhiteSpace(request.Sha256))
        {
            var existing = await dbContext.CustomerIdentityDocuments
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(d => d.CustomerId == customerId && d.Sha256 == request.Sha256
                    && !d.IsDeleted
                    && (d.Status == IdentityDocumentStatus.Pending || d.Status == IdentityDocumentStatus.Verified), ct);
            if (existing is not null)
            {
                logger.LogInformation("Vault dedup: doc {DocId} reused for customer {CustomerId} (sha256 match)",
                    existing.Id, customerId);
                return new IdentityDocumentAttachResult(existing.Id, true);
            }
        }

        var doc = CustomerIdentityDocument.Create(
            customerId, docType, request.R2Key, request.Sha256,
            string.IsNullOrWhiteSpace(request.SourceFlow) ? "manual" : request.SourceFlow,
            request.SourceRefId, request.ConsentVersion,
            request.FileName, request.ContentType, request.FileSizeBytes);

        dbContext.CustomerIdentityDocuments.Add(doc);
        await dbContext.SaveChangesAsync(ct);

        logger.LogInformation("Vault doc {DocId} attached for customer {CustomerId} ({DocType}, flow {Flow})",
            doc.Id, customerId, docType, doc.SourceFlow);
        return new IdentityDocumentAttachResult(doc.Id, false);
    }

    public async Task<IReadOnlyList<IdentityDocumentDto>> ListForCustomerAsync(
        Guid customerId, CancellationToken ct = default)
    {
        var docs = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.CustomerId == customerId && !d.IsDeleted)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(ct);

        return docs.Select(d => MapToDto(d, adminView: false)).ToList();
    }

    public async Task<IdentityDocumentDto?> GetReusableAsync(
        Guid customerId, IdentityDocumentType docType, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.CustomerId == customerId && d.DocType == docType && !d.IsDeleted
                && (d.Status == IdentityDocumentStatus.Pending || d.Status == IdentityDocumentStatus.Verified))
            .OrderByDescending(d => d.Status)        // Verified (1) trước Pending (0)
            .ThenByDescending(d => d.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return doc is null ? null : MapToDto(doc, adminView: false);
    }

    public async Task<string?> GetOwnerUrlAsync(
        Guid documentId, Guid customerId, int ttlMinutes = 60, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && !d.IsDeleted, ct);

        if (doc is null) return null;
        if (doc.CustomerId != customerId)
            throw new UnauthorizedAccessException("Document does not belong to this customer.");

        return DocUrl(doc, ttlMinutes, adminView: false);
    }

    public async Task DeleteAsync(Guid documentId, Guid customerId, CancellationToken ct = default)
    {
        var doc = await LoadOwnedAsync(documentId, customerId, ct);
        doc.SoftDelete();
        await dbContext.SaveChangesAsync(ct);
        logger.LogInformation("Vault doc {DocId} soft-deleted by owner {CustomerId} — R2 purge qua retention worker",
            documentId, customerId);
    }

    public async Task<IdentityDocumentAttachResult> ReplaceAsync(
        Guid documentId, Guid customerId, AttachIdentityDocumentRequest request, CancellationToken ct = default)
    {
        var old = await LoadOwnedAsync(documentId, customerId, ct);

        var result = await AttachAsync(customerId, request, ct);
        // Dedup trả chính doc cũ (re-upload đúng file) → no-op, không supersede chính mình.
        // Rejected/Superseded đã terminal → giữ nguyên (MarkSuperseded sẽ throw).
        if (result.DocumentId != old.Id
            && old.Status is IdentityDocumentStatus.Pending or IdentityDocumentStatus.Verified)
        {
            old.MarkSuperseded();
            await dbContext.SaveChangesAsync(ct);
        }

        logger.LogInformation("Vault doc {OldId} replaced by {NewId} for customer {CustomerId} (old status {Status})",
            old.Id, result.DocumentId, customerId, old.Status);
        return result;
    }

    public async Task<IdentityDocumentContent?> GetOwnerContentAsync(
        Guid documentId, Guid customerId, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && !d.IsDeleted, ct);

        if (doc is null) return null;
        if (doc.CustomerId != customerId)
            throw new UnauthorizedAccessException("Document does not belong to this customer.");

        return await LoadContentAsync(doc, ct);
    }

    public async Task<IdentityDocumentContent?> GetAdminContentAsync(Guid documentId, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId, ct);

        return doc is null ? null : await LoadContentAsync(doc, ct);
    }

    public async Task<IdentityDocumentContent?> GetOfficerContentAsync(
        Guid documentId, Guid htxTenantId, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && !d.IsDeleted, ct);
        if (doc is null) return null;

        // IDOR: doc phải được attach vào application của tenant officer (VaultDocumentId ref).
        // MembershipApplication.TenantId = htx_id (HTX chủ quản). So sánh VO trực tiếp
        // (converter tự apply — KHÔNG .Value, EF không translate được).
        var htxTenant = new VanAn.Shared.Domain.TenantId(htxTenantId);
        var attachedToTenant = await dbContext.MembershipDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.VaultDocumentId == documentId && !m.IsDeleted)
            .Join(dbContext.MembershipApplications.IgnoreQueryFilters(),
                m => m.ApplicationId, a => a.Id, (m, a) => a.TenantId)
            .AnyAsync(t => t == htxTenant, ct);
        if (!attachedToTenant)
            throw new UnauthorizedAccessException("Document is not attached to an application of this tenant.");

        return await LoadContentAsync(doc, ct);
    }

    public async Task VerifyAsync(Guid documentId, Guid reviewerUserId, CancellationToken ct = default)
    {
        var doc = await LoadAsync(documentId, ct);
        doc.MarkVerified(reviewerUserId);
        await dbContext.SaveChangesAsync(ct);
        logger.LogInformation("Vault doc {DocId} verified by {Reviewer}", documentId, reviewerUserId);
    }

    public async Task RejectAsync(Guid documentId, Guid reviewerUserId, string reason, CancellationToken ct = default)
    {
        var doc = await LoadAsync(documentId, ct);
        doc.MarkRejected(reviewerUserId, reason);
        await dbContext.SaveChangesAsync(ct);
        logger.LogInformation("Vault doc {DocId} rejected by {Reviewer} — {Reason}", documentId, reviewerUserId, reason);
    }

    public async Task<IReadOnlyList<IdentityDocumentDto>> ListForReviewAsync(
        Guid? customerId, IdentityDocumentStatus? status, CancellationToken ct = default)
    {
        var query = dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AsQueryable();

        if (customerId is not null) query = query.Where(d => d.CustomerId == customerId);
        if (status is not null) query = query.Where(d => d.Status == status);
        query = query.Where(d => !d.IsDeleted);

        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(200).ToListAsync(ct);
        return docs.Select(d => MapToDto(d, adminView: true)).ToList();
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private async Task<CustomerIdentityDocument> LoadAsync(Guid documentId, CancellationToken ct)
        => await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.Id == documentId, ct)
            ?? throw new KeyNotFoundException($"Identity document {documentId} not found.");

    /// <summary>Load + IDOR guard: doc tồn tại, chưa xóa, thuộc về customer.</summary>
    private async Task<CustomerIdentityDocument> LoadOwnedAsync(Guid documentId, Guid customerId, CancellationToken ct)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.Id == documentId && !d.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Identity document {documentId} not found.");
        if (doc.CustomerId != customerId)
            throw new UnauthorizedAccessException("Document does not belong to this customer.");
        return doc;
    }

    /// <summary>
    /// Fetch bytes từ R2 + decrypt khi key ".enc" (NĐ13 — doc mã hóa không có
    /// presigned URL; chỉ đọc qua download endpoint do server giải mã).
    /// </summary>
    private async Task<IdentityDocumentContent?> LoadContentAsync(CustomerIdentityDocument doc, CancellationToken ct)
    {
        if (r2Storage is null) return null;
        var bytes = await r2Storage.GetObjectBytesAsync(doc.R2Key, ct);
        if (bytes is null) return null;

        if (doc.R2Key.EndsWith(IdentityDocCrypto.EncryptedKeySuffix, StringComparison.OrdinalIgnoreCase))
        {
            var key = IdentityDocCrypto.ParseKey(configuration?["IdentityDocs:EncryptionKey"])
                ?? throw new InvalidOperationException("IdentityDocs:EncryptionKey not configured — cannot decrypt vault document.");
            bytes = IdentityDocCrypto.Decrypt(bytes, key);
        }

        return new IdentityDocumentContent(bytes, doc.ContentType ?? "application/octet-stream", doc.FileName);
    }

    /// <summary>URL cho client: doc .enc → download endpoint (server decrypt); khác → presigned.</summary>
    private string? DocUrl(CustomerIdentityDocument d, int ttlMinutes, bool adminView)
    {
        if (d.R2Key.EndsWith(IdentityDocCrypto.EncryptedKeySuffix, StringComparison.OrdinalIgnoreCase))
            return adminView
                ? $"api/v1/admin/identity-docs/{d.Id}/download"
                : $"api/v1/identity-docs/{d.Id}/download";
        return ResolveRef(d.R2Key, ttlMinutes);
    }

    /// <summary>
    /// DB value → URL xem được. Legacy rows lưu presigned URL (http*) → passthrough;
    /// key mới → presign on-demand. r2Storage null → trả ref thô (test env / chưa config).
    /// </summary>
    internal string? ResolveRef(string? stored, int ttlMinutes = PresignedTtlMinutes)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        if (stored.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return stored;
        if (r2Storage is null) return stored;
        try { return r2Storage.GetPresignedDownloadUrl(stored, ttlMinutes); }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Presign failed for key {Key}", stored);
            return null;
        }
    }

    private IdentityDocumentDto MapToDto(CustomerIdentityDocument d, bool adminView) => new(
        Id: d.Id,
        CustomerId: d.CustomerId,
        DocType: d.DocType.ToString(),
        Status: d.Status.ToString(),
        R2Key: d.R2Key,
        Url: DocUrl(d, PresignedTtlMinutes, adminView),
        Sha256: d.Sha256,
        SourceFlow: d.SourceFlow,
        SourceRefId: d.SourceRefId,
        ReviewNote: d.ReviewNote,
        VerifiedAt: d.VerifiedAt,
        FileName: d.FileName,
        CreatedAt: d.CreatedAt);
}
