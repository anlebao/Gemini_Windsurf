using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Controllers;

/// <summary>
/// BREAKFAST COMBO MVP — BC2 (task_bc2_ui §5.1, T15–T26).
/// CombosController — API trên ShopERP (public qua /shoperp/ YARP):
/// - POST /api/combo-purchases register-before-QR, idempotent theo orderId, paid-fallback (T15–T19)
/// - ExpirePendingAsync: pending TTL 24h → Expired + SoldCount-- (T20)
/// - GET /api/public/combos/{code} — số dư/hạn/status, KHÔNG lộ SĐT/địa chỉ (T21/T22)
/// - GET /api/customer/combos — X-Customer-Token isolation (T23)
/// - GET /api/public/combo-templates/{id} — inactive 404 / soldOut flag (T24)
/// - Redeem → order POS/kitchen cùng context (T25) · manual-confirm path (T26)
/// </summary>
public class CombosControllerTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Product1 = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly TestTenantProvider _tenant;
    private readonly FakeCustomerTokenService _tokens = new();

    public CombosControllerTests()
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
        services.AddScoped<ICustomerRepository>(
            sp => new CustomerRepository(sp.GetRequiredService<ShopERPDbContext>()));
        services.AddSingleton<ICustomerTokenService>(_tokens);
        services.AddSingleton<IShopFeatureSettingsService>(new FakeFeatureSettings());
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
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
        public bool HasTenant => Current != Guid.Empty;
        public void SetTenant(Guid tenantId) => Current = tenantId;
    }

    /// <summary>"tok-good-{guid}" → customerId; mọi token khác → null (401).</summary>
    private sealed class FakeCustomerTokenService : ICustomerTokenService
    {
        public string CreateToken(Guid customerId) => $"tok-good-{customerId}";
        public string CreateLongLivedToken(Guid customerId, int days) => CreateToken(customerId);
        public Guid? ValidateToken(string token)
            => token.StartsWith("tok-good-", StringComparison.Ordinal)
               && Guid.TryParse(token["tok-good-".Length..], out var id) ? id : null;
    }

    private sealed class FakeFeatureSettings(bool kitchenOpen = true) : IShopFeatureSettingsService
    {
        private readonly bool _open = kitchenOpen;
        public Task<bool> IsEnabledAsync(Guid tenantId, string toggleName, CancellationToken ct = default)
            => Task.FromResult(_open);
        public Task<ShopFeatureSettingsDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(new ShopFeatureSettingsDto());
        public Task<ShopFeatureSettingsDto> UpdateSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
            => Task.FromResult(settings);
    }

    // ---------- helpers ----------

    private CombosController NewController(out ShopERPDbContext db)
    {
        var scope = _sp.CreateScope();
        db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return new CombosController(
            db,
            scope.ServiceProvider.GetRequiredService<IComboService>(),
            _tokens,
            scope.ServiceProvider.GetRequiredService<IShopFeatureSettingsService>(),
            scope.ServiceProvider.GetRequiredService<IConfiguration>(),
            _tenant,
            NullLogger<CombosController>.Instance);
    }

    private IComboService NewService(out ShopERPDbContext db)
    {
        var scope = _sp.CreateScope();
        db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return scope.ServiceProvider.GetRequiredService<IComboService>();
    }

    private async Task<ComboTemplate> SeedTemplateAsync(int? maxSales = null)
    {
        var svc = NewService(out _);
        return await svc.CreateTemplateAsync("Combo sáng 5", Product1, 5, 100_000m, maxSales, null);
    }

    private async Task SeedPaidOrderAsync(Guid orderId)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var order = Order.Create(orderId, new TenantId(TenantA), Guid.NewGuid(), []);
        order.SetSourceType("checkout");
        order.ConfirmPayment("TXN-SEED", "transfer");
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    }

    private static CombosController.PurchaseResponse? ReadPurchase(IActionResult result)
        => (result as OkObjectResult)?.Value as CombosController.PurchaseResponse;

    // ---------- T15–T19: POST /api/combo-purchases ----------

    [Fact(DisplayName = "T15: POST /api/combo-purchases happy path → pending combo + accessCode + statusUrl, SoldCount+1")]
    public async Task T15_RegisterPurchase_HappyPath()
    {
        var template = await SeedTemplateAsync();
        var orderId = Guid.NewGuid();
        var ctl = NewController(out var db);

        var result = await ctl.RegisterPurchase(
            new CombosController.PurchaseRequest(template.Id, orderId, "Anh Bảo", "0901234567"));

        var dto = ReadPurchase(result);
        Assert.NotNull(dto);
        Assert.False(string.IsNullOrWhiteSpace(dto!.AccessCode));
        Assert.Contains($"/combo/{dto.AccessCode}", dto.StatusUrl);
        Assert.Equal("Pending", dto.Status, ignoreCase: true);

        var combo = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.PurchaseOrderId == orderId);
        Assert.Equal(CustomerComboStatus.Pending, combo.Status);
        Assert.Equal(dto.AccessCode, combo.AccessCode);
        // guest customer find-or-create theo phone
        Assert.NotEqual(Guid.Empty, combo.CustomerId);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == combo.CustomerId);
        Assert.Equal("0901234567", customer.PhoneNumber);
        // SoldCount++ ngay lúc đăng ký
        var t = await db.ComboTemplates.AsNoTracking().SingleAsync(x => x.Id == template.Id);
        Assert.Equal(1, t.SoldCount);
    }

    [Fact(DisplayName = "T16: POST 2 lần cùng orderId → cùng combo (idempotent), SoldCount chỉ +1")]
    public async Task T16_RegisterPurchase_IdempotentByOrder()
    {
        var template = await SeedTemplateAsync();
        var orderId = Guid.NewGuid();
        var ctl = NewController(out var db);

        var r1 = ReadPurchase(await ctl.RegisterPurchase(
            new CombosController.PurchaseRequest(template.Id, orderId, "A", "0901")));
        var r2 = ReadPurchase(await ctl.RegisterPurchase(
            new CombosController.PurchaseRequest(template.Id, orderId, "A", "0901")));

        Assert.Equal(r1!.AccessCode, r2!.AccessCode);
        Assert.Equal(1, await db.CustomerCombos.CountAsync(c => c.PurchaseOrderId == orderId));
        var t = await db.ComboTemplates.AsNoTracking().SingleAsync(x => x.Id == template.Id);
        Assert.Equal(1, t.SoldCount); // không +1 lần 2
    }

    [Fact(DisplayName = "T17: Template inactive / SoldCount=MaxSales → lỗi rõ, không tạo combo")]
    public async Task T17_RegisterPurchase_InactiveOrSoldOut_Rejected()
    {
        var svc = NewService(out var db);
        var inactive = await svc.CreateTemplateAsync("Off", Product1, 5, 100_000m, null, null);
        await svc.SetTemplateActiveAsync(inactive.Id, false);
        var soldOut = await svc.CreateTemplateAsync("Full", Product1, 5, 100_000m, maxSales: 1, null);
        await svc.CreatePurchaseAsync(soldOut.Id, Guid.NewGuid(), Guid.NewGuid()); // chiếm lượt duy nhất
        var ctl = NewController(out _);

        var r1 = await ctl.RegisterPurchase(new CombosController.PurchaseRequest(inactive.Id, Guid.NewGuid(), "A", "0901"));
        var r2 = await ctl.RegisterPurchase(new CombosController.PurchaseRequest(soldOut.Id, Guid.NewGuid(), "A", "0901"));

        Assert.IsType<NotFoundObjectResult>(r1);
        Assert.IsType<ConflictObjectResult>(r2);
        Assert.Equal(1, await db.CustomerCombos.CountAsync()); // chỉ combo đã seed
    }

    [Fact(DisplayName = "T18: 2 POST đồng thời template MaxSales=1 → đúng 1 thành công")]
    public async Task T18_RegisterPurchase_LastSlotRace()
    {
        var template = await SeedTemplateAsync(maxSales: 1);

        var t1 = Task.Run(async () =>
        {
            var c = NewController(out _);
            return await c.RegisterPurchase(new CombosController.PurchaseRequest(
                template.Id, Guid.NewGuid(), "A", "0901"));
        });
        var t2 = Task.Run(async () =>
        {
            var c = NewController(out _);
            return await c.RegisterPurchase(new CombosController.PurchaseRequest(
                template.Id, Guid.NewGuid(), "B", "0902"));
        });
        var results = await Task.WhenAll(t1, t2);
        var dbg = string.Join(" | ", results.Select(r =>
            r.GetType().Name + ":" + System.Text.Json.JsonSerializer.Serialize((r as ObjectResult)?.Value)));

        Assert.Single(results.OfType<OkObjectResult>());
        Assert.True(results.OfType<ConflictObjectResult>().Count() == 1, dbg);
        _ = NewService(out var db);
        Assert.Equal(1, await db.CustomerCombos.CountAsync());
    }

    [Fact(DisplayName = "T19: Order đã Paid trước đăng ký → purchase activate ngay (race Tingee webhook nhanh)")]
    public async Task T19_RegisterPurchase_OrderAlreadyPaid_Activates()
    {
        var template = await SeedTemplateAsync();
        var orderId = Guid.NewGuid();
        await SeedPaidOrderAsync(orderId);
        var ctl = NewController(out var db);

        var dto = ReadPurchase(await ctl.RegisterPurchase(
            new CombosController.PurchaseRequest(template.Id, orderId, "A", "0901")));

        Assert.Equal("Active", dto!.Status, ignoreCase: true);
        var combo = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.PurchaseOrderId == orderId);
        Assert.Equal(CustomerComboStatus.Active, combo.Status);
    }

    // ---------- T20: ExpirePendingAsync (pending TTL 24h) ----------

    [Fact(DisplayName = "T20: ExpirePending — pending >24h unpaid → Expired + SoldCount--; <24h giữ nguyên")]
    public async Task T20_ExpirePending_Ttl24h()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, maxSales: 2, null);
        var stale = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid());
        var fresh = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid());
        // AsNoTracking — ExecuteUpdate (SoldCount++) bypasses change tracker.
        Assert.Equal(2, (await db.ComboTemplates.AsNoTracking().SingleAsync(t => t.Id == template.Id)).SoldCount);

        // backdate stale.CreatedAt > 24h (test quyền kiểm soát thời gian, pattern T3b)
        await db.CustomerCombos.Where(c => c.Id == stale.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, DateTime.UtcNow.AddHours(-25)));

        var expired = await svc.ExpirePendingAsync(DateTime.UtcNow);

        Assert.Equal(1, expired);
        var reloaded = await db.CustomerCombos.AsNoTracking().ToListAsync();
        Assert.Equal(CustomerComboStatus.Expired, reloaded.Single(c => c.Id == stale.Id).Status);
        Assert.Equal(CustomerComboStatus.Pending, reloaded.Single(c => c.Id == fresh.Id).Status);
        Assert.Equal(1, (await db.ComboTemplates.AsNoTracking().SingleAsync(t => t.Id == template.Id)).SoldCount);
    }

    [Fact(DisplayName = "T20b: ExpirePending chạy trong ListTemplates/CreatePurchase (lazy) — lượt tự giải phóng")]
    public async Task T20b_ExpirePending_LazyInListAndCreate()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, maxSales: 1, null);
        var stale = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid());
        await db.CustomerCombos.Where(c => c.Id == stale.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, DateTime.UtcNow.AddHours(-25)));

        // purchase mới trên template hết lượt → expire trước → lượt giải phóng → thành công
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), Guid.NewGuid());
        Assert.NotNull(combo);
        Assert.Equal(CustomerComboStatus.Expired,
            (await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == stale.Id)).Status);
    }

    // ---------- T21/T22: GET /api/public/combos/{accessCode} ----------

    [Fact(DisplayName = "T21: Public status trả số dư/hạn/status/lần nhận gần — JSON KHÔNG có phone/address")]
    public async Task T21_PublicStatus_NoPii()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("Combo sáng", Product1, 5, 100_000m, null, 30);
        var customer = new Customer(new TenantId(TenantA), "Anh Bảo", "0901234567");
        customer.UpdateCustomerDetails("Anh Bảo", "0901234567", null, "Bronze", null, true);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var orderId = Guid.NewGuid();
        var combo = await svc.CreatePurchaseAsync(template.Id, customer.Id, orderId);
        await svc.ActivateAfterPaymentAsync(orderId);
        await svc.RedeemAsync(combo.AccessCode, 1, Guid.NewGuid(), "key-t21");

        var ctl = NewController(out _);
        var result = await ctl.GetPublicCombo(combo.AccessCode);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("\"unitsRemaining\":4", json);
        // System.Text.Json escapes non-ASCII → "sáng" serializes as sáng — match the key only.
        Assert.Contains("\"templateName\":\"Combo s", json);
        Assert.Contains("expiresAt", json);
        Assert.Contains("shopOpen", json);
        Assert.Contains("recentRedemptions", json);
        // PII leak guard — SĐT/địa chỉ khách không bao giờ trong payload
        Assert.DoesNotContain("0901234567", json);
        Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("address", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("posUserId", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "T22: Mã sai → 404; thẻ Locked → status locked không crash")]
    public async Task T22_PublicStatus_WrongCodeAndLocked()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var orderId = Guid.NewGuid();
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), orderId);
        await svc.ActivateAfterPaymentAsync(orderId);
        await svc.LockCardAsync(combo.Id);
        var ctl = NewController(out _);

        Assert.IsType<NotFoundObjectResult>(await ctl.GetPublicCombo("deadbeefdeadbeefdeadbeefdeadbeef"));

        var ok = Assert.IsType<OkObjectResult>(await ctl.GetPublicCombo(combo.AccessCode));
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("\"status\":\"locked\"", json);
    }

    // ---------- T23: GET /api/customer/combos ----------

    [Fact(DisplayName = "T23: /api/customer/combos — không token → 401; token đúng → chỉ combo của customer đó")]
    public async Task T23_MyCombos_TokenIsolation()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var mine = Guid.NewGuid();
        var other = Guid.NewGuid();
        var cMine = await svc.CreatePurchaseAsync(template.Id, mine, Guid.NewGuid());
        await svc.CreatePurchaseAsync(template.Id, other, Guid.NewGuid());
        var ctl = NewController(out _);

        Assert.IsType<UnauthorizedObjectResult>(await ctl.GetCustomerCombos(null));
        Assert.IsType<UnauthorizedObjectResult>(await ctl.GetCustomerCombos("tok-garbage"));

        var ok = Assert.IsType<OkObjectResult>(await ctl.GetCustomerCombos($"tok-good-{mine}"));
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains(cMine.AccessCode, json);
        Assert.Equal(1, System.Text.Json.JsonDocument.Parse(json).RootElement.GetArrayLength());
    }

    // ---------- T24: GET /api/public/combo-templates/{id} ----------

    [Fact(DisplayName = "T24: template inactive → 404; active hết lượt → available=false soldOut=true")]
    public async Task T24_PublicTemplate_InactiveAndSoldOut()
    {
        var svc = NewService(out _);
        var inactive = await svc.CreateTemplateAsync("Off", Product1, 5, 100_000m, null, null);
        await svc.SetTemplateActiveAsync(inactive.Id, false);
        var full = await svc.CreateTemplateAsync("Full", Product1, 5, 100_000m, maxSales: 1, null);
        await svc.CreatePurchaseAsync(full.Id, Guid.NewGuid(), Guid.NewGuid());
        var ctl = NewController(out _);

        Assert.IsType<NotFoundObjectResult>(await ctl.GetPublicTemplate(inactive.Id));

        var ok = Assert.IsType<OkObjectResult>(await ctl.GetPublicTemplate(full.Id));
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("\"available\":false", json);
        Assert.Contains("\"soldOut\":true", json);
    }

    [Fact(DisplayName = "T24b: /api/public/combo-templates — list chỉ template active còn lượt")]
    public async Task T24b_PublicTemplateList_OnlyAvailable()
    {
        var svc = NewService(out _);
        var active = await svc.CreateTemplateAsync("Active", Product1, 5, 100_000m, null, null);
        var inactive = await svc.CreateTemplateAsync("Off", Product1, 5, 100_000m, null, null);
        await svc.SetTemplateActiveAsync(inactive.Id, false);
        var full = await svc.CreateTemplateAsync("Full", Product1, 5, 100_000m, maxSales: 1, null);
        await svc.CreatePurchaseAsync(full.Id, Guid.NewGuid(), Guid.NewGuid());
        var ctl = NewController(out _);

        var ok = Assert.IsType<OkObjectResult>(await ctl.ListPublicTemplates());
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains(active.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(inactive.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(full.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- T25: Redeem → order trong POS/kitchen flow cùng context ----------

    [Fact(DisplayName = "T25: Redeem → Order PaidByComboId + Paid + item giá 0 — query được trong Orders cùng context")]
    public async Task T25_Redeem_OrderInPosFlow()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var orderId = Guid.NewGuid();
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), orderId);
        await svc.ActivateAfterPaymentAsync(orderId);

        var result = await svc.RedeemAsync(combo.AccessCode, 1, Guid.NewGuid(), "key-t25");

        // cùng DbContext POS/kitchen dùng — order nằm trong db.Orders, status Paid, giá 0
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .SingleAsync(o => o.Id == result.OrderId);
        Assert.Equal(combo.Id, order.PaidByComboId);
        Assert.Equal("Paid", order.PaymentStatus);
        Assert.Equal(Product1, order.Items.Single().ProductId);
        Assert.Equal(0m, order.Items.Single().UnitPrice);
        // không hiện trong backlog unpaid POS — paid ngay từ đầu
        Assert.Equal(0, await db.Orders.CountAsync(
            o => o.PaidByComboId == combo.Id && o.PaymentStatus != "Paid"));
    }

    // ---------- T26: manual-confirm path ----------

    [Fact(DisplayName = "T26: Manual path — ActivateAfterPaymentAsync sau ConfirmPaymentAsync giả lập → Pending→Active")]
    public async Task T26_ManualConfirm_Activates()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var orderId = Guid.NewGuid();
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), orderId);

        // giả lập hook Payment.razor: order paid in-proc → ActivateAfterPayment ngay sau
        var order = Order.Create(orderId, new TenantId(TenantA), Guid.NewGuid(), []);
        order.SetSourceType("checkout");
        db.Orders.Add(order);
        order.ConfirmPayment($"POS_cash_{orderId}", "cash");
        await db.SaveChangesAsync();
        await svc.ActivateAfterPaymentAsync(orderId); // = hook sau ConfirmPaymentAsync

        var reloaded = await db.CustomerCombos.AsNoTracking().SingleAsync(c => c.Id == combo.Id);
        Assert.Equal(CustomerComboStatus.Active, reloaded.Status);
    }

    // ---------- POS search/list ops (hỗ trợ /pos/combo-redeem + /pos/combos) ----------

    [Fact(DisplayName = "BC2-S1: SearchCombos theo accessCode / SĐT / tên khách — fallback nhập tay")]
    public async Task S1_SearchCombos_ByCodePhoneName()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var customer = new Customer(new TenantId(TenantA), "Anh Bảo", "0901234567");
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var combo = await svc.CreatePurchaseAsync(template.Id, customer.Id, Guid.NewGuid());

        var byCode = await svc.SearchCombosAsync(combo.AccessCode);
        Assert.Single(byCode);
        Assert.Equal("Anh Bảo", byCode[0].CustomerName);
        Assert.Equal("0901234567", byCode[0].CustomerPhone);

        var byPhone = await svc.SearchCombosAsync("0901");
        Assert.Single(byPhone);

        var byName = await svc.SearchCombosAsync("bảo");
        Assert.Single(byName);

        Assert.Empty(await svc.SearchCombosAsync("khong-co-gi"));
    }

    [Fact(DisplayName = "BC2-S2: ListCombos trả combo đã bán kèm tên/SĐT khách, mới nhất trước")]
    public async Task S2_ListCombos_WithCustomer()
    {
        var svc = NewService(out var db);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var c1 = new Customer(new TenantId(TenantA), "Anh A", "0901");
        var c2 = new Customer(new TenantId(TenantA), "Chị B", "0902");
        db.Customers.AddRange(c1, c2);
        await db.SaveChangesAsync();
        await svc.CreatePurchaseAsync(template.Id, c1.Id, Guid.NewGuid());
        await Task.Delay(5);
        await svc.CreatePurchaseAsync(template.Id, c2.Id, Guid.NewGuid());

        var list = await svc.ListCombosAsync();
        Assert.Equal(2, list.Count);
        Assert.Equal("Chị B", list[0].CustomerName); // mới nhất trước
        Assert.Equal("0901", list[1].CustomerPhone);
    }

    [Fact(DisplayName = "BC2-S3: FindByPurchaseOrder — hit/miss cho idempotency")]
    public async Task S3_FindByPurchaseOrder()
    {
        var svc = NewService(out _);
        var template = await svc.CreateTemplateAsync("C", Product1, 5, 100_000m, null, null);
        var orderId = Guid.NewGuid();
        Assert.Null(await svc.FindByPurchaseOrderAsync(orderId));
        var combo = await svc.CreatePurchaseAsync(template.Id, Guid.NewGuid(), orderId);
        Assert.Equal(combo.Id, (await svc.FindByPurchaseOrderAsync(orderId))!.Id);
    }

    // ---------- Regression: anonymous tenant (bug /combo-buy "Hết combo" trên prod) ----------

    [Fact(DisplayName = "T35: anonymous (no tenant claim) → public endpoints fallback Seed:TenantId")]
    public async Task T35_Anonymous_FallsBackToInstanceTenant()
    {
        var template = await SeedTemplateAsync();
        _tenant.Current = Guid.Empty; // anonymous request — không có tenant_id claim
        var ctl = NewController(out _);

        // Trước fix: TenantId=Empty → query trả rỗng → /combo-buy luôn "Hết combo".
        var ok = Assert.IsType<OkObjectResult>(await ctl.GetPublicTemplate(template.Id));
        Assert.Contains(template.Id.ToString(),
            System.Text.Json.JsonSerializer.Serialize(ok.Value), StringComparison.OrdinalIgnoreCase);

        var list = Assert.IsType<OkObjectResult>(await ctl.ListPublicTemplates());
        Assert.Contains(template.Id.ToString(),
            System.Text.Json.JsonSerializer.Serialize(list.Value), StringComparison.OrdinalIgnoreCase);

        var purchase = ReadPurchase(await ctl.RegisterPurchase(
            new CombosController.PurchaseRequest(template.Id, Guid.NewGuid(), "Khách", "0909")));
        Assert.NotNull(purchase);
        Assert.Equal(TenantA, _tenant.TenantId); // scope rơi về instance tenant (Seed:TenantId default)
    }
}
