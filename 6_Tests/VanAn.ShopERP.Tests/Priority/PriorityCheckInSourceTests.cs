using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;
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
/// PR6B CI-B (SRS v2.1 §4, T8): CheckInSource chain — ?src= entry-point tracking
/// (nfc/door/qr) chảy internal request → command → session persist. Validate length
/// clamp + null default cho legacy QR. Worker auto check-in dùng source booking-auto.
/// </summary>
public class PriorityCheckInSourceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PriorityCheckInSourceTests()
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
        services.AddScoped<IQrCodeService, QrCodeService>();
        services.AddScoped<IPriorityPresentationPassService, PriorityPresentationPassService>();
        services.AddSingleton<IPriorityPassRateLimiter, PriorityPassRateLimiter>();
        services.AddScoped<IPriorityStaffRoutingService, NullPriorityStaffRoutingService>();
        services.AddScoped<IPriorityStaffEligibilityService, PriorityStaffEligibilityService>();
        services.AddScoped<InternalPrioritySessionController>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        db.Database.EnsureCreated();
        db.Tenants.Add(Tenant.CreateHouseholdBusiness(new TenantId(TenantA), "Shop A", HKDGroup.Group1));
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

    private async Task<(InternalPrioritySessionController ctrl, ShopERPDbContext db, IServiceScope scope)> CreateAsync()
    {
        var scope = _sp.CreateScope();
        var ctrl = scope.ServiceProvider.GetRequiredService<InternalPrioritySessionController>();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return (ctrl, db, scope);
    }

    private async Task<Guid> CheckInAsync(InternalPrioritySessionController ctrl, string? source, string idemKey)
    {
        var result = await ctrl.CheckIn(new InternalCheckInRequest(
            TenantA, CustomerX, "Qr",
            IdempotencyKey: idemKey,
            Source: source), CancellationToken.None);
        var obj = result.Should().BeOfType<Microsoft.AspNetCore.Mvc.ObjectResult>("check-in hợp lệ phải 200/201").Subject;
        (obj.StatusCode == 201 || obj is Microsoft.AspNetCore.Mvc.OkObjectResult).Should().BeTrue();
        var payload = obj.Value;
        return (Guid)payload!.GetType().GetProperty("sessionId")!.GetValue(payload)!;
    }

    [Fact(DisplayName = "PR6B-T8a: src=nfc → session.CheckInSource persist đúng 'nfc'")]
    public async Task T8a_Source_Nfc_Persists()
    {
        var (ctrl, db, scope) = await CreateAsync();
        using var _ = scope;

        var sessionId = await CheckInAsync(ctrl, "nfc", $"t8a-{Guid.NewGuid():N}");

        var session = await db.PriorityVisitSessions.IgnoreQueryFilters()
            .SingleAsync(s => s.Id == sessionId);
        session.CheckInSource.Should().Be("nfc");
        session.CheckInMethod.Should().Be(PriorityCheckInMethod.Qr);
    }

    [Fact(DisplayName = "PR6B-T8b: không src → CheckInSource null (legacy QR behavior)")]
    public async Task T8b_No_Source_Null()
    {
        var (ctrl, db, scope) = await CreateAsync();
        using var _ = scope;

        var sessionId = await CheckInAsync(ctrl, null, $"t8b-{Guid.NewGuid():N}");

        var session = await db.PriorityVisitSessions.IgnoreQueryFilters()
            .SingleAsync(s => s.Id == sessionId);
        session.CheckInSource.Should().BeNull();
    }

    [Fact(DisplayName = "PR6B-T8c: src quá dài (>20) → clamp về null, không crash")]
    public async Task T8c_Overlength_Source_Clamped()
    {
        var (ctrl, db, scope) = await CreateAsync();
        using var _ = scope;

        var sessionId = await CheckInAsync(ctrl, new string('x', 25), $"t8c-{Guid.NewGuid():N}");

        var session = await db.PriorityVisitSessions.IgnoreQueryFilters()
            .SingleAsync(s => s.Id == sessionId);
        session.CheckInSource.Should().BeNull("controller clamp source >20 ký tự");
    }

    [Fact(DisplayName = "PR6B-T8d: domain Create reject checkInSource >20 ký tự")]
    public void T8d_Domain_Validates_Length()
    {
        var act = () => PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr,
            DateTime.UtcNow, TimeSpan.FromHours(4), null,
            checkInSource: new string('x', 21));
        act.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "PR6B-T8e: booking-auto source (worker path) persist đúng")]
    public async Task T8e_BookingAuto_Source_Persists()
    {
        var (ctrl, db, scope) = await CreateAsync();
        using var _ = scope;

        var result = await ctrl.CheckIn(new InternalCheckInRequest(
            TenantA, CustomerX, "Booking",
            BookingId: Guid.NewGuid(),
            IdempotencyKey: $"t8e-{Guid.NewGuid():N}",
            Source: "booking-auto"), CancellationToken.None);
        var obj2 = (Microsoft.AspNetCore.Mvc.ObjectResult)result;
        var payload = obj2.Value;
        var sessionId = (Guid)payload!.GetType().GetProperty("sessionId")!.GetValue(payload)!;

        var session = await db.PriorityVisitSessions.IgnoreQueryFilters()
            .SingleAsync(s => s.Id == sessionId);
        session.CheckInSource.Should().Be("booking-auto");
        session.CheckInMethod.Should().Be(PriorityCheckInMethod.Booking);
    }
}
