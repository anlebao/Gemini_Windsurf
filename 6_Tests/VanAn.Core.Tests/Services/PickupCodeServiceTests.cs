using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Tests.Services;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (SRS D1): mã lấy đồ per-tenant per-day — application layer.
/// Test: sequence A001→A002, reset theo ngày, cô lập tenant, idempotent theo order,
/// concurrency (2 luồng cùng lúc → mã khác nhau, không trùng).
/// SQLite in-memory (pattern DataSyncSubscriberTenantSafetyTests — OnModelCreating chạy đủ).
/// </summary>
public class PickupCodeServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _rootSp;

    public PickupCodeServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();

        var efServiceProvider = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var tenantProvider = new TestTenantProvider();
        services.AddSingleton<ITenantProvider>(tenantProvider);
        services.AddDbContext<VanAnDbContext>(opt =>
            opt.UseInternalServiceProvider(efServiceProvider)
               .UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<VanAnDbContext>());
        services.AddScoped<IPickupCodeService, PickupCodeService>();
        _rootSp = services.BuildServiceProvider();

        using (var scope = _rootSp.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<VanAnDbContext>().Database.EnsureCreated();
        }
    }

    public void Dispose()
    {
        _rootSp.Dispose();
        _connection.Dispose();
    }

    private IPickupCodeService NewService(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IPickupCodeService>();

    [Fact(DisplayName = "W3-1: mã đầu tiên của tenant/ngày = A001")]
    public async Task First_Code_Is_A001()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var code = await svc.GetOrCreateCodeAsync(TenantA, Guid.NewGuid());
        Assert.Equal("A001", code);
    }

    [Fact(DisplayName = "W3-1: mã thứ 2 cùng tenant/ngày = A002 (tăng dần)")]
    public async Task Second_Code_Increments()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var c1 = await svc.GetOrCreateCodeAsync(TenantA, Guid.NewGuid());
        var c2 = await svc.GetOrCreateCodeAsync(TenantA, Guid.NewGuid());
        Assert.Equal("A001", c1);
        Assert.Equal("A002", c2);
    }

    [Fact(DisplayName = "W3-1: ngày mới → counter reset về A001")]
    public async Task Day_Reset()
    {
        // Chèn counter của NGÀY HÔM QUA → service hôm nay phải bắt đầu A001
        using (var scope = _rootSp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
            db.PickupCodeCounters.Add(new PickupCodeCounterEntity(
                new TenantId(TenantA),
                DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd"),
                42));
            await db.SaveChangesAsync();
        }

        using var scope2 = _rootSp.CreateScope();
        var svc = NewService(scope2);
        var code = await svc.GetOrCreateCodeAsync(TenantA, Guid.NewGuid());
        Assert.Equal("A001", code);
    }

    [Fact(DisplayName = "W3-1: tenant khác cô lập — vẫn A001")]
    public async Task Tenant_Isolation()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        _ = await svc.GetOrCreateCodeAsync(TenantA, Guid.NewGuid());
        _ = await svc.GetOrCreateCodeAsync(TenantA, Guid.NewGuid());
        var codeB = await svc.GetOrCreateCodeAsync(TenantB, Guid.NewGuid());
        Assert.Equal("A001", codeB);
    }

    [Fact(DisplayName = "W3-1: cùng orderId gọi lại → cùng mã (idempotent)")]
    public async Task Same_Order_Idempotent()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var orderId = Guid.NewGuid();
        var c1 = await svc.GetOrCreateCodeAsync(TenantA, orderId);
        var c2 = await svc.GetOrCreateCodeAsync(TenantA, orderId);
        Assert.Equal(c1, c2);
        Assert.Equal("A001", c1);
    }

    [Fact(DisplayName = "W3-1: GetCodeByOrderIdAsync round-trip + không lộ tenant khác")]
    public async Task Get_By_OrderId_Roundtrip()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var orderId = Guid.NewGuid();
        _ = await svc.GetOrCreateCodeAsync(TenantA, orderId);
        var code = await svc.GetCodeByOrderIdAsync(orderId);
        Assert.Equal("A001", code);
        Assert.Null(await svc.GetCodeByOrderIdAsync(Guid.NewGuid()));
    }

    [Fact(DisplayName = "W3-1: 5 luồng đồng thời → 5 mã khác nhau (race-safe)")]
    public async Task Concurrent_Generation_Distinct()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var orderIds = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();

        var codes = await Task.WhenAll(orderIds.Select(id => svc.GetOrCreateCodeAsync(TenantA, id)));

        Assert.Equal(5, codes.Distinct().Count());
        Assert.Contains("A001", codes);
        Assert.Contains("A005", codes);
    }

    // ── FR-S3: ETA phút bếp chọn trên board → Pickup Ticket ──

    [Fact(DisplayName = "FR-S3: GetEtaByOrderIdAsync — null khi chưa set, trả phút sau SetEtaMinutes")]
    public async Task Eta_Roundtrip()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var orderId = Guid.NewGuid();
        _ = await svc.GetOrCreateCodeAsync(TenantA, orderId);

        Assert.Null(await svc.GetEtaByOrderIdAsync(orderId)); // chưa set
        Assert.Null(await svc.GetEtaByOrderIdAsync(Guid.NewGuid())); // order không tồn tại

        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var record = await db.PickupCodeRecords.IgnoreQueryFilters().FirstAsync(r => r.Id == orderId);
        record.SetEtaMinutes(10);
        await db.SaveChangesAsync();

        Assert.Equal(10, await svc.GetEtaByOrderIdAsync(orderId));
    }

    [Fact(DisplayName = "FR-S3: SetEtaMinutes idempotent — set lại ghi đè; minutes<=0 bỏ qua")]
    public async Task Eta_Set_Overwrites()
    {
        using var scope = _rootSp.CreateScope();
        var svc = NewService(scope);
        var orderId = Guid.NewGuid();
        _ = await svc.GetOrCreateCodeAsync(TenantA, orderId);
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var record = await db.PickupCodeRecords.IgnoreQueryFilters().FirstAsync(r => r.Id == orderId);

        record.SetEtaMinutes(5);
        record.SetEtaMinutes(15); // đổi ETA
        record.SetEtaMinutes(0);  // bỏ qua — giữ 15
        await db.SaveChangesAsync();

        Assert.Equal(15, await svc.GetEtaByOrderIdAsync(orderId));
    }
}

/// <summary>Test tenant provider — SetTenant để query filter áp đúng tenant.</summary>
internal sealed class TestTenantProvider : ITenantProvider
{
    private Guid _tenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid TenantId => _tenantId;
    public string? CurrentUser => "test";
    public bool HasTenant => _tenantId != Guid.Empty;
    public void SetTenant(Guid tenantId) => _tenantId = tenantId;
}