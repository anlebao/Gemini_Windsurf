using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.CustomerContext;

/// <summary>
/// Customer Context CC-W1 (SRS_Customer_Context_Greeting_v1.0 §7.1–7.2, §11):
/// - INV-01: tên chỉ hiện khi NameSource ∈ {Customer, StaffConfirmed}
/// - FR-NM-2: không suy xưng hô từ tên/giới tính
/// - INV-02: tenant isolation
/// - FR-CX-2/4: card gồm đơn gần nhất; không dữ liệu → null (empty state)
/// </summary>
public class CustomerContextServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Product1 = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public CustomerContextServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<CustomerPreferenceService>();
        services.AddScoped<IPreferenceLabelService, PreferenceLabelService>();
        services.AddScoped<IIncidentService, IncidentService>();
        services.AddScoped<RecommendationService>();
        services.AddScoped<ICustomerContextService, CustomerContextService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    private async Task<Guid> SeedCustomerAsync(
        Guid tenantId,
        string fullName,
        string? preferredName = null,
        string? salutation = null,
        CustomerNameSource? source = null)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var customer = new Customer(new TenantId(tenantId), fullName, "0900000000");
        if (preferredName is not null)
            customer.SetPreferredName(preferredName, salutation, source ?? CustomerNameSource.Customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task SeedOrderAsync(Guid tenantId, Guid customerId, string note, decimal amount = 25000m)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var order = Order.Create(Guid.NewGuid(), new TenantId(tenantId), customerId, new List<OrderItem>());
        order.SetOrderType("TAKEAWAY");
        var item = OrderItem.Create(Guid.NewGuid(), new TenantId(tenantId), order.Id, Product1, 1, amount, "Bạc xỉu", 0.1m);
        if (!string.IsNullOrWhiteSpace(note))
            item.UpdateItemNotes(note, null);
        db.Orders.Add(order);
        db.OrderItems.Add(item);
        await db.SaveChangesAsync();
    }

    [Fact(DisplayName = "CC-W1 (INV-01): NameSource=Imported KHÔNG được hiển thị tên")]
    public async Task Name_NotShown_WhenSourceIsImported()
    {
        var id = await SeedCustomerAsync(TenantA, "Nguyễn Văn Hùng", "Hùng", "anh", CustomerNameSource.Imported);

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var ctx = await svc.GetContextAsync(TenantA, id, null);

        Assert.NotNull(ctx);
        Assert.False(ctx!.NameConfirmed);
        // INV-01 chỉ chặn TÊN: xưng hô do nhân viên đặt vẫn dùng được ("Anh"), tên thì không.
        Assert.Equal("Anh", ctx.DisplayName);
        Assert.DoesNotContain("Hùng", ctx.DisplayName);
    }

    [Fact(DisplayName = "CC-W1 (INV-01): NameSource=Customer hiển thị 'Anh Hùng'")]
    public async Task Name_Shown_WhenSourceIsCustomer()
    {
        var id = await SeedCustomerAsync(TenantA, "Nguyễn Văn Hùng", "Hùng", "anh", CustomerNameSource.Customer);

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var ctx = await svc.GetContextAsync(TenantA, id, null);

        Assert.NotNull(ctx);
        Assert.True(ctx!.NameConfirmed);
        Assert.Equal("Anh Hùng", ctx.DisplayName);
    }

    [Fact(DisplayName = "CC-W1 (FR-NM-2): không suy xưng hô/giới tính từ tên đầy đủ")]
    public async Task Salutation_NotInferredFromFullName()
    {
        var id = await SeedCustomerAsync(TenantA, "Trần Thị Lan");

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var ctx = await svc.GetContextAsync(TenantA, id, null);

        Assert.NotNull(ctx);
        Assert.False(ctx!.NameConfirmed);
        Assert.Equal("Anh/Chị", ctx.DisplayName);
        Assert.Null(ctx.Salutation);
    }

    [Fact(DisplayName = "CC-W1 (FR-CX-4): không có khách → null (empty state, không dữ liệu giả)")]
    public async Task NoCustomer_ReturnsNull()
    {
        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        Assert.Null(await svc.GetContextAsync(TenantA, Guid.NewGuid(), null));
        Assert.Null(await svc.GetContextAsync(TenantA, null, null));
    }

    [Fact(DisplayName = "CC-W1 (INV-02): khách tenant B không lộ sang tenant A")]
    public async Task Context_IsTenantScoped()
    {
        var idInB = await SeedCustomerAsync(TenantB, "Khách Shop B", "Bình", "anh", CustomerNameSource.Customer);

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        Assert.Null(await svc.GetContextAsync(TenantA, idInB, null));
    }

    [Fact(DisplayName = "CC-W1 (FR-CX-2): card có số đơn + món của đơn gần nhất")]
    public async Task Card_ShowsOrderCountAndRecentItems()
    {
        var id = await SeedCustomerAsync(TenantA, "Lê Hùng", "Hùng", "anh", CustomerNameSource.Customer);
        await SeedOrderAsync(TenantA, id, "ít đá");
        await SeedOrderAsync(TenantA, id, "ít đường");

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var ctx = await svc.GetContextAsync(TenantA, id, null);

        Assert.NotNull(ctx);
        Assert.Equal(2, ctx!.OrderCount);
        Assert.Equal(2, ctx.RecentOrders.Count);
        Assert.Contains(ctx.RecentOrders, o => o.ItemSummaries.Any(s => s.Contains("Bạc xỉu")));
        Assert.Contains(ctx.RecentOrders, o => o.ItemSummaries.Any(s => s.Contains("ít đường")));
    }

    [Fact(DisplayName = "CC-W1 (FR-NM-4): nhân viên đặt cách gọi → StaffConfirmed → hiển thị")]
    public async Task SetName_StaffConfirmed_ThenDisplayed()
    {
        var id = await SeedCustomerAsync(TenantA, "Phạm Thị Lan");

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var staffId = Guid.NewGuid();

        var ok = await svc.SetNameAsync(TenantA, id, "Lan", "chị", staffId);
        Assert.True(ok);

        var ctx = await svc.GetContextAsync(TenantA, id, null);
        Assert.NotNull(ctx);
        Assert.True(ctx!.NameConfirmed);
        Assert.Equal("Chị Lan", ctx.DisplayName);
    }

    [Fact(DisplayName = "CC-W1 (FR-NM-6): xoá danh xưng → không còn hiển thị tên")]
    public async Task ClearName_HidesName()
    {
        var id = await SeedCustomerAsync(TenantA, "Đỗ Hùng", "Hùng", "anh", CustomerNameSource.Customer);

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var customer = await db.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == id);
        customer.ClearPreferredName();
        await db.SaveChangesAsync();

        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var ctx = await svc.GetContextAsync(TenantA, id, null);

        Assert.NotNull(ctx);
        Assert.False(ctx!.NameConfirmed);
        Assert.Equal("Anh/Chị", ctx.DisplayName);
    }

    [Fact(DisplayName = "CC-W1: tìm khách theo tên, chỉ trong tenant hiện tại")]
    public async Task Search_FindsByName_WithinTenant()
    {
        await SeedCustomerAsync(TenantA, "Võ Minh Hùng");
        await SeedCustomerAsync(TenantB, "Võ Minh Hùng B");

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();
        var results = await svc.SearchAsync(TenantA, "Hùng");

        Assert.Single(results);
        Assert.Equal("Võ Minh Hùng", results[0].FullName);
    }
}
