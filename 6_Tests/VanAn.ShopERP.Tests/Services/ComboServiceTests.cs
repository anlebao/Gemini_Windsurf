using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// BREAKFAST COMBO MVP — BC1 (SRS docs/specs/SRS_Breakfast_Combo_MVP_v1.0, task_bc1 T1–T14).
/// ComboService — ledger gói suất ăn trả trước trên ShopERP SQLite.
/// - redeem atomic trên SQLite THẬT (T4 — không InMemory provider khác, vì optimistic
///   concurrency SQLite yếu hơn PG FOR UPDATE)
/// - idempotency theo IdempotencyKey (T5) + PurchaseOrderId (T9/T13)
/// - snapshot điều khoản lúc mua (T8), merge re-point CustomerCombos.CustomerId (T14)
/// </summary>
public class ComboServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Product1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid PosUser1 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid PosUser2 = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly TestTenantProvider _tenant;

    public ComboServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        _tenant = new TestTenantProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(_tenant);
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IComboService, ComboService>();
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

    // ---------- helpers ----------

    private IComboService NewService(out ShopERPDbContext db)
    {
        var scope = _sp.CreateScope();
        db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return scope.ServiceProvider.GetRequiredService<IComboService>();
    }

    private async Task<CustomerCombo> SeedActiveComboAsync(int units = 5, int? expiryDays = null, Guid? tenantId = null)
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("Combo sáng 5", Product1, units, 100_000m, null, expiryDays);
        var customerId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var combo = await svc.CreatePurchaseAsync(template.Id, customerId, orderId);
        await svc.ActivateAfterPaymentAsync(orderId);
        return combo;
    }

    private async Task SeedProductAsync(Guid tenantId)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var p = new Product(new TenantId(tenantId), "Bánh mì pate", 25_000m, "Đồ ăn");
        db.Products.Add(p);
        await db.SaveChangesAsync();
    }

    // ---------- T1: Redeem bình thường ----------

    [Fact(DisplayName = "T1: Redeem trừ 1 suất, ghi redemption log, tạo order flag PaidByComboId đúng món template")]
    public async Task T1_Redeem_DecrementsBalance_CreatesOrder()
    {
        await SeedProductAsync(TenantA);
        var combo = await SeedActiveComboAsync(units: 5);
        var svc = NewService(out var db);

        var result = await svc.RedeemAsync(combo.AccessCode, units: 1, PosUser1, "key-t1");

        Assert.Equal(4, result.UnitsRemaining);
        var redemption = await db.ComboRedemptions.SingleAsync(r => r.CustomerComboId == combo.Id);
        Assert.Equal(1, redemption.Units);
        Assert.Equal(PosUser1, redemption.PosUserId);
        var order = await db.Orders.SingleAsync(o => o.Id == result.OrderId);
        Assert.Equal(combo.Id, order.PaidByComboId);
        Assert.Equal("pos", order.SourceType);
        Assert.Equal("Paid", order.PaymentStatus);
        var item = await db.OrderItems.SingleAsync(i => i.OrderId == order.Id);
        Assert.Equal(Product1, item.ProductId);
        Assert.Equal(0m, item.UnitPrice); // đã trả trước — order giá trị 0
    }

    // ---------- T2: Số dư 0 ----------

    [Fact(DisplayName = "T2: Redeem khi hết suất → từ chối, không âm, không order")]
    public async Task T2_Redeem_ZeroBalance_Rejected()
    {
        var combo = await SeedActiveComboAsync(units: 1);
        var svc = NewService(out var db);
        await svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t2a");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t2b"));

        var reloaded = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(0, reloaded.UnitsRemaining);
        Assert.True(reloaded.UnitsRemaining >= 0);
        Assert.Empty(await db.Orders.Where(o => o.PaidByComboId == combo.Id && o.Id != Guid.Empty).Skip(1).ToListAsync());
    }

    // ---------- T3: Thẻ Locked / Expired / sai tenant ----------

    [Fact(DisplayName = "T3a: Thẻ bị khoá → redeem từ chối")]
    public async Task T3a_Redeem_Locked_Rejected()
    {
        var combo = await SeedActiveComboAsync();
        var svc = NewService(out _);
        await svc.LockCardAsync(combo.Id);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t3a"));
        Assert.Contains("khoá", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "T3b: Thẻ quá hạn → redeem từ chối + status Expired")]
    public async Task T3b_Redeem_Expired_Rejected()
    {
        var combo = await SeedActiveComboAsync(units: 3, expiryDays: 1);
        // dịch ExpiresAt về quá khứ trực tiếp DB (test quyền kiểm soát thời gian)
        using (var scope = _sp.CreateScope())
        {
            var dbs = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
            await dbs.CustomerCombos.Where(c => c.Id == combo.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddDays(-1)));
        }
        var svc = NewService(out var db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t3b"));

        var reloaded = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(CustomerComboStatus.Expired, reloaded.Status);
    }

    [Fact(DisplayName = "T3c: Quét thẻ tenant khác → không tìm thấy (tenant isolation)")]
    public async Task T3c_Redeem_CrossTenant_Rejected()
    {
        var combo = await SeedActiveComboAsync();
        _tenant.SetTenant(TenantB); // POS đang scope tenant B
        var svc = NewService(out _);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t3c"));
    }

    // ---------- T4: Concurrent redeem suất cuối ----------

    [Fact(DisplayName = "T4: 2 task redeem song song suất cuối — đúng 1 thắng, số dư = 0 không âm")]
    public async Task T4_ConcurrentRedeem_LastUnit_OnlyOneWins()
    {
        var combo = await SeedActiveComboAsync(units: 1);

        var t1 = Task.Run(async () =>
        {
            var s = NewService(out _);
            return await s.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t4-1");
        });
        var t2 = Task.Run(async () =>
        {
            var s = NewService(out _);
            return await s.RedeemAsync(combo.AccessCode, 1, PosUser2, "key-t4-2");
        });

        var results = await Task.WhenAll(t1, t2).ContinueWith(t =>
        {
            var ok = new List<ComboRedeemResult>();
            foreach (var task in new[] { t1, t2 })
            {
                if (task.Status == TaskStatus.RanToCompletion) ok.Add(task.Result);
            }
            return ok;
        });

        Assert.Single(results); // đúng 1 thắng
        Assert.Equal(0, results[0].UnitsRemaining);
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var reloaded = await db.CustomerCombos.SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(0, reloaded.UnitsRemaining);
        Assert.Equal(CustomerComboStatus.Exhausted, reloaded.Status);
        Assert.Equal(1, await db.ComboRedemptions.CountAsync(r => r.CustomerComboId == combo.Id && r.Units > 0));
    }

    // ---------- T5: Retry cùng IdempotencyKey ----------

    [Fact(DisplayName = "T5: Retry cùng IdempotencyKey → trả kết quả cũ, redemption chỉ 1 dòng")]
    public async Task T5_Redeem_SameIdempotencyKey_ReturnsPrior()
    {
        var combo = await SeedActiveComboAsync(units: 5);
        var svc = NewService(out var db);

        var r1 = await svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t5");
        var r2 = await svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t5");

        Assert.Equal(r1.RedemptionId, r2.RedemptionId);
        Assert.Equal(r1.OrderId, r2.OrderId);
        Assert.Equal(1, await db.ComboRedemptions.CountAsync(r => r.CustomerComboId == combo.Id && r.Units > 0));
        var reloaded = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(4, reloaded.UnitsRemaining); // trừ 1 lần duy nhất
    }

    // ---------- T6/T7: Reverse ----------

    [Fact(DisplayName = "T6: ReverseLast hoàn 1 suất; gọi lần 2 → từ chối")]
    public async Task T6_Reverse_RestoresUnit_OnlyOnce()
    {
        var combo = await SeedActiveComboAsync(units: 5);
        var svc = NewService(out var db);
        await svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t6");

        await svc.ReverseLastRedemptionAsync(combo.Id, PosUser1);

        var reloaded = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(5, reloaded.UnitsRemaining);
        var redemption = await db.ComboRedemptions.SingleAsync(r => r.CustomerComboId == combo.Id && r.Units > 0);
        Assert.True(redemption.IsReversed);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ReverseLastRedemptionAsync(combo.Id, PosUser1));
    }

    [Fact(DisplayName = "T7: Reverse redemption của người khác → từ chối (chỉ cùng phiên/người quét)")]
    public async Task T7_Reverse_OtherUser_Rejected()
    {
        var combo = await SeedActiveComboAsync(units: 5);
        var svc = NewService(out _);
        await svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t7");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ReverseLastRedemptionAsync(combo.Id, PosUser2));
    }

    // ---------- T8: Snapshot điều khoản ----------

    [Fact(DisplayName = "T8: Sửa template sau khi đã bán → từ chối; snapshot CustomerCombo giữ nguyên")]
    public async Task T8_TemplateEditAfterSale_SnapshotPreserved()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("Combo sáng 5", Product1, 5, 100_000m, null, 30);
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid());

        // snapshot giữ giá trị lúc mua
        Assert.Equal("Combo sáng 5", combo.TemplateName);
        Assert.Equal(5, combo.TotalUnits);
        Assert.Equal(100_000m, combo.PaidPrice);

        // đã bán → không cho sửa điều khoản, chỉ ẩn/ngừng bán
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.UpdateTemplateAsync(template.Id, "Combo 10 suất", Product1, 10, 50_000m, null, null));
        await svc.SetTemplateActiveAsync(template.Id, false); // ngừng bán — được phép
    }

    // ---------- T9/T13: Activation idempotent ----------

    [Fact(DisplayName = "T9: ActivateAfterPayment gọi 2 lần (retry) → combo active 1 lần, redeem được")]
    public async Task T9_Activate_Twice_Idempotent()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var orderId = Guid.NewGuid();
        await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), orderId);

        var first = await svc.ActivateAfterPaymentAsync(orderId);
        var second = await svc.ActivateAfterPaymentAsync(orderId);

        Assert.True(first);
        Assert.False(second); // lần 2 no-op
        _ = NewService(out var dbx);
        var combo = await dbx.CustomerCombos.SingleAsync(c => c.PurchaseOrderId == orderId);
        Assert.Equal(CustomerComboStatus.Active, combo.Status);
    }

    [Fact(DisplayName = "T13: Activation từ Tingee webhook event VÀ manual confirm — cùng ActivateAfterPayment → 1 combo active")]
    public async Task T13_DualActivationPath_Converges()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var orderId = Guid.NewGuid();
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), orderId);

        // mô phỏng 2 trigger (Tingee OrderPaymentConfirmed + manual POS confirm) — cả 2 gọi cùng API
        await svc.ActivateAfterPaymentAsync(orderId); // trigger A
        await svc.ActivateAfterPaymentAsync(orderId); // trigger B

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Equal(1, await db.CustomerCombos.CountAsync(c => c.PurchaseOrderId == orderId));
        var reloaded = await db.CustomerCombos.SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(CustomerComboStatus.Active, reloaded.Status);
        // redeem hoạt động sau khi active
        var result = await svc.RedeemAsync(combo.AccessCode, 1, PosUser1, "key-t13");
        Assert.Equal(4, result.UnitsRemaining);
    }

    // ---------- T10: MaxSales ----------

    [Fact(DisplayName = "T10: MaxSales=1, purchase lần 2 → từ chối")]
    public async Task T10_MaxSales_Enforced()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, maxSales: 1, null);

        await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid()); // suất bán #1

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid()));
    }

    // ---------- T11: ReissueCard ----------

    [Fact(DisplayName = "T11: ReissueCard → mã mới redeem được, mã cũ từ chối, số dư giữ nguyên")]
    public async Task T11_ReissueCard_OldCodeDead()
    {
        var combo = await SeedActiveComboAsync(units: 5);
        var svc = NewService(out _);
        var oldCode = combo.AccessCode;

        var reissued = await svc.ReissueCardAsync(combo.Id);
        Assert.NotEqual(oldCode, reissued.AccessCode);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            svc.RedeemAsync(oldCode, 1, PosUser1, "key-t11-old"));

        var result = await svc.RedeemAsync(reissued.AccessCode, 1, PosUser1, "key-t11-new");
        Assert.Equal(4, result.UnitsRemaining);
    }

    // ---------- T12: Guest purchase ----------

    [Fact(DisplayName = "T12: Purchase gắn guest CustomerId → combo tạo đúng chủ")]
    public async Task T12_Purchase_GuestCustomer()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var guestCustomerId = Guid.NewGuid(); // stub guest, chưa login
        var combo = await svc.CreatePurchaseAsync(template.Id, guestCustomerId, Guid.NewGuid());

        Assert.Equal(guestCustomerId, combo.CustomerId);
        Assert.Equal(CustomerComboStatus.Pending, combo.Status); // chờ thanh toán
    }

    // ---------- T14: Merge re-point ----------

    [Fact(DisplayName = "T14: Guest-stub merge → CustomerCombos.CustomerId re-point sang login customer")]
    public async Task T14_Merge_RepointsCustomerCombos()
    {
        var svc = NewService(out var db);
        var deviceId = Guid.NewGuid();

        // login customer (social) + guest stub cùng device
        var login = new Customer(new TenantId(TenantA), "Nguyễn A", "0901234567");
        login.UpdateCustomerDetails("Nguyễn A", "0901234567", null, "Bronze", deviceId, true);
        var stub = new Customer(new TenantId(TenantA), "Khách lẻ", "N/A");
        stub.UpdateCustomerDetails("Khách lẻ", "N/A", null, "Bronze", deviceId, true);
        stub.MarkAsGuestStub();
        db.Customers.AddRange(login, stub);
        await db.SaveChangesAsync();

        // stub đã mua combo (guest checkout)
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var combo = await svc.CreatePurchaseAsync(template.Id, stub.Id, Guid.NewGuid());

        // merge trên cùng context (ShopERP scope — IVanAnDbContext = ShopERPDbContext)
        var merge = new CustomerMergeService(
            new CustomerRepository(db),
            new FakeLoyaltyRewardsService(db),
            db,
            NullLogger<CustomerMergeService>.Instance);
        await merge.MergeDeviceStubsIntoLoginAsync(login.Id, deviceId);

        var reloaded = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(login.Id, reloaded.CustomerId);
    }

    /// <summary>Minimal ILoyaltyRewardsService backed by ShopERPDbContext (clone pattern từ VanAn.Core.Tests).</summary>
    private sealed class FakeLoyaltyRewardsService(ShopERPDbContext db) : ILoyaltyRewardsService
    {
        public async Task<LoyaltyRewards> GetOrCreateCustomerRewardsAsync(Guid customerId, TenantId tenantId)
        {
            var r = await db.LoyaltyRewards.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.CustomerId == customerId && x.TenantId == tenantId);
            if (r == null)
            {
                r = new LoyaltyRewards(tenantId, customerId);
                db.LoyaltyRewards.Add(r);
                await db.SaveChangesAsync();
            }
            return r;
        }
        public async Task<LoyaltyRewards?> GetCustomerRewardsAsync(Guid customerId)
            => await db.LoyaltyRewards.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.CustomerId == customerId);
        public Task<bool> AddPointsAsync(Guid customerId, Guid tenantId, int points, string reason) => Task.FromResult(true);
        public Task<bool> SubtractPointsAsync(Guid customerId, Guid tenantId, int points, string reason) => Task.FromResult(true);
        public Task<List<LoyaltyRewards>> GetAllRewardsAsync() => Task.FromResult(new List<LoyaltyRewards>());
        public Task<bool> UpdateHistoryAsync(Guid customerId, string historyEntry) => Task.FromResult(true);
        public Task<bool> ActivateCustomerAsync(Guid customerId) => Task.FromResult(true);
    }
}
