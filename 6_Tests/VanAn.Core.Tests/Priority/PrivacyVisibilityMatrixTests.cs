using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Privacy;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using UserTenant = VanAn.Shared.Domain.Aggregates.UserAggregate.UserTenant;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PV1+PV2 TDD — access-history display enrichment (tenant name + actor label) và
/// per-tenant sharing matrix. Real SQLite shared-cache; never EF InMemory.
/// </summary>
public class PrivacyVisibilityMatrixTests
{
    private static readonly Guid CustomerA = Guid.Parse("73000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("73000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("73100000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("73100000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantGhost = Guid.Parse("73100000-0000-0000-0000-0000000000cc");
    private static readonly Guid StaffU1 = Guid.Parse("73200000-0000-0000-0000-000000000001");
    private static readonly Guid OwnerU1 = Guid.Parse("73200000-0000-0000-0000-000000000002");

    // ── Harness ─────────────────────────────────────────────────────────────

    private sealed class Harness : IDisposable
    {
        public TestContextScope Scope { get; }
        public ConsentService Consents { get; }
        public SharingGrantService Sharing { get; }
        public DataAccessAuditRecorder Recorder { get; }
        public PrivacyRightsService Service { get; }

        public Harness()
        {
            Scope = VanAnDbContextTestFactory.Create();
            var outbox = new OutboxRepository(Scope.Context);
            Consents = new ConsentService(Scope.Context, outbox, NullLogger<ConsentService>.Instance);
            Sharing = new SharingGrantService(Scope.Context, outbox, NullLogger<SharingGrantService>.Instance);
            Recorder = new DataAccessAuditRecorder(Scope.Context, NullLogger<DataAccessAuditRecorder>.Instance);
            Service = new PrivacyRightsService(
                Scope.Context, Consents, Sharing, outbox,
                Recorder, new PrivacyErasurePlanner(Scope.Context),
                NullLogger<PrivacyRightsService>.Instance);
        }

        public void Dispose() => Scope.Dispose();
    }

    private static async Task SeedTenantAsync(Harness h, Guid tenantId, string name)
    {
        h.Scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantId), name));
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedCustomerAsync(Harness h, Guid id)
    {
        var customer = new Customer(new TenantId(TenantA), "Nguyễn Văn Test", "0901111222", "tester@vanan.test");
        typeof(Customer).GetProperty(nameof(BaseEntity.Id))!.SetValue(customer, id);
        typeof(Customer).GetProperty(nameof(Customer.CustomerId))!.SetValue(customer, new CustomerId(id));
        h.Scope.Context.Customers.Add(customer);
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedPurposeAsync(Harness h, ConsentPurposeKind kind)
    {
        h.Scope.Context.ConsentPurposes.Add(ConsentPurpose.Create(
            kind, 1, $"Purpose {kind}", "Mô tả test", "Consent",
            isSensitive: false, isRequiredForPriority: false,
            DateTime.UtcNow.AddDays(-1), effectiveTo: null, isActive: true));
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();
    }

    private static Task<SharingGrantDto> CreateGrantAsync(
        Harness h, Guid customerId, Guid tenantId, SharingDataCategory category)
        => h.Sharing.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            customerId, tenantId, category, null, ConsentSource.Api, $"sg-{Guid.NewGuid():N}"),
            CancellationToken.None);

    private static async Task RecordAuditAsync(
        Harness h, Guid customerId, Guid? actorUserId, Guid? accessorTenantId,
        DataAccessActorType actorType = DataAccessActorType.Staff,
        DataAccessOutcome outcome = DataAccessOutcome.Allowed)
        => await h.Recorder.RecordAsync(new DataAccessAuditEntry(
            customerId, actorType,
            ActorUserId: actorUserId,
            AccessorTenantId: accessorTenantId,
            Action: DataAccessAction.ViewProfile,
            Purpose: ConsentPurposeKind.ProfileSharing,
            DataCategory: SharingDataCategory.BasicProfile,
            FieldsAccessed: "BasicProfile",
            Endpoint: "GET /api/internal/priority/shared-profile",
            Outcome: outcome), CancellationToken.None);

    // ── PV1: access-history enrichment ──────────────────────────────────────

    [Fact(DisplayName = "PV1-T4/T5: history resolves tenant name; unknown tenant → null name")]
    public async Task History_Resolves_TenantName_And_Null_For_Unknown()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantA, "Vạn An Trading");
        await RecordAuditAsync(h, CustomerA, StaffU1, TenantA);
        await RecordAuditAsync(h, CustomerA, StaffU1, TenantGhost);

        var page = await h.Service.GetAccessHistoryAsync(CustomerA, 1, 10, CancellationToken.None);

        page.Items.Should().HaveCount(2);
        page.Items.Single(i => i.AccessorTenantId == TenantA).AccessorTenantName.Should().Be("Vạn An Trading");
        page.Items.Single(i => i.AccessorTenantId == TenantGhost).AccessorTenantName.Should().BeNull();
    }

    [Fact(DisplayName = "PV1-T6/T7: actor label — Owner→Chủ shop, Staff→Nhân viên, no actor→Nhân viên cửa hàng, Customer→Bạn")]
    public async Task History_Resolves_ActorLabel_By_Role()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantA, "Vạn An Trading");
        h.Scope.Context.UserTenants.Add(new UserTenant(OwnerU1, TenantA, UserRole.Owner));
        h.Scope.Context.UserTenants.Add(new UserTenant(StaffU1, TenantA, UserRole.Staff));
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();

        await RecordAuditAsync(h, CustomerA, OwnerU1, TenantA);
        await RecordAuditAsync(h, CustomerA, StaffU1, TenantA);
        await RecordAuditAsync(h, CustomerA, null, TenantA);
        await RecordAuditAsync(h, CustomerA, null, null, DataAccessActorType.Customer);

        var page = await h.Service.GetAccessHistoryAsync(CustomerA, 1, 10, CancellationToken.None);

        page.Items.Should().HaveCount(4);
        page.Items.Single(i => i.ActorType == DataAccessActorType.Customer).ActorLabel.Should().Be("Bạn");
        page.Items.Where(i => i.ActorType == DataAccessActorType.Staff)
            .Select(i => i.ActorLabel)
            .Should().Contain("Chủ shop").And.Contain("Nhân viên").And.Contain("Nhân viên cửa hàng");
    }

    [Fact(DisplayName = "PV1-T8: sharing/me returns TenantName per grant")]
    public async Task Grants_List_Resolves_TenantName()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantA, "Vạn An Trading");
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        var items = await h.Sharing.ListForCustomerAsync(CustomerA, CancellationToken.None);

        items.Should().ContainSingle();
        items[0].TenantName.Should().Be("Vạn An Trading");
    }

    [Fact(DisplayName = "PV1-T1/T2: enforcement audit row carries ActorUserId when supplied")]
    public async Task Enforcement_Audit_Carries_ActorUserId()
    {
        using var h = new Harness();
        await SeedCustomerAsync(h, CustomerA);
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h, TenantA, "Vạn An Trading");
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        await h.Consents.GrantAsync(new GrantConsentCommand(
            CustomerA, ConsentPurposeKind.ProfileSharing, null, ConsentSource.Api, null,
            $"c-{Guid.NewGuid():N}", null), CancellationToken.None);
        h.Scope.Context.ChangeTracker.Clear();

        var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory, null, null);
        var sut = new PriorityConsentEnforcementService(
            h.Consents, h.Sharing, h.Scope.Context, cache,
            NullLogger<PriorityConsentEnforcementService>.Instance,
            new NullMinorRestrictionPolicy(),
            accessAudit: h.Recorder);

        var result = await sut.BuildSharedProfileAsync(
            CustomerA, TenantA, new[] { SharingDataCategory.BasicProfile },
            null, CancellationToken.None, actorUserId: StaffU1);

        result.Status.Should().Be(SharedProfileStatus.Shared);
        var audit = await h.Scope.Context.DataAccessAudits
            .IgnoreQueryFilters()
            .SingleAsync(a => a.CustomerId == CustomerA);
        audit.ActorUserId.Should().Be(StaffU1);
        audit.AccessorTenantId.Should().Be(TenantA);
    }

    // ── PV2: tenant privacy matrix ───────────────────────────────────────────

    [Fact(DisplayName = "PV2-T1/T5: matrix — granted state + grantId; audit-only tenant included")]
    public async Task Matrix_Granted_And_AuditOnly_Tenant()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantA, "Shop A");
        await SeedTenantAsync(h, TenantB, "Shop B");
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        // TenantB appears only via an access-audit row (no grant, no consent).
        await RecordAuditAsync(h, CustomerA, StaffU1, TenantB);

        var items = await h.Service.GetTenantPrivacyMatrixAsync(CustomerA, CancellationToken.None);

        items.Should().HaveCount(2);
        var a = items.Single(i => i.TenantId == TenantA);
        a.TenantName.Should().Be("Shop A");
        var basic = a.Categories.Single(c => c.Category == SharingDataCategory.BasicProfile);
        basic.State.Should().Be("granted");
        basic.GrantId.Should().NotBeNull();
        a.Categories.Where(c => c.Category != SharingDataCategory.BasicProfile)
            .Should().OnlyContain(c => c.State == "no_grant");

        var b = items.Single(i => i.TenantId == TenantB);
        b.TenantName.Should().Be("Shop B");
        b.Categories.Should().OnlyContain(c => c.State == "no_grant");
        b.LastAccessAtUtc.Should().NotBeNull();
    }

    [Fact(DisplayName = "PV2-T2: consent-scope-only tenant appears with no_grant")]
    public async Task Matrix_ConsentOnly_Tenant_Appears()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantB, "Shop B");
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        var purpose = await h.Scope.Context.ConsentPurposes
            .IgnoreQueryFilters()
            .FirstAsync(p => p.Purpose == ConsentPurposeKind.ProfileSharing);
        h.Scope.Context.CustomerConsents.Add(CustomerConsent.CreateGrant(
            CustomerA, purpose, TenantB, ConsentSource.Api, "test", null, null, DateTime.UtcNow));
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();

        var items = await h.Service.GetTenantPrivacyMatrixAsync(CustomerA, CancellationToken.None);

        var b = items.Should().ContainSingle().Subject;
        b.TenantId.Should().Be(TenantB);
        b.TenantName.Should().Be("Shop B");
        b.Categories.Should().OnlyContain(c => c.State == "no_grant");
    }

    [Fact(DisplayName = "PV2-T3: global hide flag → hidden_global even with active grant")]
    public async Task Matrix_HiddenGlobal_Overrides_Grant()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantA, "Shop A");
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        var settings = CustomerPrivacySetting.CreateDefault(CustomerA, DateTime.UtcNow);
        settings.Update(
            hideBasicProfileFromTenants: true, false, false, false, false, false,
            DateTime.UtcNow);
        h.Scope.Context.CustomerPrivacySettings.Add(settings);
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();

        var items = await h.Service.GetTenantPrivacyMatrixAsync(CustomerA, CancellationToken.None);

        var cat = items.Single().Categories.Single(c => c.Category == SharingDataCategory.BasicProfile);
        cat.State.Should().Be("hidden_global");
        cat.GrantId.Should().NotBeNull();
    }

    [Fact(DisplayName = "PV2-T4: tenant missing from Tenants → TenantName null, row still present")]
    public async Task Matrix_Unknown_Tenant_Null_Name()
    {
        using var h = new Harness();
        await RecordAuditAsync(h, CustomerA, StaffU1, TenantGhost);

        var items = await h.Service.GetTenantPrivacyMatrixAsync(CustomerA, CancellationToken.None);

        var row = items.Should().ContainSingle().Subject;
        row.TenantId.Should().Be(TenantGhost);
        row.TenantName.Should().BeNull();
    }

    [Fact(DisplayName = "PV2-T6: matrix isolation — customer B tenants not visible to A")]
    public async Task Matrix_Tenant_Isolation_Between_Customers()
    {
        using var h = new Harness();
        await SeedTenantAsync(h, TenantA, "Shop A");
        await SeedTenantAsync(h, TenantB, "Shop B");
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        await CreateGrantAsync(h, CustomerB, TenantB, SharingDataCategory.BasicProfile);

        var items = await h.Service.GetTenantPrivacyMatrixAsync(CustomerA, CancellationToken.None);

        items.Should().ContainSingle(i => i.TenantId == TenantA);
    }
}
