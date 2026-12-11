using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Membership
{
    /// <summary>
    /// Membership Infrastructure (2026-09-29): Tài liệu đính kèm hồ sơ (SRS §17.2).
    /// Append-only evidence — chỉ thêm, không Update/Delete.
    /// </summary>
    public class MembershipDocumentService(
        IVanAnDbContext dbContext,
        ILogger<MembershipDocumentService> logger,
        IR2StorageService? r2Storage = null) : IMembershipDocumentService
    {
        public async Task<Guid> AttachAsync(
            Guid applicationId,
            Guid applicantCustomerId,
            MembershipDocumentType documentType,
            string documentVersion,
            string storageReference,
            string? hash = null,
            Guid? vaultDocumentId = null,
            CancellationToken ct = default)
        {
            if (applicantCustomerId == Guid.Empty)
                throw new ArgumentException("ApplicantCustomerId cannot be empty.", nameof(applicantCustomerId));

            var application = await dbContext.MembershipApplications
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                ?? throw new KeyNotFoundException($"Membership application {applicationId} not found.");

            // IDOR guard: chỉ applicant sở hữu hồ sơ mới đính kèm được
            if (application.ApplicantCustomerId != applicantCustomerId)
                throw new UnauthorizedAccessException("Applicant does not own this application.");

            // DV-1: attach bằng reuse từ Customer Document Vault — copy R2Key + hash,
            // IDOR guard: vault doc phải thuộc về applicant.
            if (vaultDocumentId is not null)
            {
                var vaultDoc = await dbContext.CustomerIdentityDocuments
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(d => d.Id == vaultDocumentId.Value, ct)
                    ?? throw new KeyNotFoundException($"Vault document {vaultDocumentId} not found.");
                if (vaultDoc.CustomerId != applicantCustomerId)
                    throw new UnauthorizedAccessException("Vault document does not belong to this applicant.");
                if (!vaultDoc.IsUsable())
                    throw new InvalidOperationException($"Vault document is not usable (status {vaultDoc.Status}).");

                storageReference = vaultDoc.R2Key;
                hash = vaultDoc.Sha256;
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(storageReference);

            var document = MembershipDocument.Create(
                application.TenantId,
                applicationId,
                documentType,
                documentVersion,
                storageReference,
                hash,
                vaultDocumentId);

            dbContext.MembershipDocuments.Add(document);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "Membership document {DocumentId} attached ({Type}) to application {ApplicationId}",
                document.Id, documentType, applicationId);
            return document.Id;
        }

        public async Task<IReadOnlyList<MembershipDocumentDto>> ListForApplicationAsync(
            Guid applicationId,
            CancellationToken ct = default)
        {
            var documents = await dbContext.MembershipDocuments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(d => d.ApplicationId == applicationId)
                .OrderByDescending(d => d.CreatedAt)
                .ToListAsync(ct);

            return documents.Select(d => new MembershipDocumentDto(
                Id: d.Id,
                HtxTenantId: d.TenantId.Value,
                ApplicationId: d.ApplicationId,
                DocumentType: d.DocumentType.ToString(),
                DocumentVersion: d.DocumentVersion,
                // DV-1 Phase 3: vault doc mã hóa (.enc) → presign trả ciphertext;
                // officer xem qua officer-download endpoint (server decrypt + IDOR tenant).
                StorageReference: d.StorageReference.EndsWith(".enc", StringComparison.OrdinalIgnoreCase)
                    && d.VaultDocumentId is Guid vaultId
                        ? $"api/v1/identity-docs/{vaultId}/officer-download"
                        : ResolveRef(d.StorageReference),
                Hash: d.Hash,
                CreatedAt: d.CreatedAt,
                VaultDocumentId: d.VaultDocumentId)).ToList();
        }

        /// <summary>
        /// DV-1: DB value → URL xem được. Legacy rows lưu presigned URL (http*) →
        /// passthrough; R2 key mới → presign on-demand 120'. r2Storage null → ref thô.
        /// </summary>
        private string? ResolveRef(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return null;
            if (stored.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return stored;
            if (r2Storage is null) return stored;
            try { return r2Storage.GetPresignedDownloadUrl(stored, 120); }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Presign failed for doc key {Key}", stored);
                return null;
            }
        }
    }
}
