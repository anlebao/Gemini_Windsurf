using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// CAFE TAKE-AWAY W2 — PickupCodeStoreService (ShopERP app-layer SQLite):
/// lưu/đọc mã lấy đồ theo orderId (NATS payload PickupCode từ W3-1 Gateway).
/// Raw DDL idempotent (pattern metering) — tránh EF migration drift.
/// </summary>
public class PickupCodeStoreServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PickupCodeStoreServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddDbContext<ShopERPDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<PickupCodeStoreService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose() { _sp.Dispose(); _connection.Dispose(); }

    private PickupCodeStoreService Svc(IServiceScope s) => s.ServiceProvider.GetRequiredService<PickupCodeStoreService>();

    [Fact(DisplayName = "W2: lưu + đọc mã lấy đồ theo orderId round-trip")]
    public async Task Save_And_Get_Roundtrip()
    {
        using var scope = _sp.CreateScope();
        var svc = Svc(scope);
        var orderId = Guid.NewGuid();
        await svc.UpsertAsync(orderId, "A042");
        Assert.Equal("A042", await svc.GetAsync(orderId));
        Assert.Null(await svc.GetAsync(Guid.NewGuid()));
    }

    [Fact(DisplayName = "W2: upsert idempotent — cùng order lưu lại giữ mã cũ")]
    public async Task Upsert_Idempotent()
    {
        using var scope = _sp.CreateScope();
        var svc = Svc(scope);
        var orderId = Guid.NewGuid();
        await svc.UpsertAsync(orderId, "A001");
        await svc.UpsertAsync(orderId, "A999"); // payload trùng/retry — không đè
        Assert.Equal("A001", await svc.GetAsync(orderId));
    }

    [Fact(DisplayName = "W2: aging calc — quá prep-time ×1 vàng, ×2 đỏ, trong hạn bình thường")]
    public void Aging_Levels()
    {
        Assert.Equal("normal", KitchenAgingHelper.AgingLevel(TimeSpan.FromMinutes(3), prepMinutes: 10));
        Assert.Equal("warn", KitchenAgingHelper.AgingLevel(TimeSpan.FromMinutes(12), prepMinutes: 10));
        Assert.Equal("critical", KitchenAgingHelper.AgingLevel(TimeSpan.FromMinutes(21), prepMinutes: 10));
    }
}