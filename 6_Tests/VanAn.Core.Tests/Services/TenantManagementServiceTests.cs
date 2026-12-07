using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Services;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using Xunit;

namespace VanAn.Tests.Services;

/// <summary>
/// Wave 5 — W5-T10: Service tests for TenantManagementService.
/// Uses SQLite in-memory via VanAnDbContextTestFactory.
/// Minimum 8 cases required per exit criteria.
/// </summary>
public class TenantManagementServiceTests : IDisposable
{
    private readonly TestContextScope _scope;
    private readonly VanAnDbContext _db;
    private readonly Mock<INotificationService> _notificationMock;
    private readonly Mock<IShopInstanceService> _shopInstanceMock;
    private readonly TenantManagementService _sut;

    public TenantManagementServiceTests()
    {
        _scope = VanAnDbContextTestFactory.Create();
        _db = _scope.Context;
        _notificationMock = new Mock<INotificationService>();
        _notificationMock.Setup(n => n.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        // Phase 2 Scaling: IShopInstanceService mock for capacity check in AssignShopInstanceAsync
        _shopInstanceMock = new Mock<IShopInstanceService>();
        _shopInstanceMock.Setup(s => s.CountTenantsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        _sut = new TenantManagementService(_db, _db, _notificationMock.Object, _shopInstanceMock.Object, null, NullLogger<TenantManagementService>.Instance);
    }

    public void Dispose() => _scope.Dispose();

    // ── 1. CreateTenant ───────────────────────────────────────────────────────

    [Fact(DisplayName = "W5-S1: CreateTenant persists tenant with Active status")]
    public async Task CreateTenant_PersistsTenant_WithActiveStatus()
    {
        var req = new CreateTenantRequest("Corp ABC", BusinessType.Company, null, "ceo@abc.vn", null, null, null);

        Tenant result = await _sut.CreateTenantAsync(req);

        result.Should().NotBeNull();
        result.Name.Should().Be("Corp ABC");
        result.Status.Should().Be(TenantStatus.Active);
        result.Settings.ContactEmail.Should().Be("ceo@abc.vn");

        // Verify persisted
        Tenant? fromDb = await _sut.GetTenantByIdAsync(result.Id);
        fromDb.Should().NotBeNull();
    }

    [Fact(DisplayName = "W5-S2: CreateTenant sends welcome email when ContactEmail provided")]
    public async Task CreateTenant_SendsWelcomeEmail_WhenContactEmailProvided()
    {
        var req = new CreateTenantRequest("ABC Co", BusinessType.Company, null, "owner@abc.vn", null, null, null);

        await _sut.CreateTenantAsync(req);

        _notificationMock.Verify(
            n => n.SendEmailAsync("owner@abc.vn", It.IsAny<string>(), It.IsAny<string>()),
            Times.Once);
    }

    [Fact(DisplayName = "W5-S3: CreateTenant skips email when no ContactEmail")]
    public async Task CreateTenant_SkipsEmail_WhenNoContactEmail()
    {
        var req = new CreateTenantRequest("No Email Corp", BusinessType.Company, null, null, null, null, null);

        await _sut.CreateTenantAsync(req);

        _notificationMock.Verify(
            n => n.SendEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
    }

    [Fact(DisplayName = "W5-S4: CreateTenant for HouseholdBusiness sets correct HKDGroup")]
    public async Task CreateTenant_HouseholdBusiness_SetsHKDGroup()
    {
        var req = new CreateTenantRequest("HKD Lan", BusinessType.HouseholdBusiness, HKDGroup.Group2, null, null, null, null);

        Tenant result = await _sut.CreateTenantAsync(req);

        result.IsHouseholdBusiness().Should().BeTrue();
        result.HKDGroup.Should().Be(HKDGroup.Group2);
    }

    // ── 1b. Auto slug on create (directory "Xem trang cửa hàng" fix) ──────────

    [Fact(DisplayName = "W5-S11: CreateTenant auto-assigns slug từ tên (bỏ dấu tiếng Việt)")]
    public async Task CreateTenant_AutoAssignsSlug_FromName()
    {
        Tenant result = await _sut.CreateTenantAsync(
            new CreateTenantRequest("Công Ty TNHH Trà Sữa 79", BusinessType.Company, null, null, null, null, null));

        result.Settings.Slug.Should().Be("cong-ty-tnhh-tra-sua-79");
    }

    [Fact(DisplayName = "W5-S12: CreateTenant dedupes slug khi trùng tên")]
    public async Task CreateTenant_DedupesSlug_WhenNameTaken()
    {
        await _sut.CreateTenantAsync(new CreateTenantRequest("Quán Cà Phê", BusinessType.Company, null, null, null, null, null));
        Tenant second = await _sut.CreateTenantAsync(new CreateTenantRequest("Quán Cà Phê", BusinessType.Company, null, null, null, null, null));

        second.Settings.Slug.Should().Be("quan-ca-phe-2");
    }

    // ── 2. GetTenantById ──────────────────────────────────────────────────────

    [Fact(DisplayName = "W5-S5: GetTenantById returns null for unknown ID")]
    public async Task GetTenantById_ReturnsNull_ForUnknownId()
    {
        Tenant? result = await _sut.GetTenantByIdAsync(new TenantId(Guid.NewGuid()));

        result.Should().BeNull();
    }

    // ── 3. ListTenants ────────────────────────────────────────────────────────

    [Fact(DisplayName = "W5-S6: ListTenants returns all tenants across lifecycle states")]
    public async Task ListTenants_ReturnsAllTenants()
    {
        await _sut.CreateTenantAsync(new CreateTenantRequest("T1", BusinessType.Company, null, null, null, null, null));
        await _sut.CreateTenantAsync(new CreateTenantRequest("T2", BusinessType.Company, null, null, null, null, null));

        IReadOnlyList<Tenant> list = await _sut.ListTenantsAsync();

        list.Should().HaveCount(2);
    }

    // ── 4. SuspendAsync ───────────────────────────────────────────────────────

    [Fact(DisplayName = "W5-S7: SuspendAsync changes tenant status to Suspended")]
    public async Task SuspendAsync_ChangesTenantToSuspended()
    {
        Tenant tenant = await _sut.CreateTenantAsync(new CreateTenantRequest("Corp", BusinessType.Company, null, null, null, null, null));

        await _sut.SuspendAsync(tenant.Id, "payment overdue");

        Tenant? updated = await _sut.GetTenantByIdAsync(tenant.Id);
        updated!.Status.Should().Be(TenantStatus.Suspended);
    }

    [Fact(DisplayName = "W5-S8: SuspendAsync throws KeyNotFoundException for unknown tenant")]
    public async Task SuspendAsync_ThrowsKeyNotFound_ForUnknownTenant()
    {
        Func<Task> act = () => _sut.SuspendAsync(new TenantId(Guid.NewGuid()), "reason");

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    // ── 5. DeactivateAsync ────────────────────────────────────────────────────

    [Fact(DisplayName = "W5-S9: DeactivateAsync sets tenant status to Inactive")]
    public async Task DeactivateAsync_SetsTenantToInactive()
    {
        Tenant tenant = await _sut.CreateTenantAsync(new CreateTenantRequest("Corp", BusinessType.Company, null, null, null, null, null));

        await _sut.DeactivateAsync(tenant.Id, "closing");

        Tenant? updated = await _sut.GetTenantByIdAsync(tenant.Id);
        updated!.Status.Should().Be(TenantStatus.Inactive);
    }

    // ── 6. UpdateProfileAsync ─────────────────────────────────────────────────

    [Fact(DisplayName = "W5-S10: UpdateProfileAsync updates name and settings")]
    public async Task UpdateProfileAsync_UpdatesNameAndSettings()
    {
        Tenant tenant = await _sut.CreateTenantAsync(new CreateTenantRequest("Old Name", BusinessType.Company, null, null, null, null, null));

        await _sut.UpdateProfileAsync(tenant.Id, new UpdateTenantProfileRequest("New Name", "new@email.vn", null, null, "MST-123"));

        Tenant? updated = await _sut.GetTenantByIdAsync(tenant.Id);
        updated!.Name.Should().Be("New Name");
        updated.Settings.ContactEmail.Should().Be("new@email.vn");
        updated.Settings.TaxCode.Should().Be("MST-123");
    }

    // ── 7. ListTenantsPagedAsync (admin đợt-2, 2026-12-07) ────────────────────

    [Fact(DisplayName = "D2-P1: Paged returns page slice + total")]
    public async Task Paged_ReturnsSlice_AndTotal()
    {
        for (var i = 0; i < 5; i++)
            await _sut.CreateTenantAsync(new CreateTenantRequest($"ZTenant {i}", BusinessType.Company, null, null, null, null, null));

        var page1 = await _sut.ListTenantsPagedAsync(new TenantListQuery(Page: 1, PageSize: 3));
        var page2 = await _sut.ListTenantsPagedAsync(new TenantListQuery(Page: 2, PageSize: 3));

        page1.Total.Should().Be(5);
        page1.Items.Should().HaveCount(3);
        page2.Items.Should().HaveCount(2);
        page1.Items.Select(t => t.Id).Should().NotIntersectWith(page2.Items.Select(t => t.Id));
        // Sort ổn định theo Name (giống ListAll)
        page1.Items.Should().BeInAscendingOrder(t => t.Name);
    }

    [Fact(DisplayName = "D2-P2: Status filter chỉ trả đúng status")]
    public async Task Paged_StatusFilter_FiltersServerSide()
    {
        var active = await _sut.CreateTenantAsync(new CreateTenantRequest("Active Co", BusinessType.Company, null, null, null, null, null));
        var suspended = await _sut.CreateTenantAsync(new CreateTenantRequest("Susp Co", BusinessType.Company, null, null, null, null, null));
        await _sut.SuspendAsync(suspended.Id, "test");

        var res = await _sut.ListTenantsPagedAsync(new TenantListQuery(Status: "suspended"));

        res.Total.Should().Be(1);
        res.Items.Single().Id.Should().Be(suspended.Id);
    }

    [Fact(DisplayName = "D2-P3: Search match name + slug + email")]
    public async Task Paged_Search_MatchesNameSlugEmail()
    {
        await _sut.CreateTenantAsync(new CreateTenantRequest("Trà Chanh Plus", BusinessType.Company, null, "tc@example.vn", null, null, null));
        await _sut.CreateTenantAsync(new CreateTenantRequest("Cafe Khác Xa", BusinessType.Company, null, null, null, null, null));

        (await _sut.ListTenantsPagedAsync(new TenantListQuery(Search: "trà chanh"))).Total.Should().Be(1);
        (await _sut.ListTenantsPagedAsync(new TenantListQuery(Search: "TC@EXAMPLE"))).Total.Should().Be(1); // email case-insensitive
        (await _sut.ListTenantsPagedAsync(new TenantListQuery(Search: "tra-chanh-plus"))).Total.Should().Be(1); // slug auto-gen
        (await _sut.ListTenantsPagedAsync(new TenantListQuery(Search: "không tồn tại"))).Total.Should().Be(0);
    }

    [Fact(DisplayName = "D2-P4: Posting=off chỉ trả tenant có Accounting_Sync_Enabled=false")]
    public async Task Paged_PostingFilter_Off()
    {
        var on = await _sut.CreateTenantAsync(new CreateTenantRequest("Posting On", BusinessType.Company, null, null, null, null, null));
        var off = await _sut.CreateTenantAsync(new CreateTenantRequest("Posting Off", BusinessType.Company, null, null, null, null, null));
        var settingsSvc = new ShopFeatureSettingsService(_db, NullLogger<ShopFeatureSettingsService>.Instance);
        await settingsSvc.UpsertSyncedSettingsAsync(off.Id.Value,
            new ShopFeatureSettingsDto { Accounting_Sync_Enabled = false });

        var offRes = await _sut.ListTenantsPagedAsync(new TenantListQuery(Posting: "off"));
        offRes.Total.Should().Be(1);
        offRes.Items.Single().Id.Should().Be(off.Id);

        var onRes = await _sut.ListTenantsPagedAsync(new TenantListQuery(Posting: "on"));
        onRes.Total.Should().Be(1);
        onRes.Items.Single().Id.Should().Be(on.Id);
    }

    [Fact(DisplayName = "D2-P5: BusinessType htx filter + ShopInstanceId")]
    public async Task Paged_BusinessType_AndInstance()
    {
        var htx = await _sut.CreateTenantAsync(new CreateTenantRequest("HTX Lúa Vàng", BusinessType.Company, null, null, null, null, null));
        htx.MarkAsHtx(); // CreateTenant đã classify Enterprise_SME → SetTenantType throw; MarkAsHtx là audited transition
        await _db.SaveChangesAsync();
        await _sut.CreateTenantAsync(new CreateTenantRequest("Cafe Thường", BusinessType.Company, null, null, null, null, null));

        (await _sut.ListTenantsPagedAsync(new TenantListQuery(BusinessType: "htx"))).Total.Should().Be(1);
        (await _sut.ListTenantsPagedAsync(new TenantListQuery(BusinessType: "dn"))).Total.Should().Be(1);
        (await _sut.ListTenantsPagedAsync(new TenantListQuery(ShopInstanceId: Guid.NewGuid()))).Total.Should().Be(0);
    }

    // ── 8. Đợt-3 (2026-12-08): Sort + ListTenantsFilteredAsync (CSV export) ──

    [Fact(DisplayName = "D3-S1: Sort=createdat desc trả mới nhất trước")]
    public async Task Paged_Sort_CreatedAt_Desc()
    {
        var oldest = await _sut.CreateTenantAsync(new CreateTenantRequest("Z Oldest", BusinessType.Company, null, null, null, null, null));
        var newest = await _sut.CreateTenantAsync(new CreateTenantRequest("A Newest", BusinessType.Company, null, null, null, null, null));

        var res = await _sut.ListTenantsPagedAsync(new TenantListQuery(Sort: "createdat", SortDir: "desc"));

        res.Items.First().Id.Should().Be(newest.Id); // CreatedAt sau
        res.Items.Last().Id.Should().Be(oldest.Id);
    }

    [Fact(DisplayName = "D3-S2: Sort=name desc + unknown sort fallback về name")]
    public async Task Paged_Sort_Name_Desc_AndFallback()
    {
        await _sut.CreateTenantAsync(new CreateTenantRequest("AAA Shop", BusinessType.Company, null, null, null, null, null));
        await _sut.CreateTenantAsync(new CreateTenantRequest("ZZZ Shop", BusinessType.Company, null, null, null, null, null));

        var desc = await _sut.ListTenantsPagedAsync(new TenantListQuery(Sort: "name", SortDir: "desc"));
        desc.Items.First().Name.Should().Be("ZZZ Shop");

        // Sort value lạ → fallback name asc (ApplySort switch default)
        var fallback = await _sut.ListTenantsPagedAsync(new TenantListQuery(Sort: "DROP TABLE"));
        fallback.Items.Should().BeInAscendingOrder(t => t.Name);
    }

    [Fact(DisplayName = "D3-E1: Filtered trả toàn bộ matching (không phân trang) cho CSV export")]
    public async Task Filtered_Returns_AllMatching_NoPaging()
    {
        for (var i = 0; i < 30; i++)
            await _sut.CreateTenantAsync(new CreateTenantRequest($"Export Shop {i:D2}", BusinessType.Company, null, null, null, null, null));
        await _sut.CreateTenantAsync(new CreateTenantRequest("Other Tenant", BusinessType.HouseholdBusiness, null, null, null, null, null));

        var res = await _sut.ListTenantsFilteredAsync(new TenantListQuery(Search: "export shop", Sort: "name"));

        res.Should().HaveCount(30); // vượt pageSize mặc định — filtered không paging
        res.Should().BeInAscendingOrder(t => t.Name);
        res.Should().OnlyContain(t => t.Name.Contains("Export Shop"));
    }
}
