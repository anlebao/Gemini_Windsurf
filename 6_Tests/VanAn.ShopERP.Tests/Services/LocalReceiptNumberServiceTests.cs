using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// PA-10 (FR-9): LocalReceiptNumberService — cấp số "RC-&lt;cellcode&gt;-&lt;seq&gt;" gap-free
/// trên cell SQLite. No-op khi Cell:Code trống (non-cell deploy giữ nguyên hành vi cũ).
/// </summary>
public class LocalReceiptNumberServiceTests : IDisposable
{
    private static readonly TenantId Tenant = new(Guid.Parse("00000000-0000-0000-0000-0000000000CE"));
    private readonly SqliteConnection _connection;
    private readonly ShopERPDbContext _db;

    public LocalReceiptNumberServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<ShopERPDbContext>()
            .UseSqlite(_connection)
            .Options;
        _db = new ShopERPDbContext(options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private static LocalReceiptNumberService CreateService(ShopERPDbContext db, string? cellCode = "drill-610143")
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Cell:Code"] = cellCode })
            .Build();
        return new LocalReceiptNumberService(db, cfg, NullLogger<LocalReceiptNumberService>.Instance);
    }

    private static Order CreateOrder()
    {
        var item = OrderItem.Create(Guid.NewGuid(), Tenant, Guid.NewGuid(), Guid.NewGuid(), 1, 100_000m, "Test");
        return Order.Create(Guid.NewGuid(), Tenant, null, [item]);
    }

    [Fact]
    public async Task Stage_FirstReceipt_AssignsRcCellcode000001()
    {
        var sut = CreateService(_db);
        var order = CreateOrder();

        var number = await sut.StageReceiptNumberAsync(order);

        number.Should().Be("RC-drill-610143-000001");
        order.LocalReceiptNumber.Should().Be("RC-drill-610143-000001");
    }

    [Fact]
    public async Task Stage_ConsecutiveReceipts_IncrementWithoutGap()
    {
        var sut = CreateService(_db);

        var n1 = await sut.StageReceiptNumberAsync(CreateOrder());
        await _db.SaveChangesAsync();
        var n2 = await sut.StageReceiptNumberAsync(CreateOrder());
        await _db.SaveChangesAsync();
        var n3 = await sut.StageReceiptNumberAsync(CreateOrder());

        n1.Should().Be("RC-drill-610143-000001");
        n2.Should().Be("RC-drill-610143-000002");
        n3.Should().Be("RC-drill-610143-000003");
    }

    [Fact]
    public async Task Stage_RolledBackSave_DoesNotConsumeNumber()
    {
        // Gap-free invariant: nếu caller KHÔNG SaveChanges (order write rollback),
        // sequence không bị consume — caller tiếp theo vẫn nhận số đó.
        var sut = CreateService(_db);
        var staged = await sut.StageReceiptNumberAsync(CreateOrder());
        staged.Should().Be("RC-drill-610143-000001");

        // Simulate rollback: fresh context (staged seq increment discarded).
        await using var db2 = NewContext();
        var sut2 = CreateService(db2);
        var again = await sut2.StageReceiptNumberAsync(CreateOrder());
        again.Should().Be("RC-drill-610143-000001", "the rolled-back stage must not have consumed a number");
    }

    [Fact]
    public async Task Stage_AlreadyNumberedOrder_ReturnsExistingNumber()
    {
        var sut = CreateService(_db);
        var order = CreateOrder();
        order.AssignLocalReceiptNumber("RC-drill-610143-000099");

        var number = await sut.StageReceiptNumberAsync(order);

        number.Should().Be("RC-drill-610143-000099");
        order.LocalReceiptNumber.Should().Be("RC-drill-610143-000099");
    }

    [Fact]
    public async Task Stage_NoCellCodeConfigured_NoOp()
    {
        var sut = CreateService(_db, cellCode: null);
        var order = CreateOrder();

        var number = await sut.StageReceiptNumberAsync(order);

        number.Should().BeNull();
        order.LocalReceiptNumber.Should().BeNull();
        sut.CellCode.Should().BeNullOrEmpty();
    }

    private ShopERPDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<ShopERPDbContext>()
            .UseSqlite(_connection)
            .Options;
        return new ShopERPDbContext(options);
    }
}
