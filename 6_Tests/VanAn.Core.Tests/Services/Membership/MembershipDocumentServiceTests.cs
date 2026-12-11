using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.IdentityDocument;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;

namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// DV-1 (2026-12-10): MembershipDocumentService — attach qua vault reference
/// (reuse giấy tờ, IDOR guard, IsUsable) + presign-at-read cho StorageReference.
/// </summary>
public class MembershipDocumentServiceTests
{
    private static readonly TenantId HtxId = new(Guid.NewGuid());
    private Guid ApplicantId;   // = customer.Id sau khi seed (FK ApplicantsCustomerId → Customers)
    private static readonly Guid OtherCustomerId = Guid.NewGuid();

    private readonly Mock<IR2StorageService> _r2Mock = new();

    private async Task<(TestContextScope scope, MembershipDocumentService sut, Guid applicationId)> SetupAsync()
    {
        var scope = VanAnDbContextTestFactory.Create();
        _r2Mock.Setup(r => r.GetPresignedDownloadUrl(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string key, int ttl) => $"https://r2.example/{key}?ttl={ttl}");

        // FK: MembershipApplication.TenantId → Tenants, ApplicantCustomerId → Customers.
        var htx = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(HtxId, "HTX Test");
        htx.MarkAsHtx();
        scope.Context.Tenants.Add(htx);
        var customer = new VanAn.Shared.Domain.Customer(HtxId, "Nguyễn Văn A", "0901234567");
        scope.Context.Customers.Add(customer);
        await scope.Context.SaveChangesAsync();
        ApplicantId = customer.Id;

        var app = MembershipApplication.Create(
            HtxId, ApplicantId, MembershipType.OfficialMember,
            "Nguyễn Văn A", "0901234567", null, null, ExpectedRole.Seller);
        scope.Context.MembershipApplications.Add(app);
        await scope.Context.SaveChangesAsync();

        var sut = new MembershipDocumentService(
            scope.Context, NullLogger<MembershipDocumentService>.Instance, _r2Mock.Object);
        return (scope, sut, app.Id);
    }

    private static async Task<Guid> AddVaultDocAsync(TestContextScope scope, Guid customerId,
        string r2Key = "vault/doc.jpg", string sha = "sha-doc",
        IdentityDocumentStatus status = IdentityDocumentStatus.Verified)
    {
        var doc = CustomerIdentityDocument.Create(customerId, IdentityDocumentType.PaperForm, r2Key, sha, "membership");
        if (status == IdentityDocumentStatus.Verified) doc.MarkVerified(Guid.NewGuid());
        else if (status == IdentityDocumentStatus.Rejected) doc.MarkRejected(Guid.NewGuid(), "bad");
        scope.Context.CustomerIdentityDocuments.Add(doc);
        await scope.Context.SaveChangesAsync();
        return doc.Id;
    }

    // ── Vault attach ───────────────────────────────────────────────────────

    [Fact(DisplayName = "AttachAsync_VaultDoc_CopiesR2KeyAndHash_SetsVaultLink")]
    public async Task Attach_Vault_CopiesRef()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var vaultDocId = await AddVaultDocAsync(scope, ApplicantId, "vault/signed-form.jpg", "sha-999");

            var docId = await sut.AttachAsync(
                appId, ApplicantId, MembershipDocumentType.PaperApplication, "v1",
                storageReference: string.Empty, vaultDocumentId: vaultDocId);

            var doc = await scope.Context.MembershipDocuments.IgnoreQueryFilters()
                .FirstAsync(d => d.Id == docId);
            doc.VaultDocumentId.Should().Be(vaultDocId);
            doc.StorageReference.Should().Be("vault/signed-form.jpg");  // R2 key — NOT presigned URL
            doc.Hash.Should().Be("sha-999");
        }
    }

    [Fact(DisplayName = "AttachAsync_VaultDoc_OtherCustomer_ThrowsUnauthorized")]
    public async Task Attach_Vault_Idor_Throws()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var vaultDocId = await AddVaultDocAsync(scope, OtherCustomerId);

            var act = () => sut.AttachAsync(
                appId, ApplicantId, MembershipDocumentType.PaperApplication, "v1",
                string.Empty, vaultDocumentId: vaultDocId);
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Fact(DisplayName = "AttachAsync_VaultDoc_Rejected_ThrowsNotUsable")]
    public async Task Attach_Vault_NotUsable_Throws()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var vaultDocId = await AddVaultDocAsync(scope, ApplicantId, status: IdentityDocumentStatus.Rejected);

            var act = () => sut.AttachAsync(
                appId, ApplicantId, MembershipDocumentType.PaperApplication, "v1",
                string.Empty, vaultDocumentId: vaultDocId);
            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not usable*");
        }
    }

    [Fact(DisplayName = "AttachAsync_VaultDoc_NotFound_Throws")]
    public async Task Attach_Vault_NotFound_Throws()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var act = () => sut.AttachAsync(
                appId, ApplicantId, MembershipDocumentType.PaperApplication, "v1",
                string.Empty, vaultDocumentId: Guid.NewGuid());
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    // ── Direct attach + presign-at-read ────────────────────────────────────

    [Fact(DisplayName = "AttachAsync_Direct_StoresKey_List_PresignsUrl")]
    public async Task Attach_Direct_PresignOnRead()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var docId = await sut.AttachAsync(
                appId, ApplicantId, MembershipDocumentType.Signature, "v1",
                "membership-signatures/sig.png", "sha-sig");

            var docs = await sut.ListForApplicationAsync(appId);

            docs.Should().HaveCount(1);
            // DTO exposes presigned URL — DB keeps the raw key.
            docs[0].StorageReference.Should().Be("https://r2.example/membership-signatures/sig.png?ttl=120");
            var stored = await scope.Context.MembershipDocuments.IgnoreQueryFilters()
                .FirstAsync(d => d.Id == docId);
            stored.StorageReference.Should().Be("membership-signatures/sig.png");
        }
    }

    [Fact(DisplayName = "ListForApplicationAsync_LegacyHttpRef_Passthrough")]
    public async Task List_LegacyUrl_Passthrough()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var legacy = MembershipDocument.Create(
                HtxId, appId, MembershipDocumentType.Other, "v1",
                "https://cloudinary.example/old-doc.jpg");
            scope.Context.MembershipDocuments.Add(legacy);
            await scope.Context.SaveChangesAsync();

            var docs = await sut.ListForApplicationAsync(appId);

            docs[0].StorageReference.Should().Be("https://cloudinary.example/old-doc.jpg");
            _r2Mock.Verify(r => r.GetPresignedDownloadUrl(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }
    }

    [Fact(DisplayName = "AttachAsync_NotApplicant_ThrowsUnauthorized")]
    public async Task Attach_NotApplicant_Throws()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var act = () => sut.AttachAsync(
                appId, OtherCustomerId, MembershipDocumentType.Signature, "v1", "key.png");
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }
}
