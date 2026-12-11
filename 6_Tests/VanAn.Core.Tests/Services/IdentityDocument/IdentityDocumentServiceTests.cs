using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.IdentityDocument;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using Xunit;

namespace VanAn.Core.Tests.Services.IdentityDocument;

/// <summary>
/// DV-1 (2026-12-10): Customer Document Vault service tests.
/// Attach + SHA-256 dedup + GetReusable preference + IDOR guard + presign-at-read.
/// Uses real SQLite in-memory (pattern TenantClaimServiceTests).
/// </summary>
public class IdentityDocumentServiceTests
{
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid OtherCustomerId = Guid.NewGuid();
    private static readonly Guid ReviewerId = Guid.NewGuid();

    private readonly Mock<IR2StorageService> _r2Mock = new();

    private (TestContextScope scope, IdentityDocumentService sut) Setup(
        bool withR2 = true, byte[]? encryptionKey = null)
    {
        var scope = VanAnDbContextTestFactory.Create();
        if (withR2)
        {
            _r2Mock.Setup(r => r.GetPresignedDownloadUrl(It.IsAny<string>(), It.IsAny<int>()))
                .Returns((string key, int ttl) => $"https://r2.example/{key}?sig=abc&ttl={ttl}");
        }
        IConfiguration? config = encryptionKey is null ? null
            : new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IdentityDocs:EncryptionKey"] = Convert.ToBase64String(encryptionKey)
            }).Build();
        var sut = new IdentityDocumentService(
            scope.Context,
            NullLogger<IdentityDocumentService>.Instance,
            withR2 ? _r2Mock.Object : null,
            config);
        return (scope, sut);
    }

    private static AttachIdentityDocumentRequest Req(
        string docType = "IdCardFront",
        string r2Key = "identity/k1.jpg",
        string? sha256 = "hash-aaa")
        => new(docType, r2Key, sha256, "membership", Guid.NewGuid(), "v1", "cccd.jpg", "image/jpeg", 12345);

    // ── AttachAsync + dedup ────────────────────────────────────────────────

    [Fact(DisplayName = "AttachAsync_CreatesPendingDoc_WithPlatformTenant")]
    public async Task AttachAsync_CreatesPendingDoc()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var result = await sut.AttachAsync(CustomerId, Req());

            result.Deduplicated.Should().BeFalse();
            var doc = await scope.Context.CustomerIdentityDocuments
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(d => d.Id == result.DocumentId);
            doc.Should().NotBeNull();
            doc!.CustomerId.Should().Be(CustomerId);
            doc.DocType.Should().Be(IdentityDocumentType.IdCardFront);
            doc.Status.Should().Be(IdentityDocumentStatus.Pending);
            doc.R2Key.Should().Be("identity/k1.jpg");
            doc.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        }
    }

    [Fact(DisplayName = "AttachAsync_SameCustomerAndSha256_DedupsToExistingEntry")]
    public async Task AttachAsync_DedupsBySha256()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var first = await sut.AttachAsync(CustomerId, Req(r2Key: "identity/k1.jpg", sha256: "same-hash"));
            var second = await sut.AttachAsync(CustomerId, Req(r2Key: "identity/k1-copy.jpg", sha256: "same-hash"));

            second.Deduplicated.Should().BeTrue();
            second.DocumentId.Should().Be(first.DocumentId);
            (await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters().CountAsync())
                .Should().Be(1);
        }
    }

    [Fact(DisplayName = "AttachAsync_OtherCustomer_SameSha256_CreatesSeparateEntry")]
    public async Task AttachAsync_DedupIsPerCustomer()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            await sut.AttachAsync(CustomerId, Req(sha256: "same-hash"));
            var other = await sut.AttachAsync(OtherCustomerId, Req(sha256: "same-hash"));

            other.Deduplicated.Should().BeFalse();
            (await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters().CountAsync())
                .Should().Be(2);
        }
    }

    [Fact(DisplayName = "AttachAsync_NoSha256_NeverDedups")]
    public async Task AttachAsync_NullHash_NoDedup()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            await sut.AttachAsync(CustomerId, Req(r2Key: "k1", sha256: null));
            var second = await sut.AttachAsync(CustomerId, Req(r2Key: "k1", sha256: null));

            second.Deduplicated.Should().BeFalse();
            (await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters().CountAsync())
                .Should().Be(2);
        }
    }

    [Fact(DisplayName = "AttachAsync_InvalidDocType_Throws")]
    public async Task AttachAsync_InvalidDocType_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var act = () => sut.AttachAsync(CustomerId, Req(docType: "NotAType"));
            await act.Should().ThrowAsync<ArgumentException>();
        }
    }

    // ── List / reusable / presign ──────────────────────────────────────────

    [Fact(DisplayName = "ListForCustomerAsync_ResolvesR2Key_ToPresignedUrl")]
    public async Task List_PresignsKey()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            await sut.AttachAsync(CustomerId, Req(r2Key: "identity/vault-doc.jpg"));

            var docs = await sut.ListForCustomerAsync(CustomerId);

            docs.Should().HaveCount(1);
            docs[0].Url.Should().Be("https://r2.example/identity/vault-doc.jpg?sig=abc&ttl=120");
            docs[0].R2Key.Should().Be("identity/vault-doc.jpg");
        }
    }

    [Fact(DisplayName = "GetReusableAsync_PrefersVerified_OverPending")]
    public async Task GetReusable_PrefersVerified()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var verified = await sut.AttachAsync(CustomerId, Req(r2Key: "verified.jpg", sha256: "h1"));
            await sut.VerifyAsync(verified.DocumentId, ReviewerId);
            await sut.AttachAsync(CustomerId, Req(r2Key: "pending.jpg", sha256: "h2"));

            var doc = await sut.GetReusableAsync(CustomerId, IdentityDocumentType.IdCardFront);

            doc.Should().NotBeNull();
            doc!.Id.Should().Be(verified.DocumentId);
            doc.Status.Should().Be("Verified");
        }
    }

    [Fact(DisplayName = "GetReusableAsync_RejectedDoc_NotReturned")]
    public async Task GetReusable_ExcludesRejected()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var rejected = await sut.AttachAsync(CustomerId, Req(sha256: "h1"));
            await sut.RejectAsync(rejected.DocumentId, ReviewerId, "Ảnh mờ");

            var doc = await sut.GetReusableAsync(CustomerId, IdentityDocumentType.IdCardFront);

            doc.Should().BeNull();
        }
    }

    [Fact(DisplayName = "GetReusableAsync_WrongDocType_ReturnsNull")]
    public async Task GetReusable_WrongType_Null()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            await sut.AttachAsync(CustomerId, Req(docType: "IdCardFront"));

            var doc = await sut.GetReusableAsync(CustomerId, IdentityDocumentType.BusinessLicense);

            doc.Should().BeNull();
        }
    }

    // ── IDOR ───────────────────────────────────────────────────────────────

    [Fact(DisplayName = "GetOwnerUrlAsync_WrongCustomer_ThrowsUnauthorized")]
    public async Task GetOwnerUrl_Idor_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            var act = () => sut.GetOwnerUrlAsync(doc.DocumentId, OtherCustomerId);
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "GetOwnerUrlAsync_Owner_GetsPresignedUrl")]
    public async Task GetOwnerUrl_Owner_Ok()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req(r2Key: "mine.jpg"));

            var url = await sut.GetOwnerUrlAsync(doc.DocumentId, CustomerId, ttlMinutes: 60);

            url.Should().Be("https://r2.example/mine.jpg?sig=abc&ttl=60");
        }
    }

    // ── Verify / Reject lifecycle ──────────────────────────────────────────

    [Fact(DisplayName = "VerifyAsync_Pending_ToVerified_SetsReviewer")]
    public async Task Verify_Pending_Ok()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            await sut.VerifyAsync(doc.DocumentId, ReviewerId);

            var saved = await scope.Context.CustomerIdentityDocuments
                .IgnoreQueryFilters().FirstAsync(d => d.Id == doc.DocumentId);
            saved.Status.Should().Be(IdentityDocumentStatus.Verified);
            saved.VerifiedByUserId.Should().Be(ReviewerId);
            saved.VerifiedAt.Should().NotBeNull();
        }
    }

    [Fact(DisplayName = "VerifyAsync_AlreadyVerified_Throws")]
    public async Task Verify_Twice_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());
            await sut.VerifyAsync(doc.DocumentId, ReviewerId);

            var act = () => sut.VerifyAsync(doc.DocumentId, ReviewerId);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }
    }

    [Fact(DisplayName = "RejectAsync_SetsReason_AndReviewer")]
    public async Task Reject_SetsReason()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            await sut.RejectAsync(doc.DocumentId, ReviewerId, "Giấy tờ hết hạn");

            var saved = await scope.Context.CustomerIdentityDocuments
                .IgnoreQueryFilters().FirstAsync(d => d.Id == doc.DocumentId);
            saved.Status.Should().Be(IdentityDocumentStatus.Rejected);
            saved.ReviewNote.Should().Be("Giấy tờ hết hạn");
        }
    }

    [Fact(DisplayName = "RejectAsync_EmptyReason_Throws")]
    public async Task Reject_NoReason_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            var act = () => sut.RejectAsync(doc.DocumentId, ReviewerId, "");
            await act.Should().ThrowAsync<ArgumentException>();
        }
    }

    [Fact(DisplayName = "VerifyAsync_UnknownDoc_ThrowsNotFound")]
    public async Task Verify_Unknown_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var act = () => sut.VerifyAsync(Guid.NewGuid(), ReviewerId);
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    // ── ResolveRef back-compat ─────────────────────────────────────────────

    [Fact(DisplayName = "ResolveRef_LegacyHttpUrl_Passthrough")]
    public async Task ResolveRef_LegacyPassthrough()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            // Simulate legacy row: presigned URL stored directly (pre-Phase-0 data).
            var doc = CustomerIdentityDocument.Create(
                CustomerId, IdentityDocumentType.IdCardFront,
                "https://legacy-presigned.example/doc.jpg?sig=old", "h1", "claim");
            scope.Context.CustomerIdentityDocuments.Add(doc);
            await scope.Context.SaveChangesAsync();

            var docs = await sut.ListForCustomerAsync(CustomerId);

            docs[0].Url.Should().StartWith("https://legacy-presigned.example/");
            _r2Mock.Verify(r => r.GetPresignedDownloadUrl(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }
    }

    [Fact(DisplayName = "NoR2Storage_KeyReturnedRaw")]
    public async Task NoR2_RawKey()
    {
        var (scope, sut) = Setup(withR2: false);
        using (scope)
        {
            await sut.AttachAsync(CustomerId, Req(r2Key: "raw-key.jpg"));

            var docs = await sut.ListForCustomerAsync(CustomerId);

            docs[0].Url.Should().Be("raw-key.jpg");
        }
    }

    // ── DeleteAsync (customer xóa doc của mình — soft delete) ─────────────

    [Fact(DisplayName = "DeleteAsync_Owner_SoftDeletes_AndHidesFromList")]
    public async Task Delete_Owner_Hides()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            await sut.DeleteAsync(doc.DocumentId, CustomerId);

            (await sut.ListForCustomerAsync(CustomerId)).Should().BeEmpty();
            (await sut.GetReusableAsync(CustomerId, IdentityDocumentType.IdCardFront)).Should().BeNull();
            var raw = await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters()
                .FirstAsync(d => d.Id == doc.DocumentId);
            raw.IsDeleted.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "DeleteAsync_NonOwner_ThrowsUnauthorized")]
    public async Task Delete_NonOwner_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            var act = () => sut.DeleteAsync(doc.DocumentId, OtherCustomerId);
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "DeleteAsync_UnknownDoc_ThrowsNotFound")]
    public async Task Delete_Unknown_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var act = () => sut.DeleteAsync(Guid.NewGuid(), CustomerId);
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    // ── ReplaceAsync (customer thay thế doc — cũ Superseded, mới attach) ──

    [Fact(DisplayName = "ReplaceAsync_OldSuperseded_NewDocAttached")]
    public async Task Replace_SupersedesOld()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var old = await sut.AttachAsync(CustomerId, Req(r2Key: "identity/old.jpg", sha256: "h-old"));

            var result = await sut.ReplaceAsync(old.DocumentId, CustomerId,
                Req(r2Key: "identity/new.jpg", sha256: "h-new"));

            result.Deduplicated.Should().BeFalse();
            result.DocumentId.Should().NotBe(old.DocumentId);

            var oldDoc = await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters()
                .FirstAsync(d => d.Id == old.DocumentId);
            oldDoc.Status.Should().Be(IdentityDocumentStatus.Superseded);

            var list = await sut.ListForCustomerAsync(CustomerId);
            list.Should().HaveCount(2);
            var reusable = await sut.GetReusableAsync(CustomerId, IdentityDocumentType.IdCardFront);
            reusable!.Id.Should().Be(result.DocumentId);
        }
    }

    [Fact(DisplayName = "ReplaceAsync_NonOwner_ThrowsUnauthorized")]
    public async Task Replace_NonOwner_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await sut.AttachAsync(CustomerId, Req());

            var act = () => sut.ReplaceAsync(doc.DocumentId, OtherCustomerId,
                Req(r2Key: "identity/x.jpg", sha256: "h-x"));
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "ReplaceAsync_UnknownDoc_ThrowsNotFound")]
    public async Task Replace_Unknown_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var act = () => sut.ReplaceAsync(Guid.NewGuid(), CustomerId,
                Req(r2Key: "identity/x.jpg", sha256: "h-x"));
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    [Fact(DisplayName = "ReplaceAsync_SameFile_DedupToSelf_NoSupersede")]
    public async Task Replace_SameSha_NoSupersede()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            // Khách "thay thế" bằng đúng file cũ (cùng sha256) → dedup trả chính doc → no-op.
            var old = await sut.AttachAsync(CustomerId, Req(sha256: "h-same"));

            var result = await sut.ReplaceAsync(old.DocumentId, CustomerId, Req(sha256: "h-same"));

            result.DocumentId.Should().Be(old.DocumentId);
            result.Deduplicated.Should().BeTrue();
            var raw = await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters()
                .FirstAsync(d => d.Id == old.DocumentId);
            raw.Status.Should().Be(IdentityDocumentStatus.Pending); // không bị supersede chính mình
        }
    }

    [Fact(DisplayName = "ReplaceAsync_RejectedDoc_NewAttaches_OldStaysRejected")]
    public async Task Replace_Rejected_StaysRejected()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var old = await sut.AttachAsync(CustomerId, Req(sha256: "h-rej"));
            await sut.RejectAsync(old.DocumentId, ReviewerId, "ảnh mờ");

            var result = await sut.ReplaceAsync(old.DocumentId, CustomerId,
                Req(r2Key: "identity/fresh.jpg", sha256: "h-fresh"));

            result.Deduplicated.Should().BeFalse();
            var raw = await scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters()
                .FirstAsync(d => d.Id == old.DocumentId);
            raw.Status.Should().Be(IdentityDocumentStatus.Rejected); // terminal — không đổi
        }
    }

    [Fact(DisplayName = "Dedup_SkipsRejectedAndDeletedDocs_AllowsReupload")]
    public async Task Dedup_SkipsNonUsable()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            // Doc bị reject rồi upload lại đúng file → phải tạo entry MỚI (rejected doc không revive).
            var old = await sut.AttachAsync(CustomerId, Req(sha256: "h-dupe"));
            await sut.RejectAsync(old.DocumentId, ReviewerId, "sai giấy tờ");

            var reup = await sut.AttachAsync(CustomerId, Req(r2Key: "identity/reup.jpg", sha256: "h-dupe"));

            reup.Deduplicated.Should().BeFalse();
            reup.DocumentId.Should().NotBe(old.DocumentId);
        }
    }

    // ── Encrypted docs (.enc — NĐ13 encryption-at-rest) ────────────────────

    private async Task<CustomerIdentityDocument> SeedEncDoc(
        TestContextScope scope, string r2Key = "identity-docs/e1.enc", string sha = "h-enc")
    {
        var doc = CustomerIdentityDocument.Create(
            CustomerId, IdentityDocumentType.IdCardFront, r2Key, sha, "membership",
            consentVersion: "v1", fileName: "cccd.jpg", contentType: "image/jpeg");
        scope.Context.CustomerIdentityDocuments.Add(doc);
        await scope.Context.SaveChangesAsync();
        return doc;
    }

    [Fact(DisplayName = "DtoUrl_EncKey_PointToDownloadEndpoint_NotPresigned")]
    public async Task EncKey_UrlIsDownload()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await SeedEncDoc(scope);

            var list = await sut.ListForCustomerAsync(CustomerId);

            list[0].Url.Should().Be($"api/v1/identity-docs/{doc.Id}/download");
            _r2Mock.Verify(r => r.GetPresignedDownloadUrl(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }
    }

    [Fact(DisplayName = "ListForReview_EncKey_UrlIsAdminDownloadEndpoint")]
    public async Task EncKey_AdminUrlIsDownload()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await SeedEncDoc(scope);

            var list = await sut.ListForReviewAsync(null, null);

            list[0].Url.Should().Be($"api/v1/admin/identity-docs/{doc.Id}/download");
        }
    }

    [Fact(DisplayName = "GetOwnerUrl_EncKey_ReturnsDownloadPath")]
    public async Task EncKey_OwnerUrlIsDownload()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await SeedEncDoc(scope);

            var url = await sut.GetOwnerUrlAsync(doc.Id, CustomerId);

            url.Should().Be($"api/v1/identity-docs/{doc.Id}/download");
        }
    }

    [Fact(DisplayName = "GetOwnerContent_EncBlob_DecryptsToPlaintext")]
    public async Task OwnerContent_Encrypted_Decrypts()
    {
        var encKey = IdentityDocCrypto.GenerateKey();
        var (scope, sut) = Setup(encryptionKey: encKey);
        using (scope)
        {
            var plain = "CCCD-PII-bytes"u8.ToArray();
            var blob = IdentityDocCrypto.Encrypt(plain, encKey);
            _r2Mock.Setup(r => r.GetObjectBytesAsync("identity-docs/e1.enc", It.IsAny<CancellationToken>()))
                .ReturnsAsync(blob);
            var doc = await SeedEncDoc(scope);

            var content = await sut.GetOwnerContentAsync(doc.Id, CustomerId);

            content.Should().NotBeNull();
            content!.Bytes.Should().Equal(plain);
            content.ContentType.Should().Be("image/jpeg");
            content.FileName.Should().Be("cccd.jpg");
        }
    }

    [Fact(DisplayName = "GetOwnerContent_NonOwner_ThrowsUnauthorized")]
    public async Task OwnerContent_NonOwner_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await SeedEncDoc(scope);

            var act = () => sut.GetOwnerContentAsync(doc.Id, OtherCustomerId);
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "GetOwnerContent_PlainKey_ReturnsRawBytes")]
    public async Task OwnerContent_Plain_Passthrough()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var plain = "raw-jpg"u8.ToArray();
            _r2Mock.Setup(r => r.GetObjectBytesAsync("identity/plain.jpg", It.IsAny<CancellationToken>()))
                .ReturnsAsync(plain);
            var doc = await SeedEncDoc(scope, r2Key: "identity/plain.jpg", sha: "h-plain");

            var content = await sut.GetOwnerContentAsync(doc.Id, CustomerId);

            content!.Bytes.Should().Equal(plain); // doc cũ plaintext → trả nguyên, không decrypt
        }
    }

    [Fact(DisplayName = "GetOwnerContent_EncNoKeyConfigured_Throws")]
    public async Task OwnerContent_NoKey_Throws()
    {
        var (scope, sut) = Setup(encryptionKey: null);
        using (scope)
        {
            _r2Mock.Setup(r => r.GetObjectBytesAsync("identity-docs/e1.enc", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new byte[] { 1, 2, 3 });
            var doc = await SeedEncDoc(scope);

            var act = () => sut.GetOwnerContentAsync(doc.Id, CustomerId);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }
    }

    [Fact(DisplayName = "GetAdminContent_Missing_ReturnsNull")]
    public async Task AdminContent_Missing_Null()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            (await sut.GetAdminContentAsync(Guid.NewGuid())).Should().BeNull();
        }
    }

    [Fact(DisplayName = "GetAdminContent_EncBlob_Decrypts")]
    public async Task AdminContent_Encrypted_Decrypts()
    {
        var encKey = IdentityDocCrypto.GenerateKey();
        var (scope, sut) = Setup(encryptionKey: encKey);
        using (scope)
        {
            var plain = "admin-view"u8.ToArray();
            _r2Mock.Setup(r => r.GetObjectBytesAsync("identity-docs/e1.enc", It.IsAny<CancellationToken>()))
                .ReturnsAsync(IdentityDocCrypto.Encrypt(plain, encKey));
            var doc = await SeedEncDoc(scope);

            var content = await sut.GetAdminContentAsync(doc.Id);

            content!.Bytes.Should().Equal(plain);
        }
    }

    // ── Officer content (HTX officer xem doc attach vào hồ sơ của mình) ─────

    /// <summary>Seed: HTX tenant + customer + application + MembershipDocument vault-attached.</summary>
    private async Task SeedOfficerAttachmentAsync(
        TestContextScope scope, CustomerIdentityDocument vaultDoc, TenantId htxId)
    {
        var htx = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(htxId, "HTX Test");
        htx.MarkAsHtx();
        scope.Context.Tenants.Add(htx);
        var customer = new VanAn.Shared.Domain.Customer(htxId, "Nguyễn Văn A", "0901234567");
        scope.Context.Customers.Add(customer);
        var app = VanAn.Shared.Domain.Aggregates.MembershipAggregate.MembershipApplication.Create(
            htxId, customer.Id, VanAn.Shared.Domain.Aggregates.MembershipAggregate.MembershipType.OfficialMember,
            "Nguyễn Văn A", "0901234567", null, null,
            VanAn.Shared.Domain.Aggregates.MembershipAggregate.ExpectedRole.Seller);
        scope.Context.MembershipApplications.Add(app);
        var mdoc = VanAn.Shared.Domain.Aggregates.MembershipAggregate.MembershipDocument.Create(
            htxId, app.Id, VanAn.Shared.Domain.Aggregates.MembershipAggregate.MembershipDocumentType.PaperApplication,
            "v1", vaultDoc.R2Key, vaultDoc.Sha256, vaultDoc.Id);
        scope.Context.MembershipDocuments.Add(mdoc);
        await scope.Context.SaveChangesAsync();
    }

    [Fact(DisplayName = "GetOfficerContent_DocAttachedToTenant_DecryptsAndReturns")]
    public async Task OfficerContent_Attached_Ok()
    {
        var encKey = IdentityDocCrypto.GenerateKey();
        var htxId = new TenantId(Guid.NewGuid());
        var (scope, sut) = Setup(encryptionKey: encKey);
        using (scope)
        {
            var plain = "officer-view"u8.ToArray();
            _r2Mock.Setup(r => r.GetObjectBytesAsync("identity-docs/e1.enc", It.IsAny<CancellationToken>()))
                .ReturnsAsync(IdentityDocCrypto.Encrypt(plain, encKey));
            var doc = await SeedEncDoc(scope);
            await SeedOfficerAttachmentAsync(scope, doc, htxId);

            var content = await sut.GetOfficerContentAsync(doc.Id, htxId.Value);

            content.Should().NotBeNull();
            content!.Bytes.Should().Equal(plain);
        }
    }

    [Fact(DisplayName = "GetOfficerContent_WrongTenant_ThrowsUnauthorized")]
    public async Task OfficerContent_WrongTenant_Throws()
    {
        var htxId = new TenantId(Guid.NewGuid());
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await SeedEncDoc(scope);
            await SeedOfficerAttachmentAsync(scope, doc, htxId);

            var act = () => sut.GetOfficerContentAsync(doc.Id, Guid.NewGuid());
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "GetOfficerContent_NotAttached_ThrowsUnauthorized")]
    public async Task OfficerContent_NotAttached_Throws()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            var doc = await SeedEncDoc(scope);

            var act = () => sut.GetOfficerContentAsync(doc.Id, Guid.NewGuid());
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "GetOfficerContent_Missing_ReturnsNull")]
    public async Task OfficerContent_Missing_Null()
    {
        var (scope, sut) = Setup();
        using (scope)
        {
            (await sut.GetOfficerContentAsync(Guid.NewGuid(), Guid.NewGuid())).Should().BeNull();
        }
    }
}
