using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// QC BUG-1 (cross-tenant leak): ShopERPDbContext (SQLite) KHÔNG có global
/// TenantId filter — PromoCampaignRepository, RedemptionRepository,
/// MissionRepository và LoyaltyRewardsRepository phải tự scope theo
/// ITenantProvider. Verify: mọi read path chỉ trả rows của ambient tenant khi
/// HasTenant=true; giữ hành vi cũ (đọc toàn DB) khi HasTenant=false
/// (background jobs như PromoCampaignJob / voucher expiry job).
/// </summary>
public class RepositoriesTenantScopeTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly TestTenantProvider _tenantProvider = new(TenantA);

    public RepositoriesTenantScopeTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton<ITenantProvider>(_tenantProvider);
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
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

    private async Task SeedAsync<T>(T entity) where T : class
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        db.Set<T>().Add(entity);
        await db.SaveChangesAsync();
    }

    private PromoCampaignRepository PromoSut()
    {
        var scope = _sp.CreateScope();
        return new PromoCampaignRepository(
            scope.ServiceProvider.GetRequiredService<ShopERPDbContext>(), _tenantProvider);
    }

    private RedemptionRepository RedemptionSut()
    {
        var scope = _sp.CreateScope();
        return new RedemptionRepository(
            scope.ServiceProvider.GetRequiredService<ShopERPDbContext>(), _tenantProvider);
    }

    private MissionRepository MissionSut()
    {
        var scope = _sp.CreateScope();
        return new MissionRepository(
            scope.ServiceProvider.GetRequiredService<ShopERPDbContext>(), _tenantProvider);
    }

    private LoyaltyRewardsRepository LoyaltySut()
    {
        var scope = _sp.CreateScope();
        return new LoyaltyRewardsRepository(
            scope.ServiceProvider.GetRequiredService<ShopERPDbContext>(), _tenantProvider);
    }

    private static PromoCampaign NewCampaign(Guid tenantId)
        => new(new TenantId(tenantId), $"Campaign {Guid.NewGuid():N}"[..20], "msg", null, 1, null);

    // ==================== PromoCampaignRepository ====================

    [Fact]
    public async Task Promo_GetAllAsync_WithAmbientTenant_ReturnsOnlyOwnTenant()
    {
        await SeedAsync(NewCampaign(TenantA));
        await SeedAsync(NewCampaign(TenantA));
        await SeedAsync(NewCampaign(TenantB));

        var result = await PromoSut().GetAllAsync(page: 1, pageSize: 50);

        _ = result.Should().HaveCount(2);
        _ = result.Should().OnlyContain(c => c.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task Promo_GetByIdAsync_CrossTenantId_ReturnsNull()
    {
        var foreign = NewCampaign(TenantB);
        await SeedAsync(foreign);

        var result = await PromoSut().GetByIdAsync(foreign.Id);

        _ = result.Should().BeNull();
    }

    [Fact]
    public async Task Promo_GetPendingRecipientsAsync_CrossTenantCampaign_ReturnsEmpty()
    {
        var campaignB = NewCampaign(TenantB);
        await SeedAsync(campaignB);
        await SeedAsync(new PromoCampaignRecipient(new TenantId(TenantB), campaignB.Id, Guid.NewGuid()));

        var result = await PromoSut().GetPendingRecipientsAsync(campaignB.Id, batchSize: 10);

        _ = result.Should().BeEmpty();
    }

    [Fact]
    public async Task Promo_ReadPaths_NoAmbientTenant_PreserveOldBehavior()
    {
        var campaignA = NewCampaign(TenantA);
        var campaignB = NewCampaign(TenantB);
        await SeedAsync(campaignA);
        await SeedAsync(campaignB);
        await SeedAsync(new PromoCampaignRecipient(new TenantId(TenantB), campaignB.Id, Guid.NewGuid()));
        _tenantProvider.SetTenant(Guid.Empty); // PromoCampaignJob — no ambient tenant

        var sut = PromoSut();
        var all = await sut.GetAllAsync(page: 1, pageSize: 50);
        var pending = await sut.GetPendingCampaignsAsync();
        var recipients = await sut.GetPendingRecipientsAsync(campaignB.Id, batchSize: 10);

        _ = all.Should().HaveCount(2);
        _ = pending.Should().HaveCount(2);
        _ = recipients.Should().HaveCount(1);
    }

    // ==================== RedemptionRepository ====================

    [Fact]
    public async Task Redemption_GetActiveCatalogItemsAsync_WithAmbientTenant_ReturnsOnlyOwnTenant()
    {
        await SeedAsync(new RedemptionCatalogItem(new TenantId(TenantA), "Item A", 100));
        await SeedAsync(new RedemptionCatalogItem(new TenantId(TenantB), "Item B", 100));

        var result = await RedemptionSut().GetActiveCatalogItemsAsync();

        _ = result.Should().HaveCount(1);
        _ = result.Should().OnlyContain(i => i.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task Redemption_GetVoucherByCodeAsync_CrossTenantCode_ReturnsNull()
    {
        await SeedAsync(new Voucher(new TenantId(TenantB), Guid.NewGuid(), Guid.NewGuid(),
            "FOREIGN-CODE", DateTime.UtcNow.AddDays(30)));

        var result = await RedemptionSut().GetVoucherByCodeAsync("FOREIGN-CODE");

        _ = result.Should().BeNull();
    }

    [Fact]
    public async Task Redemption_GetRecentRecordsAsync_WithAmbientTenant_ReturnsOnlyOwnTenant()
    {
        var customerId = Guid.NewGuid();
        await SeedAsync(new RedemptionRecord(new TenantId(TenantA), customerId, Guid.NewGuid(), 50));
        await SeedAsync(new RedemptionRecord(new TenantId(TenantB), customerId, Guid.NewGuid(), 50));

        var result = await RedemptionSut().GetRecentRecordsAsync();

        _ = result.Should().HaveCount(1);
        _ = result.Should().OnlyContain(r => r.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task Redemption_ReadPaths_NoAmbientTenant_PreserveOldBehavior()
    {
        await SeedAsync(new RedemptionCatalogItem(new TenantId(TenantA), "Item A", 100));
        await SeedAsync(new RedemptionCatalogItem(new TenantId(TenantB), "Item B", 100));
        await SeedAsync(new Voucher(new TenantId(TenantB), Guid.NewGuid(), Guid.NewGuid(),
            "EXPIRING", DateTime.UtcNow.AddDays(5)));
        _tenantProvider.SetTenant(Guid.Empty); // voucher expiry job — no ambient tenant

        var sut = RedemptionSut();
        var items = await sut.GetActiveCatalogItemsAsync();
        var expiring = await sut.GetVouchersExpiringWithinAsync(7);

        _ = items.Should().HaveCount(2);
        _ = expiring.Should().HaveCount(1);
    }

    // ==================== MissionRepository ====================

    [Fact]
    public async Task Mission_GetAllMissionsAsync_WithAmbientTenant_ReturnsOnlyOwnTenant()
    {
        await SeedAsync(new Mission(new TenantId(TenantA), MissionType.Custom, "Mission A", 10));
        await SeedAsync(new Mission(new TenantId(TenantB), MissionType.Custom, "Mission B", 10));

        var result = await MissionSut().GetAllMissionsAsync();

        _ = result.Should().HaveCount(1);
        _ = result.Should().OnlyContain(m => m.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task Mission_GetMissionByIdAsync_CrossTenantId_ReturnsNull()
    {
        var foreign = new Mission(new TenantId(TenantB), MissionType.Custom, "Mission B", 10);
        await SeedAsync(foreign);

        var result = await MissionSut().GetMissionByIdAsync(foreign.Id);

        _ = result.Should().BeNull();
    }

    [Fact]
    public async Task Mission_GetCompletionsByCustomerAsync_WithAmbientTenant_ExcludesOtherTenant()
    {
        var customerId = Guid.NewGuid();
        var missionId = Guid.NewGuid();
        await SeedAsync(new MissionCompletion(new TenantId(TenantA), customerId, missionId, 10));
        await SeedAsync(new MissionCompletion(new TenantId(TenantB), customerId, missionId, 10));

        var result = await MissionSut().GetCompletionsByCustomerAsync(customerId);

        _ = result.Should().HaveCount(1);
        _ = result.Should().OnlyContain(c => c.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task Mission_ReadPaths_NoAmbientTenant_PreserveOldBehavior()
    {
        await SeedAsync(new Mission(new TenantId(TenantA), MissionType.Custom, "Mission A", 10));
        await SeedAsync(new Mission(new TenantId(TenantB), MissionType.Custom, "Mission B", 10));
        _tenantProvider.SetTenant(Guid.Empty); // background job — no ambient tenant

        var result = await MissionSut().GetAllMissionsAsync();

        _ = result.Should().HaveCount(2);
    }

    // ==================== LoyaltyRewardsRepository ====================

    [Fact]
    public async Task Loyalty_GetByCustomerIdAsync_WithAmbientTenant_ReturnsOwnTenantRow()
    {
        var customerId = Guid.NewGuid();
        var own = new LoyaltyRewards(new TenantId(TenantA), customerId);
        own.AddPoints(100);
        var foreign = new LoyaltyRewards(new TenantId(TenantB), customerId);
        foreign.AddPoints(200);
        await SeedAsync(own);
        await SeedAsync(foreign);

        var result = await LoyaltySut().GetByCustomerIdAsync(customerId);

        _ = result.Should().NotBeNull();
        _ = result!.TenantId.Value.Should().Be(TenantA);
        _ = result.PointBalance.Should().Be(100);
    }

    [Fact]
    public async Task Loyalty_GetActiveAsync_WithAmbientTenant_ReturnsOnlyOwnTenant()
    {
        await SeedAsync(new LoyaltyRewards(new TenantId(TenantA), Guid.NewGuid()));
        await SeedAsync(new LoyaltyRewards(new TenantId(TenantB), Guid.NewGuid()));

        var result = await LoyaltySut().GetActiveAsync();

        _ = result.Should().HaveCount(1);
        _ = result.Should().OnlyContain(r => r.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task Loyalty_ReadPaths_NoAmbientTenant_PreserveOldBehavior()
    {
        await SeedAsync(new LoyaltyRewards(new TenantId(TenantA), Guid.NewGuid()));
        await SeedAsync(new LoyaltyRewards(new TenantId(TenantB), Guid.NewGuid()));
        _tenantProvider.SetTenant(Guid.Empty); // background job — no ambient tenant

        var result = await LoyaltySut().GetActiveAsync();

        _ = result.Should().HaveCount(2);
    }
}
