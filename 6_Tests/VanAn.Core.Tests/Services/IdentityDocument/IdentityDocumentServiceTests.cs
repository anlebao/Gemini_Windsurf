using FluentAssertions;
using Microsoft.EntityFrameworkCore;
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

    private (TestContextScope scope, IdentityDocumentService sut) Setup(bool withR2 = true)
    {
        var scope = VanAnDbContextTestFactory.Create();
        if (withR2)
        {
            _r2Mock.Setup(r => r.GetPresignedDownloadUrl(It.IsAny<string>(), It.IsAny<int>()))
                .Returns((string key, int ttl) => $"https://r2.example/{key}?sig=abc&ttl={ttl}");
        }
        var sut = new IdentityDocumentService(
            scope.Context,
            NullLogger<IdentityDocumentService>.Instance,
            withR2 ? _r2Mock.Object : null);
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
}
