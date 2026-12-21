using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Credentials;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Credentials;

/// <summary>
/// PR5A TDD T10–T19 — CustomerCredentialService issuance, revocation, and HTX/evidence reconciliation
/// on real SQLite in-memory via VanAnDbContextTestFactory.
/// </summary>
public class CustomerCredentialServiceTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid CustomerA = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly Guid CustomerB = Guid.Parse("33333333-3333-3333-3333-333333333302");
    private static readonly Guid HtxTenantA = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid HtxTenantB = Guid.Parse("22222222-2222-2222-2222-222222222202");
    private static readonly Guid BusinessMemberTenant = Guid.Parse("22222222-2222-2222-2222-222222222203");

    private static async Task<Guid> SeedActivePlatformIssuerAsync(TestContextScope scope)
    {
        var issuer = CredentialIssuer.Create(CredentialIssuerType.Platform, null, "Vạn An Platform", "Vạn An", AdminId);
        issuer.Activate(ReviewerId, "seed");
        scope.Context.CredentialIssuers.Add(issuer);
        await scope.Context.SaveChangesAsync();
        return issuer.Id;
    }

    private static async Task<Guid> SeedActiveHtxWithIssuerAsync(TestContextScope scope, Guid tenantId, string name)
    {
        var t = TenantEntity.CreateCompany(new TenantId(tenantId), name);
        t.MarkAsHtx();
        scope.Context.Tenants.Add(t);

        var issuer = CredentialIssuer.Create(CredentialIssuerType.Htx, tenantId, name, null, AdminId);
        issuer.Activate(ReviewerId, "seed");
        scope.Context.CredentialIssuers.Add(issuer);
        await scope.Context.SaveChangesAsync();
        return issuer.Id;
    }

    private static CustomerIdentityDocument NewVerifiedDoc(Guid customerId, IdentityDocumentType type, string key, string sha)
    {
        var doc = CustomerIdentityDocument.Create(customerId, type, key, sha, "manual");
        doc.MarkVerified(ReviewerId);
        return doc;
    }

    [Fact(DisplayName = "T10: IdentityVerified without both front AND back Verified docs cannot be issued")]
    public async Task T10_IdentityVerified_MissingFrontOrBack_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);

        // Only front verified
        scope.Context.CustomerIdentityDocuments.Add(NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardFront, "vault/f.enc", "sha-f"));
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);

        await FluentActions.Invoking(() => service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.IdentityVerified, AdminId, null, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T11: IdentityVerified with front+back Verified creates Active credential + 2 evidence rows + 1 Issued event")]
    public async Task T11_IdentityVerified_HappyPath()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);

        var front = NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardFront, "vault/f.enc", "sha-f");
        var back = NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardBack, "vault/b.enc", "sha-b");
        scope.Context.CustomerIdentityDocuments.AddRange(front, back);
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);
        var credId = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.IdentityVerified, AdminId, null, CancellationToken.None);

        var cred = await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync(c => c.Id == credId);
        cred.Status.Should().Be(CustomerCredentialStatus.Active);

        var evidences = await scope.Context.CustomerCredentialEvidences.IgnoreQueryFilters()
            .Where(e => e.CredentialId == credId).ToListAsync();
        evidences.Select(e => e.VaultDocumentId).Should().BeEquivalentTo(new[] { front.Id, back.Id });

        var events = await scope.Context.CustomerCredentialEvents.IgnoreQueryFilters()
            .Where(e => e.CredentialId == credId).ToListAsync();
        events.Should().ContainSingle(e => e.EventType == CredentialEventType.Issued);
    }

    [Fact(DisplayName = "T12: Rejected, Superseded, or soft-deleted docs are not accepted as evidence")]
    public async Task T12_InvalidStatusOrDeletedDocs_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);

        var front = NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardFront, "vault/f.enc", "sha-f");
        var backSuperseded = NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardBack, "vault/b1.enc", "sha-b1");
        backSuperseded.MarkSuperseded();

        var backRejected = CustomerIdentityDocument.Create(CustomerA, IdentityDocumentType.IdCardBack, "vault/b2.enc", "sha-b2", "manual");
        backRejected.MarkRejected(ReviewerId, "blurry");

        var backDeleted = NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardBack, "vault/b3.enc", "sha-b3");
        backDeleted.SoftDelete();

        scope.Context.CustomerIdentityDocuments.AddRange(front, backSuperseded, backRejected, backDeleted);
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);

        await FluentActions.Invoking(() => service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.IdentityVerified, AdminId, null, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T13: BusinessLicenseVerified requires BusinessLicense doc; IdCard cannot issue BusinessLicenseVerified")]
    public async Task T13_BusinessLicenseVerified_RequiresCorrectDocType()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);

        scope.Context.CustomerIdentityDocuments.AddRange(
            NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardFront, "vault/f.enc", "sha-f"),
            NewVerifiedDoc(CustomerA, IdentityDocumentType.IdCardBack, "vault/b.enc", "sha-b"));
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);

        await FluentActions.Invoking(() => service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();

        var gpkd = NewVerifiedDoc(CustomerA, IdentityDocumentType.BusinessLicense, "vault/gpkd.enc", "sha-g");
        scope.Context.CustomerIdentityDocuments.Add(gpkd);
        await scope.Context.SaveChangesAsync();

        var credId = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None);
        credId.Should().NotBe(Guid.Empty);
    }

    [Fact(DisplayName = "T14: Issuing same customer/type/issuer twice is idempotent -> single active credential, single Issued event")]
    public async Task T14_Issue_Idempotent_NoDuplicateEvents()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);

        scope.Context.CustomerIdentityDocuments.Add(
            NewVerifiedDoc(CustomerA, IdentityDocumentType.BusinessLicense, "vault/gpkd.enc", "sha-g"));
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);

        var id1 = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, "idem-1", CancellationToken.None);
        var id2 = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, "idem-2", CancellationToken.None);

        id2.Should().Be(id1);
        (await scope.Context.CustomerCredentials.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        (await scope.Context.CustomerCredentialEvents.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact(DisplayName = "T15: Revoke credential -> Revoked + append-only event; revoking again throws InvalidOperationException")]
    public async Task T15_RevokeCredential_AppendOnlyEventAndTerminal()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);
        scope.Context.CustomerIdentityDocuments.Add(
            NewVerifiedDoc(CustomerA, IdentityDocumentType.BusinessLicense, "vault/gpkd.enc", "sha-g"));
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);
        var credId = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None);

        await service.RevokeCredentialAsync(credId, AdminId, "fraud_detected", CancellationToken.None);

        var cred = await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync(c => c.Id == credId);
        cred.Status.Should().Be(CustomerCredentialStatus.Revoked);

        var events = await scope.Context.CustomerCredentialEvents.IgnoreQueryFilters()
            .Where(e => e.CredentialId == credId).OrderBy(e => e.CreatedAt).ToListAsync();
        events.Select(e => e.EventType).Should().ContainInOrder(CredentialEventType.Issued, CredentialEventType.Revoked);

        await FluentActions.Invoking(() => service.RevokeCredentialAsync(credId, AdminId, "again", CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T16: HTX reconcile issues HtxMemberActive for Active member at Active HTX issuer; isolated per tenant")]
    public async Task T16_HtxReconcile_IssuesForActiveMemberAndIsolatesTenants()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var issuerA = await SeedActiveHtxWithIssuerAsync(scope, HtxTenantA, "HTX A");
        var tB = TenantEntity.CreateCompany(new TenantId(HtxTenantB), "HTX B No Issuer");
        tB.MarkAsHtx();
        scope.Context.Tenants.Add(tB);

        var memberA = Member.CreateActive(new TenantId(HtxTenantA), "MEM-A-001", MembershipType.OfficialMember, memberCustomerId: CustomerA);
        var memberB = Member.CreateActive(new TenantId(HtxTenantB), "MEM-B-001", MembershipType.OfficialMember, memberCustomerId: CustomerB);
        scope.Context.Members.AddRange(memberA, memberB);
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);
        var processed = await service.ReconcileHtxMemberCredentialsAsync(100, CancellationToken.None);
        processed.Should().BeGreaterOrEqualTo(1);

        var credsA = await service.ListForCustomerAsync(CustomerA, CancellationToken.None);
        credsA.Should().ContainSingle(c =>
            c.CredentialType == CustomerCredentialType.HtxMemberActive
            && c.IssuerId == issuerA
            && c.Status == CustomerCredentialStatus.Active);

        // Customer B is in HTX B which has no active issuer -> no credential
        var credsB = await service.ListForCustomerAsync(CustomerB, CancellationToken.None);
        credsB.Should().BeEmpty();
    }

    [Fact(DisplayName = "T17: HTX reconcile is idempotent on re-run; business-tenant member creates no customer credential")]
    public async Task T17_HtxReconcile_IdempotentAndSkipsBusinessMembers()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActiveHtxWithIssuerAsync(scope, HtxTenantA, "HTX A");
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(BusinessMemberTenant), "HKD Member"));

        var indivMember = Member.CreateActive(new TenantId(HtxTenantA), "MEM-A-001", MembershipType.OfficialMember, memberCustomerId: CustomerA);
        var bizMember = Member.CreateActive(new TenantId(HtxTenantA), "MEM-A-002", MembershipType.LinkedCapitalMember, memberTenantId: new TenantId(BusinessMemberTenant));
        scope.Context.Members.AddRange(indivMember, bizMember);
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);

        var run1 = await service.ReconcileHtxMemberCredentialsAsync(100, CancellationToken.None);
        var run2 = await service.ReconcileHtxMemberCredentialsAsync(100, CancellationToken.None);

        run1.Should().Be(1);
        run2.Should().Be(0);
        (await scope.Context.CustomerCredentials.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact(DisplayName = "T18: Member Suspended/Resigned/Terminated -> reconcile revokes credential; member reactivation issues NEW row instead of resurrecting revoked row")]
    public async Task T18_HtxReconcile_RevokesOnInactiveMemberAndNeverResurrects()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActiveHtxWithIssuerAsync(scope, HtxTenantA, "HTX A");

        var member = Member.CreateActive(new TenantId(HtxTenantA), "MEM-A-001", MembershipType.OfficialMember, memberCustomerId: CustomerA);
        scope.Context.Members.Add(member);
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);
        await service.ReconcileHtxMemberCredentialsAsync(100, CancellationToken.None);

        var originalCred = await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync();
        originalCred.Status.Should().Be(CustomerCredentialStatus.Active);

        // Suspend member -> reconcile revokes credential with reason member_not_active
        member.Suspend("dues overdue");
        await scope.Context.SaveChangesAsync();

        await service.ReconcileHtxMemberCredentialsAsync(100, CancellationToken.None);
        var afterSuspend = await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync(c => c.Id == originalCred.Id);
        afterSuspend.Status.Should().Be(CustomerCredentialStatus.Revoked);

        var revokeEvt = await scope.Context.CustomerCredentialEvents.IgnoreQueryFilters()
            .SingleAsync(e => e.CredentialId == originalCred.Id && e.EventType == CredentialEventType.Revoked);
        revokeEvt.Reason.Should().Be("member_not_active");

        // Reactivate member -> old credential stays Revoked (never resurrected), a NEW credential is issued
        member.Reactivate();
        await scope.Context.SaveChangesAsync();

        await service.ReconcileHtxMemberCredentialsAsync(100, CancellationToken.None);
        var allCreds = await scope.Context.CustomerCredentials.IgnoreQueryFilters().ToListAsync();
        allCreds.Should().HaveCount(2);
        allCreds.Single(c => c.Id == originalCred.Id).Status.Should().Be(CustomerCredentialStatus.Revoked);
        allCreds.Single(c => c.Id != originalCred.Id).Status.Should().Be(CustomerCredentialStatus.Active);
    }

    [Fact(DisplayName = "T19: Evidence reconcile revokes credential (OQ-5 terminal) when doc superseded/deleted; replacement verified issues NEW credential, never resurrects old")]
    public async Task T19_EvidenceReconcile_OQ5TerminalRevokeAndNewIssue()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedActivePlatformIssuerAsync(scope);

        var doc1 = NewVerifiedDoc(CustomerA, IdentityDocumentType.BusinessLicense, "vault/g1.enc", "sha-g1");
        scope.Context.CustomerIdentityDocuments.Add(doc1);
        await scope.Context.SaveChangesAsync();

        var service = new CustomerCredentialService(scope.Context, NullLogger<CustomerCredentialService>.Instance);
        var cred1Id = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None);

        // Supersede doc1
        doc1.MarkSuperseded();
        await scope.Context.SaveChangesAsync();

        var changes = await service.ReconcileEvidenceCredentialsAsync(100, CancellationToken.None);
        changes.Should().Be(1);

        var cred1 = await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync(c => c.Id == cred1Id);
        cred1.Status.Should().Be(CustomerCredentialStatus.Revoked);

        var revokeEvt = await scope.Context.CustomerCredentialEvents.IgnoreQueryFilters()
            .SingleAsync(e => e.CredentialId == cred1Id && e.EventType == CredentialEventType.Revoked);
        revokeEvt.Reason.Should().Be("evidence_invalid");

        // Add replacement verified doc -> reconcile does NOT resurrect cred1
        var doc2 = NewVerifiedDoc(CustomerA, IdentityDocumentType.BusinessLicense, "vault/g2.enc", "sha-g2");
        scope.Context.CustomerIdentityDocuments.Add(doc2);
        await scope.Context.SaveChangesAsync();

        await service.ReconcileEvidenceCredentialsAsync(100, CancellationToken.None);
        (await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync(c => c.Id == cred1Id))
            .Status.Should().Be(CustomerCredentialStatus.Revoked);

        // Normal issue creates a NEW credential row
        var cred2Id = await service.IssuePlatformCredentialAsync(
            CustomerA, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None);
        cred2Id.Should().NotBe(cred1Id);
        (await scope.Context.CustomerCredentials.IgnoreQueryFilters().SingleAsync(c => c.Id == cred2Id))
            .Status.Should().Be(CustomerCredentialStatus.Active);
    }
}
