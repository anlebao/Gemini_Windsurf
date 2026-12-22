using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Credentials;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Services.PartnerNetworks;
using VanAn.CoreHub.Services.Registrations;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.PartnerNetworks;

/// <summary>
/// PR5B TDD T20–T27 — PartnerOnboardingCompletionService tests on SQLite in-memory.
/// </summary>
public class PartnerOnboardingCompletionServiceTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");

    private sealed class TestFixture : IDisposable
    {
        public TestContextScope Scope { get; }
        public HtxProfileService HtxProfileService { get; }
        public CredentialIssuerService IssuerService { get; }
        public PartnerNetworkService NetworkService { get; }
        public PartnerOnboardingCompletionService CompletionService { get; }

        public TestFixture()
        {
            Scope = VanAnDbContextTestFactory.Create();
            HtxProfileService = new HtxProfileService(Scope.Context, NullLogger<HtxProfileService>.Instance);
            IssuerService = new CredentialIssuerService(Scope.Context, NullLogger<CredentialIssuerService>.Instance);
            NetworkService = new PartnerNetworkService(Scope.Context, NullLogger<PartnerNetworkService>.Instance);
            CompletionService = new PartnerOnboardingCompletionService(
                Scope.Context,
                HtxProfileService,
                IssuerService,
                NetworkService,
                NullLogger<PartnerOnboardingCompletionService>.Instance);
        }

        public async Task<Guid> SeedTenantAsync(string name)
        {
            var id = Guid.NewGuid();
            var t = TenantEntity.CreateCompany(new TenantId(id), name);
            Scope.Context.Tenants.Add(t);
            await Scope.Context.SaveChangesAsync();
            return id;
        }

        public async Task<Guid> SeedActiveNetworkAsync(string code)
        {
            var id = await NetworkService.CreateNetworkAsync(
                new CreatePartnerNetworkRequest(code, $"Network {code}", "mekong-west", "Tây Nam Bộ"),
                AdminId, CancellationToken.None);
            await NetworkService.ActivateNetworkAsync(id, ReviewerId, CancellationToken.None);
            return id;
        }

        public void Dispose() => Scope.Dispose();
    }

    [Fact(DisplayName = "T20: Registration not Onboarded or missing OnboardedTenantId -> InvalidOperationException (409), no side effects")]
    public async Task T20_RegistrationNotOnboarded_ThrowsConflictNoSideEffects()
    {
        using var fx = new TestFixture();
        var reg = TenantRegistration.Create("HTX Mới", "An", "0901111111", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        Func<Task> act = () => fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "T21: CooperativeHtx missing charter/terms when no profile -> ArgumentException (400), tenant type not mutated")]
    public async Task T21_CooperativeHtx_MissingCharterOrTerms_ThrowsBadRequestNoMutation()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("HTX Thiếu Điều Lệ");
        var reg = TenantRegistration.Create("HTX Thiếu Điều Lệ", "An", "0901111111", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        Func<Task> act = () => fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest(null, "v1", null), AdminId, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        var tenant = await fx.Scope.Context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(t => t.Id == new TenantId(tenantId));
        tenant.Type.Should().NotBe(TenantType.HTX);
        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "T22: CooperativeHtx happy path -> HtxProfile via service, Type=HTX+TT71, issuer PendingReview (no auto Active)")]
    public async Task T22_CooperativeHtx_HappyPath_IssuerPendingReviewNotActive()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("HTX An Giang");
        var reg = TenantRegistration.Create("HTX An Giang", "An", "0901111111", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx, regionCode: "mekong-west");
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var result = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("2026.1", "2026.1", null), AdminId, CancellationToken.None);

        result.HtxProfileReady.Should().BeTrue();
        result.TenantTypeReady.Should().BeTrue();
        result.CredentialIssuerPendingOrActive.Should().BeTrue();
        result.CredentialIssuerId.Should().NotBeNull();
        result.Warnings.Should().BeEmpty();

        var tenant = await fx.Scope.Context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(t => t.Id == new TenantId(tenantId));
        tenant.Type.Should().Be(TenantType.HTX);
        tenant.AccountingStandard.Should().Be(AccountingStandard.TT71_2024);

        var issuer = await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(i => i.Id == result.CredentialIssuerId!.Value);
        issuer.Status.Should().Be(CredentialIssuerStatus.PendingReview);
        issuer.IssuerType.Should().Be(CredentialIssuerType.Htx);
        issuer.TenantIdValue.Should().Be(tenantId);
    }

    [Fact(DisplayName = "T23: Completion retry twice is idempotent — no duplicate HtxProfile, issuer, or membership")]
    public async Task T23_CompletionRetry_IdempotentNoDuplicates()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("HTX Retry");
        var netId = await fx.SeedActiveNetworkAsync("htx-ag");
        var reg = TenantRegistration.Create("HTX Retry", "An", "0901111111", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx, desiredNetworkCode: "htx-ag");
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var r1 = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);
        var r2 = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);

        r2.CredentialIssuerId.Should().Be(r1.CredentialIssuerId);
        r2.NetworkId.Should().Be(netId);
        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        (await fx.Scope.Context.PartnerNetworkTenants.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact(DisplayName = "T24: Existing Suspended/Revoked issuer -> completion returns warning and does not reactivate")]
    public async Task T24_SuspendedOrRevokedIssuer_ReturnsWarningNoReactivate()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("HTX Revoked");
        await fx.HtxProfileService.GetOrCreateAsync(tenantId, "v1", "v1", CancellationToken.None);
        var issuerId = await fx.IssuerService.CreateAsync(
            new CreateCredentialIssuerRequest(CredentialIssuerType.Htx, tenantId, "HTX Revoked", null),
            AdminId, CancellationToken.None);
        await fx.IssuerService.RevokeAsync(issuerId, AdminId, "revoked for audit", CancellationToken.None);

        var reg = TenantRegistration.Create("HTX Revoked", "An", "0901111111", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var result = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest(null, null, null), AdminId, CancellationToken.None);

        result.CredentialIssuerPendingOrActive.Should().BeFalse();
        result.Warnings.Should().Contain(w => w.Contains("Suspended", StringComparison.OrdinalIgnoreCase)
            || w.Contains("Revoked", StringComparison.OrdinalIgnoreCase));

        var issuer = await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(i => i.Id == issuerId);
        issuer.Status.Should().Be(CredentialIssuerStatus.Revoked);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact(DisplayName = "T25: Valid Active network creates PendingApproval membership with Hub/Member role; invalid network warns without failing HTX setup")]
    public async Task T25_DesiredNetwork_ValidPendingAndInvalidWarnsWithoutFailingHtx()
    {
        using var fx = new TestFixture();
        var htxTenantId = await fx.SeedTenantAsync("HTX Hub");
        var netId = await fx.SeedActiveNetworkAsync("htx-ag");

        var regValid = TenantRegistration.Create("HTX Hub", "An", "0901111111", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx, desiredNetworkCode: "htx-ag");
        regValid.MarkOnboarded(AdminId, htxTenantId);
        fx.Scope.Context.TenantRegistrations.Add(regValid);
        await fx.Scope.Context.SaveChangesAsync();

        var resValid = await fx.CompletionService.CompleteAsync(
            regValid.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);
        resValid.NetworkMembershipPendingOrActive.Should().BeTrue();
        resValid.NetworkId.Should().Be(netId);

        var membership = await fx.Scope.Context.PartnerNetworkTenants.IgnoreQueryFilters()
            .FirstAsync(m => m.NetworkId == netId && m.TenantIdValue == htxTenantId);
        membership.Role.Should().Be(PartnerNetworkTenantRole.Hub);
        membership.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);

        // Invalid network -> warning, HTX issuer still created
        var htxTenant2 = await fx.SeedTenantAsync("HTX NoNet");
        var regInvalidNet = TenantRegistration.Create("HTX NoNet", "Bình", "0902222222", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx, desiredNetworkCode: "missing-net");
        regInvalidNet.MarkOnboarded(AdminId, htxTenant2);
        fx.Scope.Context.TenantRegistrations.Add(regInvalidNet);
        await fx.Scope.Context.SaveChangesAsync();

        var resInvalid = await fx.CompletionService.CompleteAsync(
            regInvalidNet.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);
        resInvalid.HtxProfileReady.Should().BeTrue();
        resInvalid.CredentialIssuerPendingOrActive.Should().BeTrue();
        resInvalid.NetworkMembershipPendingOrActive.Should().BeFalse();
        resInvalid.Warnings.Should().NotBeEmpty();
    }

    [Fact(DisplayName = "T26: NetworkPartner creates Member membership only — no HtxProfile and no CredentialIssuer")]
    public async Task T26_NetworkPartner_MemberMembershipOnly_NoHtxProfileOrIssuer()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("Partner Cafe");
        var netId = await fx.SeedActiveNetworkAsync("htx-ag");

        var reg = TenantRegistration.Create("Partner Cafe", "Cường", "0903333333", "direct", true,
            partnerType: RegistrationPartnerType.NetworkPartner, desiredNetworkCode: "htx-ag");
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var result = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest(null, null, null), AdminId, CancellationToken.None);

        result.HtxProfileReady.Should().BeFalse();
        result.CredentialIssuerPendingOrActive.Should().BeFalse();
        result.NetworkMembershipPendingOrActive.Should().BeTrue();
        result.NetworkId.Should().Be(netId);

        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        var m = await fx.Scope.Context.PartnerNetworkTenants.IgnoreQueryFilters()
            .SingleAsync(x => x.NetworkId == netId && x.TenantIdValue == tenantId);
        m.Role.Should().Be(PartnerNetworkTenantRole.Member);
        m.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);
    }

    [Fact(DisplayName = "T27: StandardMerchant omitting partner fields -> no-op success and legacy registration flow intact")]
    public async Task T27_StandardMerchant_NoOpSuccess_LegacyFlowIntact()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("Tiệm Phở Cũ");
        var reg = TenantRegistration.Create("Tiệm Phở Cũ", "Dũng", "0904444444", "direct", true);
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var result = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest(null, null, null), AdminId, CancellationToken.None);

        result.HtxProfileReady.Should().BeFalse();
        result.CredentialIssuerPendingOrActive.Should().BeFalse();
        result.NetworkMembershipPendingOrActive.Should().BeFalse();
        result.Warnings.Should().BeEmpty();
        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await fx.Scope.Context.PartnerNetworkTenants.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "B2: Pending CooperativeHtx tenant is rejected before writing HtxProfile or TT71 classification")]
    public async Task B2_PendingCooperativeHtx_RejectedBeforeHtxProfileWrite()
    {
        using var fx = new TestFixture();
        var tenantId = Guid.NewGuid();
        var pendingTenant = TenantEntity.CreateUnverified(
            new TenantId(tenantId),
            "HTX Pending Test",
            null,
            "htx-pending-test",
            BusinessType.Company);
        fx.Scope.Context.Tenants.Add(pendingTenant);

        var reg = TenantRegistration.Create("HTX Pending Test", "An", "0905555555", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        Func<Task> act = () => fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("2026.1", "2026.1", null), AdminId, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();

        // Zero partial side effects: no HtxProfile, no TT71/HTX mutation, no CredentialIssuer
        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        var reloaded = await fx.Scope.Context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(t => t.Id == new TenantId(tenantId));
        reloaded.Type.Should().NotBe(TenantType.HTX);
        reloaded.AccountingStandard.Should().NotBe(AccountingStandard.TT71_2024);
    }

    [Fact(DisplayName = "B4: CooperativeHtx with >120-char tenant name derives safe <=120-char issuer DisplayName and preserves full LegalName")]
    public async Task B4_LongTenantName_DerivesSafeIssuerDisplayNameAndPreservesLegalName()
    {
        using var fx = new TestFixture();
        var longName = "Hợp tác xã Nông nghiệp Công nghệ cao Sản xuất Lúa gạo Hữu cơ Xuất khẩu Đồng bằng Sông Cửu Long Tỉnh An Giang Chi nhánh Liên xã 135 ký tự";
        longName.Length.Should().BeGreaterThan(120).And.BeLessThanOrEqualTo(200);

        var tenantId = await fx.SeedTenantAsync(longName);
        var reg = TenantRegistration.Create(longName, "An", "0906666666", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var result = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("2026.1", "2026.1", null), AdminId, CancellationToken.None);

        result.HtxProfileReady.Should().BeTrue();
        result.CredentialIssuerPendingOrActive.Should().BeTrue();
        result.CredentialIssuerId.Should().NotBeNull();

        var issuer = await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(i => i.Id == result.CredentialIssuerId!.Value);
        issuer.DisplayName.Length.Should().BeInRange(3, 120);
        issuer.LegalName.Should().Be(longName);

        var tenant = await fx.Scope.Context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(t => t.Id == new TenantId(tenantId));
        tenant.Name.Should().Be(longName);
    }

    [Fact(DisplayName = "B5: Malformed NetworkCodeOverride throws ArgumentException before any HTX profile or issuer write")]
    public async Task B5_MalformedNetworkOverride_ThrowsArgumentExceptionWithNoPartialWrites()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("HTX Bad Override");
        var reg = TenantRegistration.Create("HTX Bad Override", "An", "0907777777", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        Func<Task> act = () => fx.CompletionService.CompleteAsync(
            reg.Id,
            new CompletePartnerOnboardingRequest("2026.1", "2026.1", "htx_an_giang", CreateNetworkMembership: true),
            AdminId,
            CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();

        // Zero partial side effects: no HtxProfile, no TT71/HTX classification, no CredentialIssuer
        (await fx.Scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await fx.Scope.Context.CredentialIssuers.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        var tenant = await fx.Scope.Context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(t => t.Id == new TenantId(tenantId));
        tenant.Type.Should().NotBe(TenantType.HTX);
        tenant.AccountingStandard.Should().NotBe(AccountingStandard.TT71_2024);
    }

    [Fact(DisplayName = "R2: Cooperative already in network as Member (wrong role) -> warning + not ready, role unchanged")]
    public async Task R2_ExistingMembershipWithConflictingRole_FlagsWarningNotReady()
    {
        using var fx = new TestFixture();
        var tenantId = await fx.SeedTenantAsync("HTX Wrong Role");
        var netId = await fx.SeedActiveNetworkAsync("htx-ag");

        // HTX tenant joined as Member (wrong — cooperatives require Hub)
        var addResult = await fx.NetworkService.AddTenantAsync(netId, tenantId, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        addResult.Role.Should().Be(PartnerNetworkTenantRole.Member);

        var reg = TenantRegistration.Create("HTX Wrong Role", "An", "0909999999", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx, desiredNetworkCode: "htx-ag");
        reg.MarkOnboarded(AdminId, tenantId);
        fx.Scope.Context.TenantRegistrations.Add(reg);
        await fx.Scope.Context.SaveChangesAsync();

        var result = await fx.CompletionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);

        result.NetworkMembershipPendingOrActive.Should().BeFalse();
        result.Warnings.Should().Contain(w => w.Contains("Member") && w.Contains("Hub"));

        // Role is never silently mutated — manual SystemAdmin decision
        var membership = await fx.Scope.Context.PartnerNetworkTenants.IgnoreQueryFilters()
            .FirstAsync(m => m.NetworkId == netId && m.TenantIdValue == tenantId);
        membership.Role.Should().Be(PartnerNetworkTenantRole.Member);
    }

    private sealed class RecordingNatsPublisher : VanAn.CoreHub.Infrastructure.Messaging.INatsEventPublisher
    {
        public List<string> Subjects { get; } = new();
        public bool IsConnected => true;
        public void Dispose() { }

        public Task PublishAsync(string subject, byte[] payload,
            IReadOnlyDictionary<string, string>? headers,
            CancellationToken cancellationToken = default)
        {
            lock (Subjects) Subjects.Add(subject);
            return Task.CompletedTask;
        }
    }

    [Fact(DisplayName = "R1: tenant.type.changed is NOT published inside the transaction and IS published once after commit")]
    public async Task R1_TenantTypeChanged_PublishedOnlyAfterCommit()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var publisher = new RecordingNatsPublisher();
        var htxService = new HtxProfileService(scope.Context, NullLogger<HtxProfileService>.Instance, publisher);
        var issuerService = new CredentialIssuerService(scope.Context, NullLogger<CredentialIssuerService>.Instance);
        var networkService = new PartnerNetworkService(scope.Context, NullLogger<PartnerNetworkService>.Instance);
        var completionService = new PartnerOnboardingCompletionService(
            scope.Context, htxService, issuerService, networkService,
            NullLogger<PartnerOnboardingCompletionService>.Instance);

        // Part A: inside an ambient transaction, GetOrCreateAsync must NOT publish (rollback would diverge the mirror)
        var tenantA = Guid.NewGuid();
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantA), "HTX Tx Test"));
        await scope.Context.SaveChangesAsync();

        await using (var tx = await scope.Context.Database.BeginTransactionAsync())
        {
            _ = await htxService.GetOrCreateAsync(tenantA, "v1", "v1", CancellationToken.None);
            publisher.Subjects.Should().BeEmpty("publish before commit would diverge the ShopERP mirror on rollback");
            await tx.RollbackAsync();
        }
        publisher.Subjects.Should().BeEmpty();
        (await scope.Context.HtxProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);

        // Part B: full completion publishes exactly once AFTER the transaction commits
        var tenantId = Guid.NewGuid();
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantId), "HTX Publish Test"));
        var reg = TenantRegistration.Create("HTX Publish Test", "An", "0901010101", "direct", true,
            partnerType: RegistrationPartnerType.CooperativeHtx);
        reg.MarkOnboarded(AdminId, tenantId);
        scope.Context.TenantRegistrations.Add(reg);
        await scope.Context.SaveChangesAsync();

        var result = await completionService.CompleteAsync(
            reg.Id, new CompletePartnerOnboardingRequest("v1", "v1", null), AdminId, CancellationToken.None);

        result.HtxProfileReady.Should().BeTrue();
        publisher.Subjects.Should().ContainSingle(s => s == "vanan.cloud.tenant.type.changed");
    }
}
