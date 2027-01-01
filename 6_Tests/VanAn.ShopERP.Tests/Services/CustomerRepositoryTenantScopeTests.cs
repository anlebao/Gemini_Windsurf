using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// QC BUG-1 (cross-tenant leak): ShopERPDbContext (SQLite) KHÔNG có global
/// TenantId filter — CustomerRepository phải tự scope theo ITenantProvider.
/// Verify: mọi read path chỉ trả rows của ambient tenant khi HasTenant=true;
/// giữ hành vi cũ (đọc toàn DB) khi HasTenant=false (background jobs).
/// </summary>
public class CustomerRepositoryTenantScopeTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly TestTenantProvider _tenantProvider = new(TenantA);

    public CustomerRepositoryTenantScopeTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton<ITenantProvider>(_tenantProvider);
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<ICustomerRepository>(sp => new CustomerRepository(
            sp.GetRequiredService<ShopERPDbContext>(), sp.GetRequiredService<ITenantProvider>()));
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

    private async Task<Customer> SeedAsync(Guid tenantId, string phone = "0900000000")
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var customer = new Customer(new TenantId(tenantId), $"Khách {Guid.NewGuid():N}"[..24], phone);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private ICustomerRepository Sut()
    {
        var scope = _sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ICustomerRepository>();
    }

    [Fact]
    public async Task GetAllActiveAsync_WithAmbientTenant_ReturnsOnlyOwnTenant()
    {
        _ = await SeedAsync(TenantA);
        _ = await SeedAsync(TenantA);
        _ = await SeedAsync(TenantB);

        var result = await Sut().GetAllActiveAsync();

        _ = result.Should().HaveCount(2);
        _ = result.Should().OnlyContain(c => c.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task GetByIdAsync_CrossTenantId_ReturnsNull()
    {
        var foreign = await SeedAsync(TenantB);

        var result = await Sut().GetByIdAsync(foreign.Id);

        _ = result.Should().BeNull();
    }

    [Fact]
    public async Task GetByIdAsync_OwnTenant_ReturnsCustomer()
    {
        var own = await SeedAsync(TenantA);

        var result = await Sut().GetByIdAsync(own.Id);

        _ = result.Should().NotBeNull();
        _ = result!.Id.Should().Be(own.Id);
    }

    [Fact]
    public async Task GetBySegmentAsync_WithAmbientTenant_ExcludesOtherTenant()
    {
        _ = await SeedAsync(TenantA);
        _ = await SeedAsync(TenantB);

        var result = await Sut().GetBySegmentAsync(new CustomerSegmentCriteria());

        _ = result.Should().HaveCount(1);
        _ = result.Should().OnlyContain(c => c.TenantId.Value == TenantA);
    }

    [Fact]
    public async Task GetByPhoneAsync_CrossTenantHash_ReturnsNull()
    {
        _ = await SeedAsync(TenantB, phone: "0912345678");

        var result = await Sut().GetByPhoneAsync("0912345678");

        _ = result.Should().BeNull();
    }

    [Fact]
    public async Task ReadPaths_NoAmbientTenant_PreserveOldBehavior()
    {
        _ = await SeedAsync(TenantA);
        _ = await SeedAsync(TenantB);
        _tenantProvider.SetTenant(Guid.Empty); // background job — no ambient tenant

        var sut = Sut();
        var all = await sut.GetAllActiveAsync();
        var bySegment = await sut.GetBySegmentAsync(new CustomerSegmentCriteria());

        _ = all.Should().HaveCount(2);
        _ = bySegment.Should().HaveCount(2);
    }
}
