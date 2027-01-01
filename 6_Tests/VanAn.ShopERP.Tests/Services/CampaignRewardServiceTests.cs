using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Crm;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// CRM-4 — CampaignRewardService trên SQLite THẬT (precedent VenueSlotServiceTests):
/// - Points path → ILoyaltyRewardsService.AddPointsAsync với tenant + số điểm đúng
/// - Voucher path → RedemptionRecord Source="Campaign"/Fulfilled/PointsSpent=0 + voucher "CMP-XXXXXXXX" + recipient.VoucherId
/// - Catalog item missing/unavailable → null, không throw, không ghi DB
/// - Không reward → null, không side-effect
/// </summary>
public class CampaignRewardServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly TestTenantProvider _tenant;
    private readonly Mock<ILoyaltyRewardsService> _loyalty = new();

    public CampaignRewardServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        _tenant = new TestTenantProvider();
        _loyalty.Setup(x => x.AddPointsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ITenantProvider>(_tenant);
        services.AddSingleton(_loyalty.Object);
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<IRedemptionRepository, RedemptionRepository>();
        services.AddScoped<ICampaignRewardService, CampaignRewardService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose() { _sp.Dispose(); _connection.Dispose(); }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid Current = TenantA;
        public Guid TenantId => Current;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) => Current = tenantId;
    }

    private ICampaignRewardService NewService()
    {
        var scope = _sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ICampaignRewardService>();
    }

    private async Task<RedemptionCatalogItem> SeedItemAsync(bool active = true, int? stock = null, int voucherExpiryDays = 30)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var item = new RedemptionCatalogItem(new TenantId(TenantA), "Voucher giảm 20k", 100);
        item.UpdateDetails("Voucher giảm 20k", null, null, 100, stock, null, voucherExpiryDays);
        if (!active) item.Deactivate();
        db.RedemptionCatalogItems.Add(item);
        await db.SaveChangesAsync();
        return item;
    }

    private static (PromoCampaign Campaign, PromoCampaignRecipient Recipient) NewCampaignRecipient(
        Guid customerId, string? rewardType = null, int? points = null, Guid? catalogItemId = null)
    {
        var tenantId = new TenantId(TenantA);
        var campaign = new PromoCampaign(tenantId, "Khuyến mãi cuối tuần", "Giảm 20% hôm nay", null, 1, null);
        if (rewardType is not null)
            campaign.ConfigureReward(rewardType, points, catalogItemId);
        var recipient = new PromoCampaignRecipient(tenantId, campaign.Id, customerId);
        return (campaign, recipient);
    }

    // ---------- null / no reward ----------

    [Fact]
    public async Task Grant_NoRewardConfigured_ReturnsNull_NoSideEffects()
    {
        var svc = NewService();
        var customerId = Guid.NewGuid();
        var (campaign, recipient) = NewCampaignRecipient(customerId);

        var result = await svc.GrantRewardAsync(campaign, recipient);

        Assert.Null(result);
        _loyalty.Verify(x => x.AddPointsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<string>()), Times.Never);
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Empty(await db.Vouchers.ToListAsync());
        Assert.Empty(await db.RedemptionRecords.ToListAsync());
    }

    // ---------- Points ----------

    [Fact]
    public async Task Grant_Points_CallsAddPointsAsync()
    {
        var svc = NewService();
        var customerId = Guid.NewGuid();
        var (campaign, recipient) = NewCampaignRecipient(customerId, "Points", points: 50);

        var result = await svc.GrantRewardAsync(campaign, recipient);

        Assert.Null(result); // points path issues no voucher
        _loyalty.Verify(x => x.AddPointsAsync(
            customerId, TenantA, 50, It.Is<string>(s => s.Contains("Chiến dịch"))), Times.Once);
    }

    // ---------- Voucher ----------

    [Fact]
    public async Task Grant_Voucher_CreatesFulfilledCampaignRecordAndVoucher()
    {
        var svc = NewService();
        var item = await SeedItemAsync(voucherExpiryDays: 45);
        var customerId = Guid.NewGuid();
        var (campaign, recipient) = NewCampaignRecipient(customerId, "Voucher", catalogItemId: item.Id);

        var voucherId = await svc.GrantRewardAsync(campaign, recipient);

        Assert.NotNull(voucherId);
        Assert.Equal(voucherId, recipient.VoucherId); // AttachVoucher on tracked entity

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        var voucher = await db.Vouchers.AsNoTracking().SingleAsync(v => v.Id == voucherId);
        Assert.StartsWith("CMP-", voucher.VoucherCode);
        Assert.Equal(12, voucher.VoucherCode.Length); // "CMP-" + 8 chars
        Assert.Equal(customerId, voucher.CustomerId);
        Assert.Equal("Active", voucher.Status);
        Assert.True(voucher.ExpiresAt > DateTime.UtcNow.AddDays(44));

        var record = await db.RedemptionRecords.AsNoTracking().SingleAsync(r => r.Id == voucher.RedemptionRecordId);
        Assert.Equal("Campaign", record.Source);
        Assert.Equal("Fulfilled", record.Status);
        Assert.Equal(0, record.PointsSpent);
        Assert.Equal(campaign.Id, record.PromoCampaignId);
        Assert.Equal(voucher.Id, record.VoucherId);
    }

    [Fact]
    public async Task Grant_Voucher_ItemNotFound_ReturnsNull_NoThrow()
    {
        var svc = NewService();
        var (campaign, recipient) = NewCampaignRecipient(Guid.NewGuid(), "Voucher", catalogItemId: Guid.NewGuid());

        var result = await svc.GrantRewardAsync(campaign, recipient);

        Assert.Null(result);
        Assert.Null(recipient.VoucherId);
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Empty(await db.Vouchers.ToListAsync());
    }

    [Fact]
    public async Task Grant_Voucher_ItemUnavailable_ReturnsNull_NoThrow()
    {
        var svc = NewService();
        var item = await SeedItemAsync(active: false);
        var (campaign, recipient) = NewCampaignRecipient(Guid.NewGuid(), "Voucher", catalogItemId: item.Id);

        var result = await svc.GrantRewardAsync(campaign, recipient);

        Assert.Null(result);
        Assert.Null(recipient.VoucherId);
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Empty(await db.Vouchers.ToListAsync());
        Assert.Empty(await db.RedemptionRecords.ToListAsync());
    }

    [Fact]
    public async Task Grant_Voucher_CodeFormat_MatchesExpectedCharset()
    {
        var svc = NewService();
        var item = await SeedItemAsync();
        var (campaign, recipient) = NewCampaignRecipient(Guid.NewGuid(), "Voucher", catalogItemId: item.Id);

        var voucherId = await svc.GrantRewardAsync(campaign, recipient);

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var voucher = await db.Vouchers.AsNoTracking().SingleAsync(v => v.Id == voucherId);
        Assert.Matches(@"^CMP-[A-Z0-9]{8}$", voucher.VoucherCode);
    }
}
