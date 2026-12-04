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
/// Customer Context CC-W2 (SRS §7.3, §11):
/// - INV-05: dedupe 4 giờ / identity
/// - FR-VS-5: chuẩn hoá biển số
/// - FR-VS-4: "lần thứ N" loại Inferred
/// - INV-06: biển số không suy ra danh xưng
/// - INV-02: tenant isolation
/// </summary>
public class VisitRecorderTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateTime FixedTime = new(2026, 12, 2, 3, 15, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public VisitRecorderTests()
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
        services.AddScoped<IVisitRecorder, VisitRecorder>();
        services.AddScoped<IVisitNotifier, NullVisitNotifier>();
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

    private async Task<Guid> SeedCustomerAsync(Guid tenantId, string fullName, string? preferred = null)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var customer = new Customer(new TenantId(tenantId), fullName, "0900000000");
        if (preferred is not null)
            customer.SetPreferredName(preferred, "anh", CustomerNameSource.Customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    [Fact(DisplayName = "CC-W2 (INV-05): 5 lần ghi trong cùng cửa sổ 4h → chỉ 1 visit")]
    public async Task Record_SameWindow_OnlyOneVisit()
    {
        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();

        var created = 0;
        for (var i = 0; i < 5; i++)
        {
            if (await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
                    plate: "59X1-12345", occurredAtUtc: FixedTime))
                created++;
        }

        Assert.Equal(1, created);

        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Equal(1, await db.StoreVisitEvents.IgnoreQueryFilters().CountAsync());
    }

    [Fact(DisplayName = "CC-W2 (FR-VS-5): 3 biến thể biển số → cùng khoá chuẩn hoá")]
    public void Normalize_ThreeVariants_SameKey()
    {
        Assert.Equal("59X112345", PlateNormalizer.Normalize("59X1-123.45"));
        Assert.Equal("59X112345", PlateNormalizer.Normalize("59x1 12345"));
        Assert.Equal("59X112345", PlateNormalizer.Normalize("59-X1.123.45"));
        Assert.Null(PlateNormalizer.Normalize("   "));
    }

    [Fact(DisplayName = "CC-W2 (FR-VS-4): 'lần thứ N' loại visit Inferred")]
    public async Task VisitCount_ExcludesInferred()
    {
        var customerId = await SeedCustomerAsync(TenantA, "Lê Hùng", "Hùng");

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        await recorder.RecordAsync(TenantA, VisitSource.Qr, VisitConfidence.Confirmed,
            customerId: customerId, occurredAtUtc: FixedTime);
        await recorder.RecordAsync(TenantA, VisitSource.Pos, VisitConfidence.Confirmed,
            customerId: customerId, occurredAtUtc: FixedTime.AddHours(5));
        await recorder.RecordAsync(TenantA, VisitSource.Geofence, VisitConfidence.Inferred,
            customerId: customerId, occurredAtUtc: FixedTime.AddHours(9));

        var ctx = await svc.GetContextAsync(TenantA, customerId, null);

        Assert.NotNull(ctx);
        Assert.Equal(2, ctx!.VisitCount);
    }

    [Fact(DisplayName = "CC-W2 (FR-VS-6): visit biển số không gắn CustomerId (bí danh)")]
    public async Task PlateVisit_HasNoCustomerId()
    {
        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", occurredAtUtc: FixedTime);

        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Null(visit.CustomerId);
        Assert.Equal("59X112345", visit.PlateNormalized);
    }

    [Fact(DisplayName = "CC-W2 (INV-06): tra biển số chưa gán → không hiện tên")]
    public async Task Plate_DoesNotDriveNameDisplay()
    {
        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", occurredAtUtc: FixedTime);

        var ctx = await svc.GetContextAsync(TenantA, null, null, "59X1-12345");

        Assert.NotNull(ctx);
        Assert.Equal("pseudonymous", ctx!.Confidence);
        Assert.False(ctx.NameConfirmed);
        Assert.Equal("Anh/Chị", ctx.DisplayName);
        Assert.Equal(1, ctx.VisitCount);
    }

    [Fact(DisplayName = "CC-W2 (FR-VS-4): gán khách cho xe → lần sau tra biển số hiện đúng tên")]
    public async Task AssignCustomer_LinksLatestVehicleVisit()
    {
        var customerId = await SeedCustomerAsync(TenantA, "Nguyễn Văn Hùng", "Hùng");

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", occurredAtUtc: FixedTime);

        var ok = await svc.AssignCustomerAsync(TenantA, "59x1 12345", customerId);
        Assert.True(ok);

        var ctx = await svc.GetContextAsync(TenantA, null, null, "59X1-12345");
        Assert.NotNull(ctx);
        Assert.Equal("confirmed", ctx!.Confidence);
        Assert.True(ctx.NameConfirmed);
        Assert.Equal("Anh Hùng", ctx.DisplayName);
    }

    [Fact(DisplayName = "CC-W2 (INV-02): visit tenant B không lộ sang tenant A")]
    public async Task Visit_IsTenantScoped()
    {
        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        await recorder.RecordAsync(TenantB, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-99999", occurredAtUtc: FixedTime);

        Assert.Null(await svc.GetContextAsync(TenantA, null, null, "59X1-99999"));
    }

    [Fact(DisplayName = "CC-W2: gán khách không thuộc tenant → false")]
    public async Task AssignCustomer_RejectsForeignCustomer()
    {
        var customerInB = await SeedCustomerAsync(TenantB, "Khách Shop B", "Bình");

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var svc = scope.ServiceProvider.GetRequiredService<ICustomerContextService>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", occurredAtUtc: FixedTime);

        Assert.False(await svc.AssignCustomerAsync(TenantA, "59X1-12345", customerInB));
    }
}
