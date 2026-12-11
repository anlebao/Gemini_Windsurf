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
    IR2StorageService? r2Storage = null) : IIdentityDocumentService
{
    private const int PresignedTtlMinutes = 120;

    public async Task<IdentityDocumentAttachResult> AttachAsync(
        Guid customerId, AttachIdentityDocumentRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<IdentityDocumentType>(request.DocType, ignoreCase: true, out var docType))
            throw new ArgumentException($"Invalid DocType: {request.DocType}.");

        // Dedup theo SHA-256 — cùng file upload lại → trả entry cũ (idempotent).
        if (!string.IsNullOrWhiteSpace(request.Sha256))
        {
            var existing = await dbContext.CustomerIdentityDocuments
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(d => d.CustomerId == customerId && d.Sha256 == request.Sha256, ct);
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
            .Where(d => d.CustomerId == customerId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(ct);

        return docs.Select(MapToDto).ToList();
    }

    public async Task<IdentityDocumentDto?> GetReusableAsync(
        Guid customerId, IdentityDocumentType docType, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.CustomerId == customerId && d.DocType == docType
                && (d.Status == IdentityDocumentStatus.Pending || d.Status == IdentityDocumentStatus.Verified))
            .OrderByDescending(d => d.Status)        // Verified (1) trước Pending (0)
            .ThenByDescending(d => d.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return doc is null ? null : MapToDto(doc);
    }

    public async Task<string?> GetOwnerUrlAsync(
        Guid documentId, Guid customerId, int ttlMinutes = 60, CancellationToken ct = default)
    {
        var doc = await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId, ct);

        if (doc is null) return null;
        if (doc.CustomerId != customerId)
            throw new UnauthorizedAccessException("Document does not belong to this customer.");

        return ResolveRef(doc.R2Key, ttlMinutes);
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

        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(200).ToListAsync(ct);
        return docs.Select(MapToDto).ToList();
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private async Task<CustomerIdentityDocument> LoadAsync(Guid documentId, CancellationToken ct)
        => await dbContext.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.Id == documentId, ct)
            ?? throw new KeyNotFoundException($"Identity document {documentId} not found.");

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

    private IdentityDocumentDto MapToDto(CustomerIdentityDocument d) => new(
        Id: d.Id,
        CustomerId: d.CustomerId,
        DocType: d.DocType.ToString(),
        Status: d.Status.ToString(),
        R2Key: d.R2Key,
        Url: ResolveRef(d.R2Key),
        Sha256: d.Sha256,
        SourceFlow: d.SourceFlow,
        SourceRefId: d.SourceRefId,
        ReviewNote: d.ReviewNote,
        VerifiedAt: d.VerifiedAt,
        FileName: d.FileName,
        CreatedAt: d.CreatedAt);
}
