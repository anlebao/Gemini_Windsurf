using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.Core.Tests.Helpers;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.CoreHub.Services.Onboarding;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;
using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using SubmissionMode = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.SubmissionMode;
using VerifyResult = VanAn.CoreHub.Services.Onboarding.VerifyResult;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>
/// BR-6 TDD: amendment strategies + prefill + sync tenant sau Issued + post-issuance
/// provision (OnboardUnverified→Verify→LinkTenant) + checklist hậu kiểm + retention.
/// </summary>
public class PostIssuanceTests
{
    private static RegistrationProcedureRegistry NewRegistry()
    {
        var sp = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .AddBusinessRegistrationModule().BuildServiceProvider();
        return sp.GetRequiredService<RegistrationProcedureRegistry>();
    }

    private static BusinessRegistrationCase SeedCase(VanAnDbContext db,
        CaseKind kind, LegalForm form, Guid? linkedTenant = null)
    {
        var c = BusinessRegistrationCase.Create(kind, form, SubmissionMode.Service, linkedTenant);
        db.BusinessRegistrationCases.Add(c);
        return c;
    }

    private static PostIssuanceService NewSvc(VanAnDbContext db,
        ITenantOnboardingService? onboarding = null, INotificationCenterService? notify = null)
        => new(db, NewRegistry(), onboarding, notify,
            NullLogger<PostIssuanceService>.Instance);

    private sealed class FakeOnboarding : ITenantOnboardingService
    {
        public CrawlListingDto? LastListing;
        public VerifyTenantRequest? LastVerify;
        public Guid TenantToReturn = Guid.NewGuid();

        public Task<TenantOnboardingResult> OnboardAsync(OnboardTenantRequest request,
            CancellationToken ct = default) => throw new NotSupportedException();

        public Task<Guid> OnboardUnverifiedAsync(CrawlListingDto listing, CancellationToken ct = default,
            BusinessType businessType = BusinessType.Company, HKDGroup? hkdGroup = null)
        { LastListing = listing; LastBusinessType = businessType; return Task.FromResult(TenantToReturn); }

        public BusinessType LastBusinessType { get; private set; }

        public Task<VerifyResult> VerifyAsync(Guid tenantId, VerifyTenantRequest request,
            CancellationToken ct = default)
        { LastVerify = request; return Task.FromResult(new VerifyResult(tenantId, Guid.NewGuid(), 4, "slug")); }
    }

