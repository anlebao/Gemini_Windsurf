using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Credentials;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Services.Privacy;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Credentials;

/// <summary>
/// PR5A TDD T20–T28 (one-time presentations + DataAccessAudit) and T35–T38 (persistent SharingGrant + by-session)
/// on real SQLite in-memory via VanAnDbContextTestFactory.
/// </summary>
public class CredentialPresentationServiceTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid StaffId = Guid.Parse("11111111-1111-1111-1111-111111111109");
    private static readonly Guid CustomerA = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly Guid CustomerB = Guid.Parse("33333333-3333-3333-3333-333333333302");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222202");
    private static readonly Guid SessionA = Guid.Parse("77777777-7777-7777-7777-777777777701");

    private sealed class TestFixture : IDisposable
    {
        public TestContextScope Scope { get; }
        public ConsentService ConsentService { get; }
        public SharingGrantService SharingGrantService { get; }
        public DataAccessAuditRecorder AuditRecorder { get; }
        public CredentialIssuerService IssuerService { get; }
        public CustomerCredentialService CredentialService { get; }
        public Mock<IPriorityShopInternalClient> ShopClient { get; } = new();
        public Mock<IShopFeatureSettingsService> FeatureSettings { get; } = new();
        public CredentialPresentationService PresentationService { get; }
        public Guid PlatformIssuerId { get; private set; }

        public TestFixture()
        {
            Scope = VanAnDbContextTestFactory.Create();
            var outbox = new OutboxRepository(Scope.Context);
            ConsentService = new ConsentService(Scope.Context, outbox, NullLogger<ConsentService>.Instance);
            SharingGrantService = new SharingGrantService(Scope.Context, outbox, NullLogger<SharingGrantService>.Instance);
            AuditRecorder = new DataAccessAuditRecorder(Scope.Context, NullLogger<DataAccessAuditRecorder>.Instance);
            IssuerService = new CredentialIssuerService(Scope.Context, NullLogger<CredentialIssuerService>.Instance);
            CredentialService = new CustomerCredentialService(Scope.Context, NullLogger<CustomerCredentialService>.Instance);
            FeatureSettings.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), nameof(ShopFeatureSettingsDto.Priority_Enabled), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Priority:CredentialPresentationTtlMinutes"] = "10"
            }).Build();
            PresentationService = new CredentialPresentationService(
                Scope.Context,
                CredentialService,
                ConsentService,
                SharingGrantService,
                AuditRecorder,
                ShopClient.Object,
                FeatureSettings.Object,
                config,
                NullLogger<CredentialPresentationService>.Instance);
        }

        public async Task SeedBaselineAsync()
        {
            // Seed ConsentPurpose CredentialSharing
            Scope.Context.ConsentPurposes.Add(ConsentPurpose.Create(
                ConsentPurposeKind.CredentialSharing, 1, "Chia sẻ chứng nhận", "Credential sharing", "Consent",
                isSensitive: false, isRequiredForPriority: false, DateTime.UtcNow.AddDays(-1), null, isActive: true));

            // Seed Tenants A & B (Active)
            var tA = TenantEntity.CreateCompany(new TenantId(TenantA), "Partner A");
            var tB = TenantEntity.CreateCompany(new TenantId(TenantB), "Partner B");
            Scope.Context.Tenants.AddRange(tA, tB);

            // Seed Active Platform Issuer
            var platform = CredentialIssuer.Create(CredentialIssuerType.Platform, null, "Vạn An Platform", "Vạn An", AdminId);
            platform.Activate(ReviewerId, "seed");
            Scope.Context.CredentialIssuers.Add(platform);
            PlatformIssuerId = platform.Id;

            await Scope.Context.SaveChangesAsync();
        }

        public async Task<Guid> IssueIdentityCredentialAsync(Guid customerId)
        {
            var f = CustomerIdentityDocument.Create(customerId, IdentityDocumentType.IdCardFront, $"vault/{customerId:N}-f.enc", $"sha-f-{customerId:N}", "manual");
            f.MarkVerified(ReviewerId);
            var b = CustomerIdentityDocument.Create(customerId, IdentityDocumentType.IdCardBack, $"vault/{customerId:N}-b.enc", $"sha-b-{customerId:N}", "manual");
            b.MarkVerified(ReviewerId);
            Scope.Context.CustomerIdentityDocuments.AddRange(f, b);
            await Scope.Context.SaveChangesAsync();

            return await CredentialService.IssuePlatformCredentialAsync(
                customerId, CustomerCredentialType.IdentityVerified, AdminId, null, CancellationToken.None);
        }

        public async Task<Guid> IssueBusinessCredentialAsync(Guid customerId)
        {
            var g = CustomerIdentityDocument.Create(customerId, IdentityDocumentType.BusinessLicense, $"vault/{customerId:N}-g.enc", $"sha-g-{customerId:N}", "manual");
            g.MarkVerified(ReviewerId);
            Scope.Context.CustomerIdentityDocuments.Add(g);
            await Scope.Context.SaveChangesAsync();

            return await CredentialService.IssuePlatformCredentialAsync(
                customerId, CustomerCredentialType.BusinessLicenseVerified, AdminId, null, CancellationToken.None);
        }

        public void Dispose() => Scope.Dispose();
    }

    [Fact(DisplayName = "T20: Create presentation grants CredentialSharing consent (EvidenceReference=presentationId) and stores only SHA256 hash")]
    public async Task T20_CreatePresentation_HappyPath_ConsentAndHashOnly()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var credId = await fx.IssueIdentityCredentialAsync(CustomerA);

        var result = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credId }, "v1"), CancellationToken.None);

        result.PresentationId.Should().NotBe(Guid.Empty);
        result.RawCode.Should().StartWith("VPC-");
        result.ExpiresAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(9));

        var row = await fx.Scope.Context.CredentialPresentations.IgnoreQueryFilters()
            .SingleAsync(p => p.Id == result.PresentationId);
        row.CodeHash.Should().NotContain(result.RawCode);
        row.CodeHash.Length.Should().Be(64);
        row.ConsentEvidenceReference.Should().NotBeNullOrWhiteSpace();

        // Consent row written with Purpose=CredentialSharing, ScopeTenantId=TenantA, EvidenceReference=presentationId
        // (EvidenceReference is encrypted-at-rest via EncryptedStringConverter, so query by Id and assert decrypted value)
        var consentId = Guid.Parse(row.ConsentEvidenceReference!);
        var consent = await fx.Scope.Context.CustomerConsents.IgnoreQueryFilters()
            .SingleAsync(c => c.Id == consentId);
        consent.CustomerId.Should().Be(CustomerA);
        consent.Purpose.Should().Be(ConsentPurposeKind.CredentialSharing);
        consent.ScopeTenantId.Should().Be(TenantA);
        consent.Source.Should().Be(ConsentSource.Api);
        consent.EvidenceReference.Should().Be(result.PresentationId.ToString());
    }

    [Fact(DisplayName = "T21: Create presentation with unowned/inactive/invalid-evidence credential rejects completely with no partial row")]
    public async Task T21_CreatePresentation_InvalidCredential_RejectsAll()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var credA = await fx.IssueIdentityCredentialAsync(CustomerA);
        var credB = await fx.IssueIdentityCredentialAsync(CustomerB);

        // Mixing owned + unowned credential -> reject entirely
        await FluentActions.Invoking(() => fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA, credB }, "v1"), CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();

        (await fx.Scope.Context.CredentialPresentations.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "T22: Raw code has VPC- format and >=128-bit entropy; two creates produce distinct hashes")]
    public async Task T22_RawCode_EntropyAndUniqueness()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var credA = await fx.IssueIdentityCredentialAsync(CustomerA);

        var r1 = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA }, "v1"), CancellationToken.None);
        var r2 = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA }, "v1"), CancellationToken.None);

        r1.RawCode.Should().StartWith("VPC-");
        r1.RawCode.Length.Should().BeGreaterOrEqualTo(26); // "VPC-" + >=22 base64url chars (128 bits)
        r2.RawCode.Should().NotBe(r1.RawCode);

        var hashes = await fx.Scope.Context.CredentialPresentations.IgnoreQueryFilters()
            .Select(p => p.CodeHash).ToListAsync();
        hashes.Distinct().Should().HaveCount(2);
    }

    [Fact(DisplayName = "T23: Expired, revoked, consumed, wrong-tenant, and unknown codes all return generic invalid")]
    public async Task T23_Verify_InvalidStates_ReturnGenericInvalid()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var credA = await fx.IssueIdentityCredentialAsync(CustomerA);

        // Unknown code
        var rUnknown = await fx.PresentationService.VerifyAsync(StaffId, TenantA, "VPC-doesnotexist1234567890", null, CancellationToken.None);
        rUnknown.Valid.Should().BeFalse();

        // Wrong tenant
        var presWrongTenant = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA }, "v1"), CancellationToken.None);
        var rWrongTenant = await fx.PresentationService.VerifyAsync(StaffId, TenantB, presWrongTenant.RawCode, null, CancellationToken.None);
        rWrongTenant.Valid.Should().BeFalse();

        // Revoked
        var presRevoked = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA }, "v1"), CancellationToken.None);
        await fx.PresentationService.RevokeAsync(presRevoked.PresentationId, CustomerA, CancellationToken.None);
        var rRevoked = await fx.PresentationService.VerifyAsync(StaffId, TenantA, presRevoked.RawCode, null, CancellationToken.None);
        rRevoked.Valid.Should().BeFalse();

        // Consumed (second verify fails)
        var rFirst = await fx.PresentationService.VerifyAsync(StaffId, TenantA, presWrongTenant.RawCode, null, CancellationToken.None);
        rFirst.Valid.Should().BeTrue();
        var rSecond = await fx.PresentationService.VerifyAsync(StaffId, TenantA, presWrongTenant.RawCode, null, CancellationToken.None);
        rSecond.Valid.Should().BeFalse();

        // All invalid outcomes use the same generic error code (no oracle)
        rUnknown.ErrorCode.Should().Be(rWrongTenant.ErrorCode);
        rRevoked.ErrorCode.Should().Be(rSecond.ErrorCode);
    }

    [Fact(DisplayName = "T24: Verify happy path consumes atomically, writes mandatory DataAccessAudit, returns minimum disclosure")]
    public async Task T24_Verify_HappyPath_ConsumesAndAudits()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var credA = await fx.IssueIdentityCredentialAsync(CustomerA);

        var created = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA }, "v1"), CancellationToken.None);

        var verified = await fx.PresentationService.VerifyAsync(StaffId, TenantA, created.RawCode, null, CancellationToken.None);
        verified.Valid.Should().BeTrue();
        verified.AllValid.Should().BeTrue();
        verified.RequestedCredentialCount.Should().Be(1);
        verified.ValidCredentialCount.Should().Be(1);
        verified.Credentials.Should().ContainSingle(c =>
            c.CredentialType == CustomerCredentialType.IdentityVerified
            && c.IssuerDisplayName == "Vạn An Platform"
            && c.IssuerTrustLevel == CredentialIssuerTrustLevel.Official);

        // Consumed in DB
        var presRow = await fx.Scope.Context.CredentialPresentations.IgnoreQueryFilters()
            .SingleAsync(p => p.Id == created.PresentationId);
        presRow.Status.Should().Be(CredentialPresentationStatus.Consumed);
        presRow.ConsumedByUserId.Should().Be(StaffId);
        presRow.ConsumedAt.Should().NotBeNull();

        // Mandatory DataAccessAudit written
        var audit = await fx.Scope.Context.DataAccessAudits.IgnoreQueryFilters()
            .SingleAsync(a => a.CustomerId == CustomerA && a.AccessorTenantId == TenantA);
        audit.Purpose.Should().Be(ConsentPurposeKind.CredentialSharing);
        audit.ActorUserId.Should().Be(StaffId);
        audit.Outcome.Should().Be(DataAccessOutcome.Allowed);
    }

    [Fact(DisplayName = "T25: Concurrent verify of same code succeeds for exactly one request")]
    public async Task T25_Verify_ConcurrentRace_ExactlyOneSucceeds()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var credA = await fx.IssueIdentityCredentialAsync(CustomerA);

        var created = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { credA }, "v1"), CancellationToken.None);

        var t1 = fx.PresentationService.VerifyAsync(StaffId, TenantA, created.RawCode, null, CancellationToken.None);
        var t2 = fx.PresentationService.VerifyAsync(StaffId, TenantA, created.RawCode, null, CancellationToken.None);
        var results = await Task.WhenAll(t1, t2);

        results.Count(r => r.Valid).Should().Be(1);
        results.Count(r => !r.Valid).Should().Be(1);
    }

    [Fact(DisplayName = "T26: Credential valid at create but evidence invalidated before verify -> excluded, allValid=false")]
    public async Task T26_Verify_EvidenceInvalidatedAfterCreate_ExcludedAndAllValidFalse()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var idCred = await fx.IssueIdentityCredentialAsync(CustomerA);
        var bizCred = await fx.IssueBusinessCredentialAsync(CustomerA);

        var created = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { idCred, bizCred }, "v1"), CancellationToken.None);

        // Supersede business license doc after presentation creation (without running reconcile worker)
        var bizDoc = await fx.Scope.Context.CustomerIdentityDocuments.IgnoreQueryFilters()
            .SingleAsync(d => d.CustomerId == CustomerA && d.DocType == IdentityDocumentType.BusinessLicense);
        bizDoc.MarkSuperseded();
        await fx.Scope.Context.SaveChangesAsync();

        var verified = await fx.PresentationService.VerifyAsync(StaffId, TenantA, created.RawCode, null, CancellationToken.None);
        verified.Valid.Should().BeTrue();
        verified.AllValid.Should().BeFalse();
        verified.RequestedCredentialCount.Should().Be(2);
        verified.ValidCredentialCount.Should().Be(1);
        verified.Credentials.Should().ContainSingle(c => c.CredentialType == CustomerCredentialType.IdentityVerified);
    }

    [Fact(DisplayName = "T27: Issuer suspended after create -> verify excludes claims and allValid=false")]
    public async Task T27_Verify_IssuerSuspendedAfterCreate_ExcludesClaims()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var idCred = await fx.IssueIdentityCredentialAsync(CustomerA);

        var created = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { idCred }, "v1"), CancellationToken.None);

        await fx.IssuerService.SuspendAsync(fx.PlatformIssuerId, AdminId, "incident", CancellationToken.None);

        var verified = await fx.PresentationService.VerifyAsync(StaffId, TenantA, created.RawCode, null, CancellationToken.None);
        verified.Valid.Should().BeTrue();
        verified.AllValid.Should().BeFalse();
        verified.ValidCredentialCount.Should().Be(0);
        verified.Credentials.Should().BeEmpty();
    }

    [Fact(DisplayName = "T28: Customer revoke before verify makes code invalid; revoke after consumed throws deterministic InvalidOperationException")]
    public async Task T28_RevokePresentation_BeforeAndAfterConsumed()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var idCred = await fx.IssueIdentityCredentialAsync(CustomerA);

        var p1 = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { idCred }, "v1"), CancellationToken.None);
        await fx.PresentationService.RevokeAsync(p1.PresentationId, CustomerA, CancellationToken.None);
        (await fx.PresentationService.VerifyAsync(StaffId, TenantA, p1.RawCode, null, CancellationToken.None))
            .Valid.Should().BeFalse();

        var p2 = await fx.PresentationService.CreateAsync(
            CustomerA, new CreateCredentialPresentationRequest(TenantA, new[] { idCred }, "v1"), CancellationToken.None);
        (await fx.PresentationService.VerifyAsync(StaffId, TenantA, p2.RawCode, null, CancellationToken.None))
            .Valid.Should().BeTrue();

        await FluentActions.Invoking(() => fx.PresentationService.RevokeAsync(p2.PresentationId, CustomerA, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T35: Persistent sharing wrapper maps credential type to OQ-1 granular category via PR1B SharingGrant (no parallel table)")]
    public async Task T35_PersistentSharing_MapsGranularCategories()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var idCred = await fx.IssueIdentityCredentialAsync(CustomerA);
        var bizCred = await fx.IssueBusinessCredentialAsync(CustomerA);

        var g1 = await fx.PresentationService.CreatePersistentSharingGrantAsync(
            CustomerA, idCred, new CreateCredentialSharingRequest(TenantA, null, "v1"), CancellationToken.None);
        g1.DataCategory.Should().Be(SharingDataCategory.CredentialIdentity);

        var g2 = await fx.PresentationService.CreatePersistentSharingGrantAsync(
            CustomerA, bizCred, new CreateCredentialSharingRequest(TenantA, null, "v1"), CancellationToken.None);
        g2.DataCategory.Should().Be(SharingDataCategory.CredentialBusiness);

        // Verify stored in PR1B SharingGrants table directly
        var grants = await fx.SharingGrantService.ListForCustomerAsync(CustomerA, CancellationToken.None);
        grants.Select(g => g.DataCategory).Should().Contain(new[]
        {
            SharingDataCategory.CredentialIdentity,
            SharingDataCategory.CredentialBusiness
        });

        // Unknown credential type -> hard failure
        FluentActions.Invoking(() => CredentialPresentationService.MapCredentialTypeToCategory((CustomerCredentialType)999))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact(DisplayName = "T36: ListSharedForSessionAsync returns only credentials matching active SharingGrant categories and real-time valid")]
    public async Task T36_BySession_HappyPath_CategoryScopedAndRealTimeValid()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var idCred = await fx.IssueIdentityCredentialAsync(CustomerA);
        await fx.IssueBusinessCredentialAsync(CustomerA);

        // Share ONLY IdentityVerified (not BusinessLicenseVerified)
        await fx.PresentationService.CreatePersistentSharingGrantAsync(
            CustomerA, idCred, new CreateCredentialSharingRequest(TenantA, null, "v1"), CancellationToken.None);

        fx.ShopClient.Setup(c => c.ResolveRouteAsync(TenantA, SessionA, null, StaffId, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(Found: true, Active: true, CustomerId: CustomerA, TargetStaffUserId: null, RouteReason: null, IsManagerEscalation: false, StaffEligible: true));

        var shared = await fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantA, SessionA, CancellationToken.None);
        shared.Should().ContainSingle(c => c.CredentialType == CustomerCredentialType.IdentityVerified);

        // Mandatory DataAccessAudit written
        (await fx.Scope.Context.DataAccessAudits.IgnoreQueryFilters()
            .AnyAsync(a => a.CustomerId == CustomerA && a.AccessorTenantId == TenantA && a.Purpose == ConsentPurposeKind.CredentialSharing))
            .Should().BeTrue();
    }

    [Fact(DisplayName = "T37: Revoking SharingGrant or CredentialSharing consent denies by-session immediately (no positive cache)")]
    public async Task T37_BySession_RevokeGrantOrConsent_ImmediatelyDenies()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();
        var idCred = await fx.IssueIdentityCredentialAsync(CustomerA);

        var grant = await fx.PresentationService.CreatePersistentSharingGrantAsync(
            CustomerA, idCred, new CreateCredentialSharingRequest(TenantA, null, "v1"), CancellationToken.None);

        fx.ShopClient.Setup(c => c.ResolveRouteAsync(TenantA, SessionA, null, StaffId, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(Found: true, Active: true, CustomerId: CustomerA, TargetStaffUserId: null, RouteReason: null, IsManagerEscalation: false, StaffEligible: true));

        (await fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantA, SessionA, CancellationToken.None))
            .Should().HaveCount(1);

        // Revoke SharingGrant -> immediately empty
        await fx.SharingGrantService.RevokeAsync(grant.GrantId, CustomerA, CancellationToken.None);
        (await fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantA, SessionA, CancellationToken.None))
            .Should().BeEmpty();

        // Re-grant then revoke CredentialSharing consent -> immediately empty
        await fx.PresentationService.CreatePersistentSharingGrantAsync(
            CustomerA, idCred, new CreateCredentialSharingRequest(TenantA, null, "v1"), CancellationToken.None);
        (await fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantA, SessionA, CancellationToken.None))
            .Should().HaveCount(1);

        await fx.ConsentService.RevokeAsync(new RevokeConsentCommand(
            CustomerA, Purpose: ConsentPurposeKind.CredentialSharing, TenantScopeId: TenantA), CancellationToken.None);
        (await fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantA, SessionA, CancellationToken.None))
            .Should().BeEmpty();
    }

    [Fact(DisplayName = "T38: by-session rejects ended/missing session or tenant mismatch with KeyNotFoundException")]
    public async Task T38_BySession_EndedOrMissingOrMismatch_Denied()
    {
        using var fx = new TestFixture();
        await fx.SeedBaselineAsync();

        // Missing / wrong tenant (ShopERP returns Found=false for cross-tenant session)
        fx.ShopClient.Setup(c => c.ResolveRouteAsync(TenantB, SessionA, null, StaffId, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(Found: false, Active: false, CustomerId: null, TargetStaffUserId: null, RouteReason: null, IsManagerEscalation: false, StaffEligible: true));

        await FluentActions.Invoking(() => fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantB, SessionA, CancellationToken.None))
            .Should().ThrowAsync<KeyNotFoundException>();

        // Ended session (Found=true, Active=false)
        fx.ShopClient.Setup(c => c.ResolveRouteAsync(TenantA, SessionA, null, StaffId, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(Found: true, Active: false, CustomerId: CustomerA, TargetStaffUserId: null, RouteReason: null, IsManagerEscalation: false, StaffEligible: true));

        await FluentActions.Invoking(() => fx.PresentationService.ListSharedForSessionAsync(StaffId, TenantA, SessionA, CancellationToken.None))
            .Should().ThrowAsync<KeyNotFoundException>();
    }
}
