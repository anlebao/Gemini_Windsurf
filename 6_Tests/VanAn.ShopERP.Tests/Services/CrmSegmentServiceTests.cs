using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Crm;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// CRM-2 (master plan D2/D3): CrmSegmentService — auto-tag counts vs seeded
/// customers (ShopERPDbContext SQLite in-memory), tag→criteria mapping,
/// saved-segment CRUD roundtrip qua SystemSettings, tenant isolation.
/// </summary>
public class CrmSegmentServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public CrmSegmentServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider(TenantA));
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<ICrmSegmentService, CrmSegmentService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private sealed class TestTenantProvider(Guid tenantId) : ITenantProvider
    {
        public Guid TenantId { get; private set; } = tenantId;
        public string? CurrentUser => "test";
        public bool HasTenant => TenantId != Guid.Empty;
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }

    // === Seed helpers ===

    private async Task<Customer> SeedCustomerAsync(
        Guid tenantId,
        string? tier = null,
        DateTime? createdAt = null,
        DateTime? lastOrderDate = null,
        decimal orderAmount = 50_000m,
        DateTime? birthday = null,
        bool isActive = true,
        bool softDelete = false)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        var customer = new Customer(new TenantId(tenantId), $"Khách {Guid.NewGuid():N}"[..24], "0900000000");
        if (tier is not null || !isActive)
            customer.UpdateCustomerDetails(customer.FullName, customer.PhoneNumber, customer.Email,
                tier ?? "Bronze", deviceId: null, isActive: isActive);
        if (lastOrderDate.HasValue)
            customer.UpdateOrderStats(lastOrderDate.Value, orderAmount);
        if (birthday.HasValue)
            customer.SetBirthday(birthday.Value);
        if (createdAt.HasValue)
            typeof(Customer).GetProperty(nameof(Customer.CreatedAt))!.SetValue(customer, createdAt.Value);
        if (softDelete)
            customer.SoftDelete();

        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private ICrmSegmentService Sut()
    {
        var scope = _sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ICrmSegmentService>();
    }

    // === D2: auto-tag counts ===

    [Fact]
    public async Task GetAutoTagCountsAsync_CountsMatchSeededCustomers()
    {
        var now = DateTime.UtcNow;
        var old = now.AddDays(-60);

        await SeedCustomerAsync(TenantA); // fresh → "new"
        await SeedCustomerAsync(TenantA, createdAt: old); // plain old → no tag
        await SeedCustomerAsync(TenantA, tier: "Gold", createdAt: old); // vip
        await SeedCustomerAsync(TenantA, tier: "Platinum", createdAt: old); // vip
        await SeedCustomerAsync(TenantA, tier: "Silver", createdAt: old); // NOT vip
        await SeedCustomerAsync(TenantA, createdAt: old,
            lastOrderDate: now.AddDays(-5), orderAmount: 2_500_000m); // loyal (proxy ≥2M), recent order
        await SeedCustomerAsync(TenantA, createdAt: old,
            lastOrderDate: now.AddDays(-45)); // at_risk (30-90d, đã từng mua)
        await SeedCustomerAsync(TenantA, createdAt: now.AddDays(-200),
            lastOrderDate: now.AddDays(-120)); // dormant (>90d)
        await SeedCustomerAsync(TenantA, createdAt: old,
            birthday: new DateTime(1990, now.Month, Math.Min(15, DateTime.DaysInMonth(1990, now.Month)))); // birthday
        await SeedCustomerAsync(TenantA, tier: "Gold", createdAt: old, isActive: false); // inactive → excluded
        await SeedCustomerAsync(TenantA, tier: "Gold", createdAt: old, softDelete: true); // deleted → excluded
        await SeedCustomerAsync(TenantB, tier: "Gold"); // other tenant → excluded

        var sut = Sut();
        var counts = await sut.GetAutoTagCountsAsync();
        var byKey = counts.ToDictionary(c => c.Key, c => c.Count);

        byKey[CrmSegmentService.TagNew].Should().Be(1);
        byKey[CrmSegmentService.TagVip].Should().Be(2);       // Gold + Platinum, không tính Silver/inactive/deleted/tenant B
        byKey[CrmSegmentService.TagLoyal].Should().Be(1);     // TotalSpent ≥ 2.000.000
        byKey[CrmSegmentService.TagAtRisk].Should().Be(1);    // đơn cuối 45d trước
        byKey[CrmSegmentService.TagDormant].Should().Be(1);   // đơn cuối 120d trước
        byKey[CrmSegmentService.TagBirthday].Should().Be(1);  // sinh nhật tháng này

        // Labels tiếng Việt + 6 tags đúng thứ tự định nghĩa
        counts.Should().HaveCount(6);
        counts.Select(c => c.Label).Should().ContainInOrder(
            "Khách mới", "VIP", "Trung thành", "Sắp mất", "Ngủ đông", "Sinh nhật tháng này");

        // Count ↔ list consistency: GetCustomersByTagAsync dùng chung predicate
        foreach (var tag in counts)
        {
            var customers = await sut.GetCustomersByTagAsync(tag.Key);
            customers.Should().HaveCount(tag.Count, $"tag '{tag.Key}' count phải khớp list");
        }
    }

    // === D2: tag → criteria mapping (chip → filter pipeline) ===

    [Fact]
    public void GetCriteriaForTag_ExpressibleTags_MapToCriteria()
    {
        var sut = new CrmSegmentService(
            db: null!, tenantProvider: new TestTenantProvider(TenantA),
            logger: NullLogger<CrmSegmentService>.Instance);
        var now = DateTime.UtcNow;

        var atRisk = sut.GetCriteriaForTag(CrmSegmentService.TagAtRisk);
        atRisk.Should().NotBeNull();
        atRisk!.LastOrderAfter.Should().BeCloseTo(now.AddDays(-90), TimeSpan.FromMinutes(1));
        atRisk.LastOrderBefore.Should().BeCloseTo(now.AddDays(-30), TimeSpan.FromMinutes(1));

        var dormant = sut.GetCriteriaForTag(CrmSegmentService.TagDormant);
        dormant!.LastOrderBefore.Should().BeCloseTo(now.AddDays(-90), TimeSpan.FromMinutes(1));

        var birthday = sut.GetCriteriaForTag(CrmSegmentService.TagBirthday);
        birthday!.BirthdayMonth.Should().Be(now.Month);

        var loyal = sut.GetCriteriaForTag(CrmSegmentService.TagLoyal);
        loyal!.MinTotalSpent.Should().Be(CrmSegmentService.LoyalTotalSpentThreshold);
    }

    [Fact]
    public void GetCriteriaForTag_NonExpressibleTags_ReturnNull()
    {
        var sut = new CrmSegmentService(
            db: null!, tenantProvider: new TestTenantProvider(TenantA),
            logger: NullLogger<CrmSegmentService>.Instance);

        // "new" — criteria thiếu CreatedAt; "vip" — CustomerTier chỉ single-value equality
        // (không express được Gold OR Platinum). CRM-5 dùng GetCustomersByTagAsync thay thế.
        sut.GetCriteriaForTag(CrmSegmentService.TagNew).Should().BeNull();
        sut.GetCriteriaForTag(CrmSegmentService.TagVip).Should().BeNull();
        sut.GetCriteriaForTag("bogus").Should().BeNull();
    }

    [Fact]
    public async Task GetCustomersByTagAsync_VipAndNew_WorkDespiteNoCriteria()
    {
        var old = DateTime.UtcNow.AddDays(-60);
        await SeedCustomerAsync(TenantA); // new
        await SeedCustomerAsync(TenantA, tier: "Gold", createdAt: old);
        await SeedCustomerAsync(TenantA, tier: "Platinum", createdAt: old);
        await SeedCustomerAsync(TenantA, tier: "Silver", createdAt: old);

        var sut = Sut();

        (await sut.GetCustomersByTagAsync(CrmSegmentService.TagVip))
            .Should().HaveCount(2).And.OnlyContain(c => c.CustomerTier == "Gold" || c.CustomerTier == "Platinum");
        (await sut.GetCustomersByTagAsync(CrmSegmentService.TagNew))
            .Should().HaveCount(1);
        (await sut.GetCustomersByTagAsync("bogus")).Should().BeEmpty();
    }

    // === D3: saved segments (SystemSetting KV) ===

    [Fact]
    public async Task SavedSegment_SaveListDelete_Roundtrip()
    {
        var sut = Sut();
        var criteria = new CustomerSegmentCriteria(CustomerTier: "Gold", MinTotalSpent: 1_000_000m);

        var saved = await sut.SaveSegmentAsync("Khách VIP chi nhiều", criteria);
        saved.Id.Should().NotBeEmpty();
        saved.Name.Should().Be("Khách VIP chi nhiều");
        saved.Criteria.CustomerTier.Should().Be("Gold");

        var list = await sut.GetSavedSegmentsAsync();
        list.Should().HaveCount(1);
        list[0].Id.Should().Be(saved.Id);
        list[0].Name.Should().Be(saved.Name);
        list[0].Criteria.Should().Be(criteria); // JSON roundtrip giữ nguyên record equality

        (await sut.DeleteSegmentAsync(saved.Id)).Should().BeTrue();
        (await sut.GetSavedSegmentsAsync()).Should().BeEmpty();
        (await sut.DeleteSegmentAsync(saved.Id)).Should().BeFalse(); // đã xoá → false
    }

    [Fact]
    public async Task SavedSegment_TenantIsolated()
    {
        var sut = Sut();
        await sut.SaveSegmentAsync("Segment tenant A", new CustomerSegmentCriteria(BirthdayMonth: 6));

        // Service instance trỏ tenant B → không thấy segment của A
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
        var sutB = new CrmSegmentService(db, new TestTenantProvider(TenantB),
            NullLogger<CrmSegmentService>.Instance);

        (await sutB.GetSavedSegmentsAsync()).Should().BeEmpty();
        (await sut.GetSavedSegmentsAsync()).Should().HaveCount(1); // A vẫn thấy của mình
    }

    [Fact]
    public async Task SaveSegmentAsync_ValidatesName()
    {
        var sut = Sut();
        var criteria = new CustomerSegmentCriteria(CustomerTier: "Gold");

        await FluentActions.Invoking(() => sut.SaveSegmentAsync("  ", criteria))
            .Should().ThrowAsync<ArgumentException>();
        await FluentActions.Invoking(() => sut.SaveSegmentAsync(new string('x', 200), criteria))
            .Should().ThrowAsync<ArgumentOutOfRangeException>();
    }
}