    private sealed class FakeNotify : INotificationCenterService
    {
        public readonly List<(NotificationCategory Cat, string Title)> Sent = new();
        public Task CreateForOwnerAsync(TenantId tenantId, NotificationCategory category, string title,
            string body, string? actionUrl = null, string? referenceType = null, Guid? referenceId = null,
            TenantNotificationSeverity severity = TenantNotificationSeverity.Info, CancellationToken ct = default)
        { Sent.Add((category, title)); return Task.CompletedTask; }
        public Task<List<TenantNotification>> ListForOwnerAsync(TenantId tenantId,
            NotificationCategory? category = null, bool unreadOnly = false, int take = 100,
            CancellationToken ct = default) => Task.FromResult(new List<TenantNotification>());
        public Task<int> UnreadCountForOwnerAsync(TenantId tenantId, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task MarkOwnerReadAsync(Guid notificationId, TenantId tenantId, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task MarkAllOwnerReadAsync(TenantId tenantId, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task CreateForCustomerAsync(Guid customerId, NotificationCategory category, string title,
            string body, string? actionUrl = null, string? referenceType = null,
            Guid? referenceId = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task<List<PushNotificationDelivery>> ListForCustomerAsync(Guid customerId,
            int take = 100, CancellationToken ct = default)
            => Task.FromResult(new List<PushNotificationDelivery>());
        public Task<int> UnreadCountForCustomerAsync(Guid customerId, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task MarkCustomerReadAsync(Guid notificationId, Guid customerId, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task MarkAllCustomerReadAsync(Guid customerId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    // ── Amendment strategies ───────────────────────────────────────────────

    [Theory]
    [InlineData(LegalForm.TnhhOneMember, "TBDK_QUYETDINH_CSH")]
    [InlineData(LegalForm.TnhhMultiMember, "TBDK_BIENBAN_HDT")]
    [InlineData(LegalForm.JointStock, "TBDK_BIENBAN_DHDCD")]
    [InlineData(LegalForm.HouseholdBusiness, "HKD_GIAYDENNGHI")]
    [InlineData(LegalForm.Cooperative, "TBDK_BIENBAN_HTX")]
    public void Amendment_Resolves_PerForm_WithCorrectMinutes(LegalForm form, string minutesCode)
    {
        var registry = NewRegistry();
        var kase = BusinessRegistrationCase.Create(CaseKind.Amendment, form,
            SubmissionMode.Service, Guid.NewGuid());

        var strategy = registry.ResolveForCase(kase);

        strategy.Should().NotBeNull();
        // DN amend = thông báo thay đổi TBDK; HKD/HTX nộp đơn/biên bản riêng (không dùng TBDK_THAYDOI)
        if (form is not (LegalForm.HouseholdBusiness or LegalForm.Cooperative))
            strategy!.Definition.DossierTemplateCodes.Should().Contain("TBDK_THAYDOI");
        strategy!.Definition.DossierTemplateCodes.Should().Contain(minutesCode);
    }

    [Fact]
    public void Amendment_Validate_RequiresAmendmentTypes()
    {
        var registry = NewRegistry();
        var kase = BusinessRegistrationCase.Create(CaseKind.Amendment,
            LegalForm.TnhhOneMember, SubmissionMode.Service, Guid.NewGuid());
        var strategy = registry.ResolveForCase(kase)!;

        var errors = strategy.ValidateProfile(new CaseProfileData(), Array.Empty<CaseMember>(),
            Array.Empty<CaseDocument>());

        errors.Should().Contain(e => e.Contains("thay đổi") || e.Contains("Amendment"));
    }

    // ── Prefill từ tenant ─────────────────────────────────────────────────

    [Fact]
    public async Task PrefillFromTenant_MapsSettingsIntoProfile()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var tenantId = Guid.NewGuid();
        var tenant = Tenant.CreateCompany(new TenantId(tenantId), "CÔNG TY TNHH ABC",
            new TenantSettings(null, null, "12 Lê Lợi, Huế", taxCode: "0400111222"));
        db.Tenants.Add(tenant);
        var kase = SeedCase(db, CaseKind.Amendment, LegalForm.TnhhOneMember, tenantId);
        await db.SaveChangesAsync();

        var profile = await NewSvc(db).PrefillFromTenantAsync(kase.Id);

        profile.ProposedNames.Should().Contain("CÔNG TY TNHH ABC");
        profile.HeadquartersAddress.Should().Be("12 Lê Lợi, Huế");
        var reloaded = await db.BusinessRegistrationCases.IgnoreQueryFilters()
            .FirstAsync(c => c.Id == kase.Id);
        reloaded.ProfileJson.Should().Contain("0400111222");
    }

    // ── RecordIssuance ─────────────────────────────────────────────────────

    [Fact]
    public async Task RecordIssuance_TransitionsToIssued_SetsTaxCode_Notifies()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, CaseKind.NewRegistration, LegalForm.TnhhOneMember);
        kase.TransitionTo(CaseStatus.CollectingDocs, "t");
        kase.TransitionTo(CaseStatus.DocsReady, "t");
        kase.TransitionTo(CaseStatus.PackGenerated, "t");
        kase.TransitionTo(CaseStatus.ReadyToSubmit, "t");
        kase.TransitionTo(CaseStatus.OwnerSubmitted, "t");
        await db.SaveChangesAsync();

        var notify = new FakeNotify();
        var updated = await NewSvc(db, notify: notify)
            .RecordIssuanceAsync(kase.Id, "0400333444", "https://r2/gcn.pdf", Guid.NewGuid());

        updated.Status.Should().Be(CaseStatus.Issued);
        updated.IssuedTaxCode.Should().Be("0400333444");
        updated.IssuedAt.Should().NotBeNull();
        notify.Sent.Should().Contain(n => n.Cat == NotificationCategory.BizReg);
    }

    // ── Provision tenant (post-issuance new registration) ─────────────────

    [Fact]
    public async Task ProvisionTenant_CallsOnboardVerify_LinksCase()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, CaseKind.NewRegistration, LegalForm.TnhhOneMember);
        kase.UpdateProfileJson(new CaseProfileData
        {
            ProposedNames = new() { "CÔNG TY TNHH XYZ" },
            HeadquartersAddress = "5 Trần Hưng Đạo",
            VsicCodes = new() { "4711" },
            LegalRepresentativeName = "Nguyễn Văn A"
        }.ToJson());
        kase.TransitionTo(CaseStatus.CollectingDocs, "t");
        kase.TransitionTo(CaseStatus.DocsReady, "t");
        kase.TransitionTo(CaseStatus.PackGenerated, "t");
        kase.TransitionTo(CaseStatus.ReadyToSubmit, "t");
        kase.TransitionTo(CaseStatus.OwnerSubmitted, "t");
        await db.SaveChangesAsync();
        await NewSvc(db).RecordIssuanceAsync(kase.Id, "0400555666", null, Guid.NewGuid());

        var onboarding = new FakeOnboarding();
        var tenantId = await NewSvc(db, onboarding: onboarding)
            .ProvisionTenantAsync(kase.Id, Guid.NewGuid());

        tenantId.Should().Be(onboarding.TenantToReturn);
        onboarding.LastListing!.SourceSite.Should().Be("BRC-GCN");
        onboarding.LastListing.SourceUrl.Should().Be($"brc://case/{kase.Id}");
        onboarding.LastListing.TaxCode.Should().Be("0400555666");
        onboarding.LastVerify.Should().NotBeNull();

        var reloaded = await db.BusinessRegistrationCases.IgnoreQueryFilters()
            .FirstAsync(c => c.Id == kase.Id);
        reloaded.LinkedTenantId.Should().Be(tenantId);
    }

    [Fact]
    public async Task LinkExistingTenant_HkdCaseB_SetsLinkedTenant()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, CaseKind.NewRegistration, LegalForm.HouseholdBusiness);
        var tenantId = Guid.NewGuid();
        db.Tenants.Add(Tenant.CreateHouseholdBusiness(new TenantId(tenantId),
            "HỘ KINH DOANH TEST", HKDGroup.Group2));
        await db.SaveChangesAsync();

        await NewSvc(db).LinkExistingTenantAsync(kase.Id, tenantId);

        var reloaded = await db.BusinessRegistrationCases.IgnoreQueryFilters()
            .FirstAsync(c => c.Id == kase.Id);
        reloaded.LinkedTenantId.Should().Be(tenantId);
        reloaded.TenantId.Value.Should().Be(tenantId); // pseudo → tenant thật
    }

