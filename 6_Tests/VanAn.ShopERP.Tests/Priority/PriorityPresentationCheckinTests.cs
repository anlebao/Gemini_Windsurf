using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2C §3.5/§4.7 (T16, T18–T22, T23): staff presentation-checkin — validate pass,
/// tạo session qua PR2A service (method Qr + idempotency "priority-pass:{nonce}"),
/// masked display, audit outbox, tenant isolation, role matrix, malformed payload,
/// rate limit staff+tenant.
/// </summary>
public class PriorityPresentationCheckinTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid StaffU1 = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly StubFeatureSettings _flags = new();

    private sealed class StubFeatureSettings : IShopFeatureSettingsService
    {
        public bool PriorityOn { get; set; } = true;
        public Task<ShopFeatureSettingsDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(new ShopFeatureSettingsDto { Priority_Enabled = PriorityOn });
        public Task<ShopFeatureSettingsDto> UpdateSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
            => Task.FromResult(settings);
        public Task<bool> IsEnabledAsync(Guid tenantId, string toggleName, CancellationToken ct = default)
            => Task.FromResult(toggleName == "Priority_Enabled" ? PriorityOn : true);
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    public PriorityPresentationCheckinTests()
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
        services.AddSingleton<IShopFeatureSettingsService>(_flags);
        services.AddScoped<IPriorityPresentationCheckinService, PriorityPresentationCheckinService>();
        // Controller ctor deps không liên quan — mock sẵn.
        services.AddSingleton(new Moq.Mock<IPriorityStaffInboxService>().Object);
        services.AddSingleton(new Moq.Mock<IPriorityRealtimeTokenService>().Object);
        services.AddSingleton(new Moq.Mock<IStaffPushSubscriptionService>().Object);
        // C2: presentation-checkin giờ qua RequireVipEligibleAsync — mock eligible
        // (matrix eligibility thật cover ở PriorityStaffControllerTests).
        var elig = new Moq.Mock<IPriorityStaffEligibilityService>();
        elig.Setup(e => e.IsEligibleAsync(
                Moq.It.IsAny<Guid>(), Moq.It.IsAny<Guid>(), Moq.It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        services.AddSingleton(elig.Object);
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private IServiceScope NewScope() => _sp.CreateScope();
    private static ShopERPDbContext Db(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
    private static IPriorityPresentationPassService Pass(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IPriorityPresentationPassService>();
    private static IPriorityPresentationCheckinService Checkin(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IPriorityPresentationCheckinService>();

    private PriorityStaffController NewController(
        IServiceScope scope, Guid tenant, Guid staffUserId, string role)
    {
        var c = new PriorityStaffController(
            scope.ServiceProvider.GetRequiredService<IPriorityStaffInboxService>(),
            scope.ServiceProvider.GetRequiredService<IPriorityRealtimeTokenService>(),
            scope.ServiceProvider.GetRequiredService<IStaffPushSubscriptionService>(),
            scope.ServiceProvider.GetRequiredService<IShopFeatureSettingsService>(),
            scope.ServiceProvider.GetRequiredService<IPriorityPresentationCheckinService>(),
            scope.ServiceProvider.GetRequiredService<IPriorityStaffEligibilityService>());
        var claims = new List<Claim>
        {
            new("tenant_id", tenant.ToString()),
            new("sub", staffUserId.ToString()),
            new(ClaimTypes.Role, role),
        };
        c.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))
            }
        };
        return c;
    }

    private async Task SeedCustomerAsync(IServiceScope scope, string fullName, string? preferred = null)
    {
        var db = Db(scope);
        var c = new Customer(new TenantId(TenantA), fullName, "0909000111");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(c, CustomerX);
        if (preferred is not null)
            c.SetPreferredName(preferred, "anh", CustomerNameSource.Customer);
        db.Customers.Add(c);
        await db.SaveChangesAsync();
    }

    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 200
    };

    // ── T18: valid pass → session Qr qua PR2A + outbox đúng một lần ──────────

    [Fact(DisplayName = "T18: staff scan pass hợp lệ → session method Qr, visit+outbox PriorityCheckInCompleted 1 lần")]
    public async Task T18_ValidPass_CreatesQrSession()
    {
        using var scope = NewScope();
        var pass = await Pass(scope).IssueAsync(TenantA, CustomerX, CancellationToken.None);

        var result = await Checkin(scope).CheckInAsync(
            TenantA, StaffU1, pass.QrPayload, CancellationToken.None);

        result.Status.Should().Be(PresentationCheckinStatus.Success);
        result.SessionId.Should().NotBeNull();
        result.Deduped.Should().BeFalse();

        var db = Db(scope);
        var session = await db.PriorityVisitSessions.IgnoreQueryFilters()
            .SingleAsync(s => s.Id == result.SessionId);
        session.CheckInMethod.Should().Be(PriorityCheckInMethod.Qr);
        session.CustomerId.Should().Be(CustomerX);
        session.TenantId.Should().Be(new TenantId(TenantA));
        session.IdempotencyKey.Should().StartWith("priority-pass:");

        // Outbox: đúng 1 PriorityCheckInCompleted + 1 audit scan event.
        (await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PriorityCheckInCompleted)).Should().Be(1);
        (await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PriorityPresentationPassScanned)).Should().Be(1);
    }

    // ── T19: rescan cùng pass → deduped ──────────────────────────────────────

    [Fact(DisplayName = "T19: scan lặp cùng pass → deduped=true, cùng sessionId, không duplicate outbox")]
    public async Task T19_Rescan_Deduped()
    {
        using var scope = NewScope();
        var pass = await Pass(scope).IssueAsync(TenantA, CustomerX, CancellationToken.None);
        var svc = Checkin(scope);

        var first = await svc.CheckInAsync(TenantA, StaffU1, pass.QrPayload, CancellationToken.None);
        var second = await svc.CheckInAsync(TenantA, StaffU1, pass.QrPayload, CancellationToken.None);

        second.Status.Should().Be(PresentationCheckinStatus.Deduped);
        second.Deduped.Should().BeTrue();
        second.SessionId.Should().Be(first.SessionId);

        var db = Db(scope);
        (await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PriorityCheckInCompleted)).Should().Be(1);
        (await db.PriorityVisitSessions.IgnoreQueryFilters()
            .CountAsync()).Should().Be(1);
    }

    // ── T20: tenant mismatch ─────────────────────────────────────────────────

    [Fact(DisplayName = "T20: pass tenant B → staff tenant A deny TenantMismatch, không tạo session")]
    public async Task T20_TenantMismatch_Denied()
    {
        using var scope = NewScope();
        var pass = await Pass(scope).IssueAsync(TenantB, CustomerX, CancellationToken.None);

        var result = await Checkin(scope).CheckInAsync(
            TenantA, StaffU1, pass.QrPayload, CancellationToken.None);

        result.Status.Should().Be(PresentationCheckinStatus.TenantMismatch);
        result.SessionId.Should().BeNull();
        (await Db(scope).PriorityVisitSessions.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    // ── T21: role matrix — Guard không được checkin ──────────────────────────

    [Fact(DisplayName = "T21: permission matrix Owner,Staff only — Guard/Masterchef/StoreKeeper không vào được")]
    public void T21_Role_Matrix()
    {
        // Class-level Authorize(Roles="Owner,Staff") cover endpoint; Guard roles bị loại
        // bởi middleware — assert contract bằng reflection.
        var attr = typeof(PriorityStaffController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .FirstOrDefault(a => a.Roles is not null);
        attr.Should().NotBeNull();
        attr!.Roles.Should().Be("Owner,Staff");

        var method = typeof(PriorityStaffController)
            .GetMethod(nameof(PriorityStaffController.PresentationCheckin));
        method.Should().NotBeNull();
        // Method-level không mở rộng roles.
        var methodAuth = method!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .FirstOrDefault(a => a.Roles is not null);
        if (methodAuth is not null)
            methodAuth.Roles.Should().Be("Owner,Staff");
    }

    // ── T22: malformed payload → friendly error ──────────────────────────────

    [Fact(DisplayName = "T22: malformed payload → InvalidPass result → controller 400 friendly")]
    public async Task T22_Malformed_Friendly()
    {
        using var scope = NewScope();
        var svcResult = await Checkin(scope).CheckInAsync(
            TenantA, StaffU1, "totally-not-a-pass", CancellationToken.None);
        svcResult.Status.Should().Be(PresentationCheckinStatus.InvalidPass);

        var ctrl = NewController(scope, TenantA, StaffU1, "Staff");
        var r = await ctrl.PresentationCheckin(
            new PresentationCheckinRequest("totally-not-a-pass", TenantA), CancellationToken.None);
        Status(r).Should().Be(400);
        JsonSerializer.Serialize((r as ObjectResult)!.Value).Should().Contain("INVALID_PASS");
    }

    // ── T16: masked display, không PII keys ──────────────────────────────────

    [Fact(DisplayName = "T16: staff response có masked display + session — không customerId/fullName/phone")]
    public async Task T16_Masked_NoPII()
    {
        using var scope = NewScope();
        await SeedCustomerAsync(scope, "Anh Le");
        var pass = await Pass(scope).IssueAsync(TenantA, CustomerX, CancellationToken.None);

        var ctrl = NewController(scope, TenantA, StaffU1, "Staff");
        var r = await ctrl.PresentationCheckin(
            new PresentationCheckinRequest(pass.QrPayload, TenantA), CancellationToken.None);

        var obj = Assert.IsAssignableFrom<ObjectResult>(r);
        var json = JsonSerializer.Serialize(obj.Value);
        json.Should().Contain("customerDisplayNameMasked");
        json.Should().NotContain("\"customerId\"", "staff surface không lộ customerId");
        var lower = json.ToLowerInvariant();
        lower.Should().NotContain("fullname");
        lower.Should().NotContain("phone");
        json.Should().NotContain(CustomerX.ToString());

        // Masked — không hiển thị full name trần.
        json.Should().NotContain("Anh Le");
    }

    [Fact(DisplayName = "T16b: preferred name hợp lệ → ưu tiên preferred trong masked display")]
    public async Task T16b_Preferred_Masked()
    {
        using var scope = NewScope();
        await SeedCustomerAsync(scope, "Le Van Nam", preferred: "Nam");
        var pass = await Pass(scope).IssueAsync(TenantA, CustomerX, CancellationToken.None);

        var result = await Checkin(scope).CheckInAsync(
            TenantA, StaffU1, pass.QrPayload, CancellationToken.None);

        result.CustomerDisplayNameMasked.Should().NotBeNullOrWhiteSpace();
        result.CustomerDisplayNameMasked.Should().Contain("Nam".First().ToString());
        result.CustomerDisplayNameMasked.Should().Contain("*");
        result.CustomerDisplayNameMasked.Should().NotBe("Nam"); // vẫn mask
        result.CustomerDisplayNameMasked.Should().NotContain("Le Van Nam");
    }

    // ── T23: rate limit staff scan ───────────────────────────────────────────

    [Fact(DisplayName = "T23: staff brute-force > limit → RateLimited deny")]
    public async Task T23_Staff_RateLimited()
    {
        using var scope = NewScope();
        var svc = Checkin(scope);
        // Vượt limit 30/phút — dùng payload khác nhau vẫn count (anti brute-force).
        for (var i = 0; i < 30; i++)
            await svc.CheckInAsync(TenantA, StaffU1, $"bad-{i}", CancellationToken.None);
        var limited = await svc.CheckInAsync(TenantA, StaffU1, "bad-final", CancellationToken.None);
        limited.Status.Should().Be(PresentationCheckinStatus.RateLimited);
    }

    // ── feature flag off ─────────────────────────────────────────────────────

    [Fact(DisplayName = "Guard: Priority_Enabled OFF → checkin deny FeatureDisabled")]
    public async Task Flag_Off_Denies()
    {
        _flags.PriorityOn = false;
        using var scope = NewScope();
        var pass = await Pass(scope).IssueAsync(TenantA, CustomerX, CancellationToken.None);
        var result = await Checkin(scope).CheckInAsync(
            TenantA, StaffU1, pass.QrPayload, CancellationToken.None);
        result.Status.Should().Be(PresentationCheckinStatus.FeatureDisabled);
    }
}
