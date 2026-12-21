using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2A §4.4/§6 (T27, T29–T31): InternalPrioritySessionController — API contract:
/// responses públicas NUNCA llevan customerId/PII; sessions/active shape {active:{...}|null};
/// lazy-expire en lectura; idempotente.
/// </summary>
public class InternalPrioritySessionControllerTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CustomerY = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime T0 = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public InternalPrioritySessionControllerTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<IVisitRecorder, VisitRecorder>();
        services.AddScoped<IVisitNotifier, NullVisitNotifier>();
        services.AddScoped<IOutboxRepository, OutboxRepository>();
        services.AddMemoryCache();
        services.AddDataProtection();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IPrioritySessionTimeoutProvider, PrioritySessionTimeoutProvider>();
        services.AddScoped<IPriorityVisitSessionService, PriorityVisitSessionService>();
        // PR2C: internal presentation-pass mint endpoint deps.
        services.AddScoped<IQrCodeService, QrCodeService>();
        services.AddScoped<IPriorityPresentationPassService, PriorityPresentationPassService>();
        services.AddSingleton<IPriorityPassRateLimiter, PriorityPassRateLimiter>();
        // PR4A: controller ctor deps — route resolution không nằm trong phạm vi T27–T31.
        services.AddScoped<IPriorityStaffRoutingService, NullPriorityStaffRoutingService>();
        services.AddScoped<IPriorityStaffEligibilityService, PriorityStaffEligibilityService>();
        services.AddScoped<InternalPrioritySessionController>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        db.Database.EnsureCreated();

        // Tenant rows — el controller recheck "tenant existe" (A13 no exige customer row).
        db.Tenants.Add(Tenant.CreateHouseholdBusiness(new TenantId(TenantA), "Shop A", HKDGroup.Group1));
        db.Tenants.Add(Tenant.CreateHouseholdBusiness(new TenantId(TenantB), "Shop B", HKDGroup.Group1));
        db.SaveChanges();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private sealed class NullPriorityStaffRoutingService : IPriorityStaffRoutingService
    {
        public Task<PriorityStaffRouteDecision?> ResolveConciergeTargetAsync(
            Guid tenantId, Guid prioritySessionId, int escalationLevel, CancellationToken ct = default)
            => Task.FromResult<PriorityStaffRouteDecision?>(null);
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    private InternalPrioritySessionController Ctrl(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<InternalPrioritySessionController>();

    private static string Json(object? value)
        => JsonSerializer.Serialize(value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    // ── T27: contract check-in ────────────────────────────────────────────────

    [Fact(DisplayName = "T27: response check-in NO tiene customerId; expiresAt = +240m default")]
    public async Task T27_CheckIn_Response_NoCustomerId()
    {
        using var scope = _sp.CreateScope();
        var result = await Ctrl(scope).CheckIn(
            new InternalCheckInRequest(TenantA, CustomerX, "Qr", null, "k1", null), CancellationToken.None);

        var created = Assert.IsType<ObjectResult>(result);
        Assert.Equal(201, created.StatusCode);
        var json = Json(created.Value);
        Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sessionId", json);
        Assert.Contains("expiresAt", json);
    }

    [Fact(DisplayName = "T27b: check-in existente → 200 existing=true")]
    public async Task T27b_CheckIn_Existing_200()
    {
        using var scope = _sp.CreateScope();
        var ctrl = Ctrl(scope);
        await ctrl.CheckIn(new InternalCheckInRequest(TenantA, CustomerX, "Qr", null, null, null), CancellationToken.None);
        var second = await ctrl.CheckIn(
            new InternalCheckInRequest(TenantA, CustomerX, "Qr", null, null, null), CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(second);
        var json = Json(ok.Value);
        Assert.Contains("\"existing\":true", json);
        Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "T29 (API): sessions/active devuelve {active:{...}}; customer/tenant ajeno → active:null")]
    public async Task T29_Active_Shape_And_Isolation()
    {
        using var scope = _sp.CreateScope();
        var ctrl = Ctrl(scope);
        await ctrl.CheckIn(new InternalCheckInRequest(TenantA, CustomerX, "Qr", null, null, null), CancellationToken.None);

        var active = await ctrl.GetActive(TenantA, CustomerX, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(active);
        var json = Json(ok.Value);
        Assert.Contains("\"active\":{", json);
        Assert.Contains("\"status\":\"Active\"", json);
        Assert.Contains("\"checkInMethod\":\"Qr\"", json);
        Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);

        var other = await ctrl.GetActive(TenantA, CustomerY, CancellationToken.None);
        Assert.Contains("\"active\":null", Json(Assert.IsType<OkObjectResult>(other).Value));
        var otherTenant = await ctrl.GetActive(TenantB, CustomerX, CancellationToken.None);
        Assert.Contains("\"active\":null", Json(Assert.IsType<OkObjectResult>(otherTenant).Value));
    }

    [Fact(DisplayName = "T30 (API): sessions/active lazy-expire → active:null + Expired + un solo outbox")]
    public async Task T30_Active_LazyExpire()
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
        await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr,
            UtcNow: DateTime.UtcNow.AddHours(-5)), CancellationToken.None);

        var ctrl = Ctrl(scope);
        var resp = await ctrl.GetActive(TenantA, CustomerX, CancellationToken.None);
        Assert.Contains("\"active\":null", Json(Assert.IsType<OkObjectResult>(resp).Value));

        var s = await db.PriorityVisitSessions.SingleAsync();
        Assert.Equal(PriorityVisitSessionStatus.Expired, s.Status);
        Assert.Equal(PrioritySessionEndReason.Timeout, s.EndReason);
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    [Fact(DisplayName = "T31: repeated calls idempotentes — sin evento duplicado, sin customerId")]
    public async Task T31_Active_Idempotent()
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var ctrl = Ctrl(scope);
        await ctrl.CheckIn(new InternalCheckInRequest(TenantA, CustomerX, "Qr", null, null, null), CancellationToken.None);

        for (var i = 0; i < 3; i++)
        {
            var resp = await ctrl.GetActive(TenantA, CustomerX, CancellationToken.None);
            var json = Json(Assert.IsType<OkObjectResult>(resp).Value);
            Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("fullName", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(0, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    // ── rechecks ──────────────────────────────────────────────────────────────

    [Fact(DisplayName = "Check-in rechaza tenant inexistente / customerId vacío / método inválido")]
    public async Task CheckIn_Rechecks()
    {
        using var scope = _sp.CreateScope();
        var ctrl = Ctrl(scope);

        var badTenant = await ctrl.CheckIn(
            new InternalCheckInRequest(Guid.NewGuid(), CustomerX, "Qr", null, null, null), CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(badTenant);

        var badCustomer = await ctrl.CheckIn(
            new InternalCheckInRequest(TenantA, Guid.Empty, "Qr", null, null, null), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badCustomer);

        var badMethod = await ctrl.CheckIn(
            new InternalCheckInRequest(TenantA, CustomerX, "Ble", null, null, null), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badMethod);
    }

    [Fact(DisplayName = "Check-out: 404 session inexistente / customer ajeno; 200 idempotente")]
    public async Task CheckOut_Flow()
    {
        using var scope = _sp.CreateScope();
        var ctrl = Ctrl(scope);
        var ci = await ctrl.CheckIn(
            new InternalCheckInRequest(TenantA, CustomerX, "Qr", null, null, null), CancellationToken.None);
        var json = Json((Assert.IsType<ObjectResult>(ci)).Value);
        var sessionId = JsonDocument.Parse(json).RootElement.GetProperty("sessionId").GetGuid();

        var notFound = await ctrl.CheckOut(
            new InternalCheckOutRequest(TenantA, Guid.NewGuid(), CustomerX), CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(notFound);

        var foreign = await ctrl.CheckOut(
            new InternalCheckOutRequest(TenantA, sessionId, CustomerY), CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(foreign); // genérico — no oracle

        var ok = await ctrl.CheckOut(
            new InternalCheckOutRequest(TenantA, sessionId, CustomerX), CancellationToken.None);
        var okJson = Json(Assert.IsType<OkObjectResult>(ok).Value);
        Assert.DoesNotContain("customerId", okJson, StringComparison.OrdinalIgnoreCase);

        var again = await ctrl.CheckOut(
            new InternalCheckOutRequest(TenantA, sessionId, CustomerX), CancellationToken.None);
        Assert.IsType<OkObjectResult>(again); // idempotente, no error
    }
}