    // ── Sync tenant sau amendment Issued ──────────────────────────────────

    [Fact]
    public async Task SyncTenantFromCase_AppliesProfileChanges()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var tenantId = Guid.NewGuid();
        db.Tenants.Add(Tenant.CreateCompany(new TenantId(tenantId), "CÔNG TY CŨ",
            new TenantSettings(null, null, "Địa chỉ cũ")));
        var kase = SeedCase(db, CaseKind.Amendment, LegalForm.TnhhOneMember, tenantId);
        kase.UpdateProfileJson(new CaseProfileData
        {
            ProposedNames = new() { "CÔNG TY MỚI" },
            HeadquartersAddress = "99 Đường Mới",
            AmendmentTypes = new() { "address", "name" }
        }.ToJson());
        await db.SaveChangesAsync();

        await NewSvc(db).SyncTenantFromCaseAsync(kase.Id, "0400999888");

        var tenant = await db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == new TenantId(tenantId));
        tenant.Name.Should().Be("CÔNG TY MỚI");
        tenant.Settings.Address.Should().Be("99 Đường Mới");
        tenant.Settings.TaxCode.Should().Be("0400999888");
    }

    // ── Checklist hậu kiểm ─────────────────────────────────────────────────

    [Fact]
    public async Task Checklist_CompleteOnlyWhenAllItemsDone()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, CaseKind.NewRegistration, LegalForm.TnhhOneMember);
        kase.TransitionTo(CaseStatus.CollectingDocs, "t");
        kase.TransitionTo(CaseStatus.DocsReady, "t");
        kase.TransitionTo(CaseStatus.PackGenerated, "t");
        kase.TransitionTo(CaseStatus.ReadyToSubmit, "t");
        kase.TransitionTo(CaseStatus.OwnerSubmitted, "t");
        await db.SaveChangesAsync();
        var svc = NewSvc(db);
        await svc.RecordIssuanceAsync(kase.Id, "0400111333", null, Guid.NewGuid());

        var items = await svc.GetChecklistAsync(kase.Id);
        items.Should().NotBeEmpty(); // từ PostIssueChecklist của strategy

        // chưa tick hết → Complete throw
        var act = () => svc.CompleteCaseAsync(kase.Id, Guid.NewGuid());
        await act.Should().ThrowAsync<InvalidOperationException>();

        foreach (var item in items)
            await svc.CompleteChecklistItemAsync(kase.Id, item);

        var done = await svc.CompleteCaseAsync(kase.Id, Guid.NewGuid());
        done.Status.Should().Be(CaseStatus.Completed);
    }
}
