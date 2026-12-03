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
/// CC-claim (2026-12-03): khách claim QR giữ xe → gắn CustomerId vào visit.
/// - Khớp theo VehicleSessionId trước, rồi biển số trong cửa sổ 4h, rồi tạo visit Qr mới
/// - Idempotent: cùng customer → no-op; customer khác → bỏ qua
/// - INV-02: tenant isolation
/// </summary>
public class VisitClaimHandlerTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateTime FixedTime = new(2026, 12, 3, 7, 30, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public VisitClaimHandlerTests()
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
        services.AddScoped<IVisitClaimHandler, VisitClaimHandler>();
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

    private static VehicleClaimedEvent Claim(
        Guid tenantId, Guid sessionId, Guid customerId, string? plate,
        DateTime? issuedAt = null) => new(
            tenantId, sessionId, customerId, plate,
            issuedAt ?? FixedTime, FixedTime.AddMinutes(5));

    [Fact(DisplayName = "CC-claim: khớp VehicleSessionId → gán khách + Confirmed")]
    public async Task Claim_MatchBySession_AssignsCustomer()
    {
        var sessionId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", vehicleSessionId: sessionId, occurredAtUtc: FixedTime);

        var handled = await handler.HandleAsync(Claim(TenantA, sessionId, customerId, "59X1-12345"));

        Assert.True(handled);
        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(customerId, visit.CustomerId);
        Assert.Equal(VisitConfidence.Confirmed, visit.Confidence);
    }

    [Fact(DisplayName = "CC-claim: khớp biển số trong cửa sổ 4h (visit cũ không có sessionId)")]
    public async Task Claim_MatchByPlate_AssignsCustomer()
    {
        var customerId = Guid.NewGuid();

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        // Visit từ backfill — không có VehicleSessionId nhưng cùng biển + cửa sổ 4h.
        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", occurredAtUtc: FixedTime);

        var handled = await handler.HandleAsync(
            Claim(TenantA, Guid.NewGuid(), customerId, "59x1.123-45"));

        Assert.True(handled);
        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(customerId, visit.CustomerId);
    }

    [Fact(DisplayName = "CC-claim: chưa có visit → tạo visit Qr Confirmed mới")]
    public async Task Claim_NoVisit_CreatesConfirmedVisit()
    {
        var sessionId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        using var scope = _sp.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        var handled = await handler.HandleAsync(
            Claim(TenantA, sessionId, customerId, "30A-88888"));

        Assert.True(handled);
        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(customerId, visit.CustomerId);
        Assert.Equal(VisitSource.Qr, visit.Source);
        Assert.Equal(VisitConfidence.Confirmed, visit.Confidence);
        Assert.Equal("30A88888", visit.PlateNormalized);
        Assert.Equal(sessionId, visit.VehicleSessionId);
    }

    [Fact(DisplayName = "CC-claim: sự kiện trùng lặp → idempotent (vẫn 1 visit, đúng khách)")]
    public async Task Claim_DuplicateEvent_Idempotent()
    {
        var sessionId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", vehicleSessionId: sessionId, occurredAtUtc: FixedTime);

        var evt = Claim(TenantA, sessionId, customerId, "59X1-12345");
        Assert.True(await handler.HandleAsync(evt));
        Assert.True(await handler.HandleAsync(evt)); // double delivery

        Assert.Equal(1, await db.StoreVisitEvents.IgnoreQueryFilters().CountAsync());
        Assert.Equal(customerId, (await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync()).CustomerId);
    }

    [Fact(DisplayName = "CC-claim: visit đã gán khách khác → bỏ qua, không ghi đè")]
    public async Task Claim_OtherCustomer_Skips()
    {
        var sessionId = Guid.NewGuid();
        var firstCustomer = Guid.NewGuid();

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", vehicleSessionId: sessionId, occurredAtUtc: FixedTime);
        await handler.HandleAsync(Claim(TenantA, sessionId, firstCustomer, "59X1-12345"));

        // Sự kiện khác gắn session với khách khác → không được ghi đè.
        var handled = await handler.HandleAsync(
            Claim(TenantA, sessionId, Guid.NewGuid(), "59X1-12345"));

        Assert.False(handled);
        Assert.Equal(firstCustomer, (await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync()).CustomerId);
    }

    [Fact(DisplayName = "CC-claim (INV-02): sự kiện tenant B không chạm visit tenant A")]
    public async Task Claim_ForeignTenant_NoEffect()
    {
        var sessionId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();
        var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        await recorder.RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X1-12345", vehicleSessionId: sessionId, occurredAtUtc: FixedTime);

        // Event của tenant B: không khớp visit A (theo session lẫn plate — đều lọc TenantId),
        // nhưng vẫn tạo visit mới TRONG tenant B (đúng nghĩa vụ của event).
        var handled = await handler.HandleAsync(
            Claim(TenantB, sessionId, customerId, "59X1-12345"));

        Assert.True(handled);
        var visitA = await db.StoreVisitEvents.IgnoreQueryFilters()
            .SingleAsync(v => v.TenantId == new TenantId(TenantA));
        Assert.Null(visitA.CustomerId);
        var visitB = await db.StoreVisitEvents.IgnoreQueryFilters()
            .SingleAsync(v => v.TenantId == new TenantId(TenantB));
        Assert.Equal(customerId, visitB.CustomerId);
    }
}
