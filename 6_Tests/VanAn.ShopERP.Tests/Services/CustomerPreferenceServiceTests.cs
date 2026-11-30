using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// CAFE TAKE-AWAY W4 (SRS §12, FR-PM1/PM2/PM5, D8): CustomerPreferenceService —
/// trích xuất note mới nhất theo từng món từ OrderItem.Notes (deterministic, không LLM v1).
/// - per-product latest note (đơn gần nhất thắng)
/// - D8: note rỗng không xoá memory; confidence mờ sau 2 đơn liên tiếp không-note
/// - Privacy: cross-tenant không lộ (query filter tenant)
/// </summary>
public class CustomerPreferenceServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Product1 = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public CustomerPreferenceServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        // ITenantProvider — query filter IMustHaveTenant (OrderItem) cần tenant context
        services.AddSingleton<ITenantProvider>(new TestTenantProviderW4());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<CustomerPreferenceService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose() { _sp.Dispose(); _connection.Dispose(); }

    private sealed class TestTenantProviderW4 : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    private async Task SeedOrderAsync(string deviceId, Guid tenantId, string? note1, DateTime created, int itemQty = 1)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var order = Order.Create(Guid.NewGuid(), new TenantId(tenantId), null, new List<OrderItem>());
        order.SetCustomerDeviceId(deviceId);
        order.SetOrderType("TAKEAWAY");
        order.UpdateOrderStatus(new OrderStatusId("completed"));
        // Order.Create không nhận items — tạo OrderItem riêng
        var item = OrderItem.Create(Guid.NewGuid(), new TenantId(tenantId), order.Id, Product1, itemQty, 25000m, "Cà phê sữa", 0.1m);
        if (!string.IsNullOrWhiteSpace(note1)) item.UpdateItemNotes(note1, null);
        db.Orders.Add(order);
        db.OrderItems.Add(item);
        await db.SaveChangesAsync();
        // set CreatedAt sau (Create set UtcNow)
        var o = await db.Orders.FirstAsync(o => o.Id == order.Id);
        typeof(Order).GetProperty("CreatedAt")?.SetValue(o, created); // domain setter protected — reflection cho test
        await db.SaveChangesAsync();
    }

    [Fact(DisplayName = "W4: trích xuất note mới nhất theo món — đơn gần nhất thắng")]
    public async Task Latest_Note_Wins()
    {
        await SeedOrderAsync("dev-1", TenantA, "ít cà phê", DateTime.UtcNow.AddDays(-2));
        await SeedOrderAsync("dev-1", TenantA, "ít đường, ít đá", DateTime.UtcNow.AddDays(-1));

        using (var check = _sp.CreateScope())
        {
            var db2 = check.ServiceProvider.GetRequiredService<ShopERPDbContext>();
            Assert.Equal(2, await db2.Orders.CountAsync());
            Assert.Equal(2, await db2.OrderItems.CountAsync());
        }

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CustomerPreferenceService>();
        var prefs = await svc.GetPreferencesAsync(TenantA, deviceId: "dev-1");

        var p = Assert.Single(prefs);
        Assert.Equal(Product1, p.ProductId);
        Assert.Equal("ít đường, ít đá", p.LatestNote);
        Assert.Equal(2, p.OrderCount);
    }

    [Fact(DisplayName = "W4 (D8): note rỗng ở đơn gần nhất → giữ memory cũ nhưng confidence mờ")]
    public async Task Empty_Note_Decays_Confidence()
    {
        await SeedOrderAsync("dev-1", TenantA, "ít cà phê", DateTime.UtcNow.AddDays(-3));
        await SeedOrderAsync("dev-1", TenantA, null, DateTime.UtcNow.AddDays(-2)); // không-note
        await SeedOrderAsync("dev-1", TenantA, null, DateTime.UtcNow.AddDays(-1)); // không-note

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CustomerPreferenceService>();
        var prefs = await svc.GetPreferencesAsync(TenantA, deviceId: "dev-1");

        var p = Assert.Single(prefs);
        Assert.Equal("ít cà phê", p.LatestNote); // memory giữ (D8: note rỗng không xoá)
        Assert.Equal("low", p.Confidence);      // mờ sau 2 đơn liên tiếp không-note
    }

    [Fact(DisplayName = "W4 (FR-PM5): cross-tenant không lộ memory")]
    public async Task Cross_Tenant_Isolation()
    {
        await SeedOrderAsync("dev-1", TenantA, "ít cà phê", DateTime.UtcNow.AddDays(-1));

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CustomerPreferenceService>();
        var prefsB = await svc.GetPreferencesAsync(TenantB, deviceId: "dev-1");

        Assert.Empty(prefsB);
    }

    // ── W4-4 (FR-PM3): seller banner + staff confirm — vòng lặp tự học khép kín ──

    private async Task<Guid> SeedOrderReturningItemAsync(string deviceId, Guid tenantId, string? note, DateTime created)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var order = Order.Create(Guid.NewGuid(), new TenantId(tenantId), null, new List<OrderItem>());
        order.SetCustomerDeviceId(deviceId);
        order.SetOrderType("TAKEAWAY");
        var item = OrderItem.Create(Guid.NewGuid(), new TenantId(tenantId), order.Id, Product1, 1, 25000m, "Cà phê sữa", 0.1m);
        if (!string.IsNullOrWhiteSpace(note)) item.UpdateItemNotes(note, null);
        db.Orders.Add(order);
        db.OrderItems.Add(item);
        await db.SaveChangesAsync();
        var o = await db.Orders.FirstAsync(o => o.Id == order.Id);
        typeof(Order).GetProperty("CreatedAt")?.SetValue(o, created);
        await db.SaveChangesAsync();
        return item.Id;
    }

    [Fact(DisplayName = "W4-4 (FR-PM3): staff confirm copy note → OrderItem.Notes đơn hiện tại")]
    public async Task Confirm_Preference_Note_Writes_Item_Notes()
    {
        var itemId = await SeedOrderReturningItemAsync("dev-1", TenantA, null, DateTime.UtcNow);

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CustomerPreferenceService>();
        await svc.ConfirmPreferenceNoteAsync(itemId, "ít cà phê");

        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var item = await db.OrderItems.FirstAsync(i => i.Id == itemId);
        Assert.Equal("ít cà phê", item.ItemNoteText);
    }

    [Fact(DisplayName = "W4-4 (FR-PM3): confirmed note → memory cho lần sau (vòng lặp khép kín)")]
    public async Task Confirmed_Note_Becomes_Next_Memory()
    {
        await SeedOrderAsync("dev-1", TenantA, "ít cà phê", DateTime.UtcNow.AddDays(-2));
        var newItemId = await SeedOrderReturningItemAsync("dev-1", TenantA, null, DateTime.UtcNow);

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CustomerPreferenceService>();
        await svc.ConfirmPreferenceNoteAsync(newItemId, "ít cà phê");

        // đơn mới giờ CÓ note → memory lần sau vẫn "ít cà phê" (tự duy trì, không LLM)
        var prefs = await svc.GetPreferencesAsync(TenantA, deviceId: "dev-1");
        var p = Assert.Single(prefs);
        Assert.Equal("ít cà phê", p.LatestNote);
        Assert.Equal("high", p.Confidence); // đơn gần nhất có note → confidence refresh
    }

    [Fact(DisplayName = "W4-4 (FR-PM3): matcher map đúng item trong đơn với preference")]
    public void Preference_Matcher_Maps_Items()
    {
        var items = new List<(Guid ItemId, Guid ProductId, string Name, string? ExistingNote)>
        {
            (Guid.NewGuid(), Product1, "Cà phê sữa", null),
            (Guid.NewGuid(), Guid.NewGuid(), "Trà đào", null),
        };
        var prefs = new List<CustomerPreferenceDto>
        {
            new() { ProductId = Product1, ProductName = "Cà phê sữa", LatestNote = "ít cà phê", OrderCount = 5, Confidence = "high" },
        };

        var matches = PreferenceHintMatcher.Match(items, prefs);

        var m = Assert.Single(matches);
        Assert.Equal(items[0].ItemId, m.ItemId);
        Assert.Equal("ít cà phê", m.Note);
        Assert.Equal("high", m.Confidence);
    }

    [Fact(DisplayName = "W4-4 (FR-PM3): item đã có note → matcher bỏ qua (không ghi đè note khách vừa ghi)")]
    public void Preference_Matcher_Skips_Items_With_Existing_Note()
    {
        var items = new List<(Guid ItemId, Guid ProductId, string Name, string? ExistingNote)>
        {
            (Guid.NewGuid(), Product1, "Cà phê sữa", "nhiều đá"),
        };
        var prefs = new List<CustomerPreferenceDto>
        {
            new() { ProductId = Product1, ProductName = "Cà phê sữa", LatestNote = "ít cà phê", OrderCount = 5 },
        };

        var matches = PreferenceHintMatcher.Match(items, prefs);

        Assert.Empty(matches);
    }

    [Fact(DisplayName = "W4-4 (FR-PM3): số đơn của khách tại tenant → badge 'đơn #N'")]
    public async Task Customer_Order_Count()
    {
        await SeedOrderAsync("dev-1", TenantA, "ít cà phê", DateTime.UtcNow.AddDays(-2));
        await SeedOrderAsync("dev-1", TenantA, null, DateTime.UtcNow.AddDays(-1));
        await SeedOrderAsync("dev-khac", TenantA, "x", DateTime.UtcNow.AddDays(-1)); // khách khác — không tính

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CustomerPreferenceService>();
        var count = await svc.CountOrdersAsync(TenantA, deviceId: "dev-1");

        Assert.Equal(2, count); // chỉ đơn của dev-1 (đơn hiện tại đã trong DB → đếm luôn)
    }
}