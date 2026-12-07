using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Tests.DataSyncSubscriberTests;

/// <summary>
/// PA-10 — central ingest of cell-issued local receipts:
///   1. OrderPaymentStatusChanged carrying localReceiptNumber → order.LocalReceiptNumber set on PG
///      + CellReceipts mirror row upserted (dedup on redelivery)
///   2. Legacy event without receipt fields → status sync only, no CellReceipt row
/// Reconcile (receipt ↔ accounting voucher) covered by CellReceiptReconcileServiceTests.
/// </summary>
public class DataSyncSubscriberLocalReceiptTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000AA");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _rootSp;
    private readonly TestTenantProvider _tenantProvider;

    public DataSyncSubscriberLocalReceiptTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();

        var efServiceProvider = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        var services = new ServiceCollection();
        _tenantProvider = new TestTenantProvider();
        services.AddSingleton<ITenantProvider>(_tenantProvider);
        services.AddDbContext<VanAnDbContext>(opt =>
            opt.UseInternalServiceProvider(efServiceProvider)
               .UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<VanAnDbContext>());
        _rootSp = services.BuildServiceProvider();

        using var scope = _rootSp.CreateScope();
        scope.ServiceProvider.GetRequiredService<VanAnDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _rootSp.Dispose();
        _connection.Dispose();
    }

    private (IServiceScope scope, IVanAnDbContext dbContext) CreateScope()
    {
        var scope = _rootSp.CreateScope();
        return (scope, scope.ServiceProvider.GetRequiredService<IVanAnDbContext>());
    }

    private static DataSyncSubscriber CreateSubscriber()
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        return new DataSyncSubscriber(
            serviceProvider: null!,
            configuration: config,
            logger: new Mock<ILogger<DataSyncSubscriber>>().Object);
    }

    private static JsonElement ParseJson(string json) => JsonSerializer.Deserialize<JsonElement>(json)!;

    private async Task<Order> SeedOrderAsync(IVanAnDbContext db)
    {
        // OrderItem.Product navigation → EF convention FK ProductId → Products.Id — seed Product trước.
        var tenant = new TenantId(TenantA);
        var product = new Product(tenant, "Sản phẩm test", "Test", 100_000m, "Nhóm test");
        db.Products.Add(product);
        var orderId = Guid.NewGuid();
        var item = OrderItem.Create(Guid.NewGuid(), tenant, orderId, product.Id, 1, 100_000m, product.Name);
        var order = Order.Create(orderId, tenant, null, [item]);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    [Fact(DisplayName = "PA-10: payment event mang localReceiptNumber → order number set + CellReceipt row")]
    public async Task PaymentStatus_WithReceiptNumber_MirrorsToCellReceipts()
    {
        var (scope, db) = CreateScope();
        _tenantProvider.SetTenant(TenantA);
        var order = await SeedOrderAsync(db);
        var subscriber = CreateSubscriber();

        var json = $$"""
        {"orderId":"{{order.Id}}","tenantId":"{{TenantA}}","paymentStatus":"Paid",
         "localReceiptNumber":"RC-drill-610143-000042","cellCode":"drill-610143",
         "timestamp":"2026-12-08T00:00:00Z"}
        """;

        await subscriber.SyncPaymentStatusAsync(ParseJson(json), db, scope.ServiceProvider, CancellationToken.None);

        var reloaded = await db.Orders.IgnoreQueryFilters().FirstAsync(o => o.Id == order.Id);
        reloaded.PaymentStatus.Should().Be("Paid");
        reloaded.LocalReceiptNumber.Should().Be("RC-drill-610143-000042");

        var receipt = await db.CellReceipts.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.OrderId == order.Id);
        receipt.Should().NotBeNull();
        receipt!.CellCode.Should().Be("drill-610143");
        receipt.LocalReceiptNumber.Should().Be("RC-drill-610143-000042");
        receipt.TenantId.Should().Be(TenantA);
        receipt.AccountingEntryId.Should().BeNull("link voucher do reconcile service xử lý, không phải ingest");
    }

    [Fact(DisplayName = "PA-10: redelivery cùng receipt → vẫn 1 CellReceipt row (dedup)")]
    public async Task PaymentStatus_Redelivery_DedupesCellReceipt()
    {
        var (scope, db) = CreateScope();
        _tenantProvider.SetTenant(TenantA);
        var order = await SeedOrderAsync(db);
        var subscriber = CreateSubscriber();

        var json = $$"""
        {"orderId":"{{order.Id}}","tenantId":"{{TenantA}}","paymentStatus":"Paid",
         "localReceiptNumber":"RC-drill-610143-000007","cellCode":"drill-610143",
         "timestamp":"2026-12-08T00:00:00Z"}
        """;

        await subscriber.SyncPaymentStatusAsync(ParseJson(json), db, scope.ServiceProvider, CancellationToken.None);
        await subscriber.SyncPaymentStatusAsync(ParseJson(json), db, scope.ServiceProvider, CancellationToken.None);

        var count = await db.CellReceipts.IgnoreQueryFilters()
            .CountAsync(r => r.LocalReceiptNumber == "RC-drill-610143-000007");
        count.Should().Be(1);
    }

    [Fact(DisplayName = "PA-10: event không mang receipt (legacy/central order) → sync status, 0 CellReceipt row")]
    public async Task PaymentStatus_WithoutReceiptNumber_NoMirrorRow()
    {
        var (scope, db) = CreateScope();
        _tenantProvider.SetTenant(TenantA);
        var order = await SeedOrderAsync(db);
        var subscriber = CreateSubscriber();

        var json = $$"""
        {"orderId":"{{order.Id}}","tenantId":"{{TenantA}}","paymentStatus":"Paid",
         "timestamp":"2026-12-08T00:00:00Z"}
        """;

        await subscriber.SyncPaymentStatusAsync(ParseJson(json), db, scope.ServiceProvider, CancellationToken.None);

        var reloaded = await db.Orders.IgnoreQueryFilters().FirstAsync(o => o.Id == order.Id);
        reloaded.PaymentStatus.Should().Be("Paid");
        (await db.CellReceipts.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }
}
