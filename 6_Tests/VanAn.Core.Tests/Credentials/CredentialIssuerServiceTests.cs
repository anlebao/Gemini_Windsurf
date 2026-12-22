using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Credentials;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Credentials;

/// <summary>
/// PR5A TDD T6–T9 — CredentialIssuerService tests on real SQLite in-memory via VanAnDbContextTestFactory.
/// </summary>
public class CredentialIssuerServiceTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid HtxTenantId = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid RegularTenantId = Guid.Parse("22222222-2222-2222-2222-222222222202");
    private static readonly Guid CustomerA = Guid.Parse("33333333-3333-3333-3333-333333333301");

    private static TenantEntity CreateHtxTenant(Guid id, string name = "HTX Nông Nghiệp X")
    {
        var t = TenantEntity.CreateCompany(new TenantId(id), name);
        t.MarkAsHtx();
        return t;
    }

    [Fact(DisplayName = "T6: Create HTX issuer for Active HTX tenant -> PendingReview; non-HTX tenant rejected")]
    public async Task T6_CreateHtxIssuer_ValidatesTenantType()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.Context.Tenants.Add(CreateHtxTenant(HtxTenantId));
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(RegularTenantId), "Shop Thường"));
        await scope.Context.SaveChangesAsync();

        var service = new CredentialIssuerService(scope.Context, NullLogger<CredentialIssuerService>.Instance);

        var id = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, HtxTenantId, "HTX Nông Nghiệp X", "HTX NN X"),
            AdminId, CancellationToken.None);

        var dto = await service.GetAsync(id, CancellationToken.None);
        dto.Should().NotBeNull();
        dto!.Status.Should().Be(CredentialIssuerStatus.PendingReview);
        dto.IssuerType.Should().Be(CredentialIssuerType.Htx);
        dto.TrustLevel.Should().Be(CredentialIssuerTrustLevel.Tenant);
        dto.TenantIdValue.Should().Be(HtxTenantId);

        // Regular (non-HTX) tenant cannot be registered as HTX issuer
        await FluentActions.Invoking(() => service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, RegularTenantId, "Not an HTX", null),
            AdminId, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T7: Duplicate active issuer for same tenant/type is blocked with deterministic conflict (not 500)")]
    public async Task T7_DuplicateActiveIssuer_BlockedDeterministically()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.Context.Tenants.Add(CreateHtxTenant(HtxTenantId));
        await scope.Context.SaveChangesAsync();

        var service = new CredentialIssuerService(scope.Context, NullLogger<CredentialIssuerService>.Instance);

        var firstId = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, HtxTenantId, "HTX Issuer 1", null),
            AdminId, CancellationToken.None);
        await service.ActivateAsync(firstId, ReviewerId, "ok", CancellationToken.None);

        var secondId = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, HtxTenantId, "HTX Issuer 2", null),
            AdminId, CancellationToken.None);

        await FluentActions.Invoking(() => service.ActivateAsync(secondId, ReviewerId, "dup", CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();

        // Platform singleton active issuer also blocked
        var p1 = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Platform, null, "Platform 1", null),
            AdminId, CancellationToken.None);
        await service.ActivateAsync(p1, ReviewerId, "ok", CancellationToken.None);

        var p2 = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Platform, null, "Platform 2", null),
            AdminId, CancellationToken.None);
        await FluentActions.Invoking(() => service.ActivateAsync(p2, ReviewerId, "dup", CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T8: Activate fails when tenant suspended/inactive/deleted; succeeds when valid with audit fields")]
    public async Task T8_ActivateIssuer_ChecksTenantActiveAndSetsAudit()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var activeHtx = CreateHtxTenant(HtxTenantId, "HTX Active");
        var suspendedHtx = CreateHtxTenant(RegularTenantId, "HTX Suspended");
        scope.Context.Tenants.AddRange(activeHtx, suspendedHtx);
        await scope.Context.SaveChangesAsync();

        var service = new CredentialIssuerService(scope.Context, NullLogger<CredentialIssuerService>.Instance);

        var idSuspended = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, RegularTenantId, "HTX Susp", null),
            AdminId, CancellationToken.None);

        // Suspend tenant before activation
        suspendedHtx.Deactivate("Suspended by admin");
        await scope.Context.SaveChangesAsync();

        await FluentActions.Invoking(() => service.ActivateAsync(idSuspended, ReviewerId, "try", CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();

        var idActive = await service.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, HtxTenantId, "HTX Valid", null),
            AdminId, CancellationToken.None);
        await service.ActivateAsync(idActive, ReviewerId, "approved", CancellationToken.None);

        var dto = await service.GetAsync(idActive, CancellationToken.None);
        dto!.Status.Should().Be(CredentialIssuerStatus.Active);
        dto.ReviewedByUserId.Should().Be(ReviewerId);
        dto.ReviewedAt.Should().NotBeNull();
        dto.ReviewNote.Should().Be("approved");
    }

    [Fact(DisplayName = "T9: Suspending or revoking issuer causes credential real-time validation to fail-closed")]
    public async Task T9_SuspendOrRevokeIssuer_FailsClosedValidation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var issuerService = new CredentialIssuerService(scope.Context, NullLogger<CredentialIssuerService>.Instance);
        var credService = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);

        var platformId = await issuerService.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Platform, null, "Vạn An Platform", null),
            AdminId, CancellationToken.None);
        await issuerService.ActivateAsync(platformId, ReviewerId, "ok", CancellationToken.None);

        // Seed verified BusinessLicense doc
        var doc = CustomerIdentityDocument.Create(CustomerA, IdentityDocumentType.BusinessLicense, "vault/gpkd.enc", "sha-gpkd", "manual");
        doc.MarkVerified(ReviewerId);
        scope.Context.CustomerIdentityDocuments.Add(doc);
        await scope.Context.SaveChangesAsync();

        var credId = await credService.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None);

        (await credService.ValidateForPresentationAsync(credId, CancellationToken.None)).IsValid.Should().BeTrue();

        // Suspend issuer -> validation fail-closed
        await issuerService.SuspendAsync(platformId, AdminId, "audit hold", CancellationToken.None);
        var afterSuspend = await credService.ValidateForPresentationAsync(credId, CancellationToken.None);
        afterSuspend.IsValid.Should().BeFalse();

        // Reactivate -> valid again
        await issuerService.ActivateAsync(platformId, ReviewerId, "cleared", CancellationToken.None);
        (await credService.ValidateForPresentationAsync(credId, CancellationToken.None)).IsValid.Should().BeTrue();

        // Revoke issuer -> fail-closed permanently
        await issuerService.RevokeAsync(platformId, AdminId, "decommissioned", CancellationToken.None);
        (await credService.ValidateForPresentationAsync(credId, CancellationToken.None)).IsValid.Should().BeFalse();
    }
}
