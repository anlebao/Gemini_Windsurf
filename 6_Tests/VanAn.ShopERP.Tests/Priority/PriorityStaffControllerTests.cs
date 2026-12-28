using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §4.6/§6): staff inbox API — T20–T27.
/// Direct controller invocation with a claims principal (tenant_id + sub + role),
/// real SQLite behind the real inbox service — not WebApplicationFactory.
/// T20 tenant isolation · T21 ordering · T22 ack idempotency/409 · T23/T24 assign
/// matrix · T25/T26 complete authz + outbox · T27 expired → 410, no resurrect.
/// </summary>
public class PriorityStaffControllerTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid StaffU1 = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly Guid StaffU2 = Guid.Parse("33333333-3333-3333-3333-333333333302");
    private static readonly Guid OwnerU = Guid.Parse("33333333-3333-3333-3333-333333333399");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    // Relative to test-run time: sessions default to a 4h timeout, so a fixed
    // date would silently expire every seeded session once the date passes.
    private static readonly DateTime T0 = DateTime.UtcNow;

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
        public Task SetToggleAsync(Guid tenantId, string toggleName, bool enabled, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    /// <summary>Mini-profile stub — generic profile; projection itself is tested elsewhere.</summary>
    private sealed class StubMiniProfileService : IPriorityMiniProfileService
    {
        public Task<PriorityMiniProfile?> BuildAsync(Guid tenantId, Guid sessionId, Guid staffUserId, CancellationToken ct)
            => Task.FromResult<PriorityMiniProfile?>(new PriorityMiniProfile(
                sessionId, "Khách Priority", null, null, null,
                Array.Empty<PriorityPreferenceChip>(), null, null, Array.Empty<string>()));
    }

    public PriorityStaffControllerTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<IOutboxRepository, OutboxRepository>();
        services.AddSingleton<IShopFeatureSettingsService>(_flags);
        services.AddScoped<IPriorityStaffEligibilityService, PriorityStaffEligibilityService>();
        services.AddSingleton<IPriorityMiniProfileService, StubMiniProfileService>();
        services.AddScoped<IPriorityStaffInboxService, PriorityStaffInboxService>();
        services.AddScoped<IPriorityRealtimeTokenService, PriorityRealtimeTokenService>();
        services.AddScoped<IStaffPushSubscriptionService, StaffPushSubscriptionService>();
        services.AddDataProtection(); // IDataProtectionProvider cho PriorityRealtimeTokenService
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

    private IServiceScope NewScope() => _sp.CreateScope();
    private static ShopERPDbContext Db(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

    private PriorityStaffController NewController(
        IServiceScope scope, Guid tenant, Guid staffUserId, string role)
    {
        // C2: mọi staff endpoint giờ qua RequireVipEligibleAsync — actor role "Staff"
        // phải tồn tại như một nhân viên VIP đủ điều kiện (assignment + shift + active).
        if (role == "Staff")
        {
            var db = Db(scope);
            SeedStaffUser(db, tenant, staffUserId, UserRole.Staff);
            db.SaveChanges();
        }
        var c = new PriorityStaffController(
            scope.ServiceProvider.GetRequiredService<IPriorityStaffInboxService>(),
            scope.ServiceProvider.GetRequiredService<IPriorityRealtimeTokenService>(),
            scope.ServiceProvider.GetRequiredService<IStaffPushSubscriptionService>(),
            scope.ServiceProvider.GetRequiredService<IShopFeatureSettingsService>(),
            Mock.Of<IPriorityPresentationCheckinService>(),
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

    private async Task<Guid> SeedSessionAsync(
        IServiceScope scope, Guid? tenant = null, DateTime? checkedInAt = null,
        TimeSpan? timeout = null, Guid? customerId = null)
    {
        var db = Db(scope);
        var t = checkedInAt ?? T0;
        var s = PriorityVisitSession.Create(
            new TenantId(tenant ?? TenantA), customerId ?? Guid.NewGuid(),
            PriorityCheckInMethod.Qr, t, timeout ?? TimeSpan.FromHours(4),
            $"key-{Guid.NewGuid():N}");
        db.PriorityVisitSessions.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static void SeedStaffUser(ShopERPDbContext db, Guid tenant, Guid id, UserRole role, bool onShift = true)
    {
        // Idempotent — NewController auto-seed actor Staff nên seed tay sau đó phải no-op.
        if (!db.Users.IgnoreQueryFilters().Any(u => u.Id == id))
        {
            var u = DemoUser.Create(new TenantId(tenant), $"u_{Guid.NewGuid():N}", "hash", $"staff-{id:N}", role);
            typeof(DemoUser).GetProperty(nameof(DemoUser.Id))!.SetValue(u, id);
            db.Users.Add(u);
        }
        if (onShift && !db.Shifts.IgnoreQueryFilters().Any(s => s.StaffUserId == id && s.EndTime == null))
            db.Shifts.Add(new Shift(new TenantId(tenant), ShiftType.Morning, id));
        // PR-D: eligibility cứng — seed assignment để giữ semantics "eligible khi đủ điều kiện
        // khác". Case không-assignment cover ở VipStaffAssignmentTests.
        if (!db.VipStaffAssignments.IgnoreQueryFilters().Any(a => a.StaffUserId == id))
            db.VipStaffAssignments.Add(VipStaffAssignment.Create(new TenantId(tenant), id, Guid.NewGuid()));
    }

    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 200
    };

    // ── T20: tenant isolation ────────────────────────────────────────────────

    [Fact(DisplayName = "T20: tenant A staff cannot read/act on tenant B session — 404, no oracle")]
    public async Task T20_Tenant_Isolation()
    {
        using var scope = NewScope();
        var sessionB = await SeedSessionAsync(scope, tenant: TenantB);
        var ctrl = NewController(scope, TenantA, StaffU1, "Staff");

        Assert.Equal(404, Status(await ctrl.Acknowledge(sessionB, CancellationToken.None)));
        Assert.Equal(404, Status(await ctrl.Assign(sessionB,
            new PriorityAssignRequest(StaffU1), CancellationToken.None)));
        Assert.Equal(404, Status(await ctrl.Complete(sessionB, CancellationToken.None)));

        // Inbox for tenant A never lists tenant B's session.
        var inbox = Assert.IsType<OkObjectResult>(await ctrl.GetInbox(false, 50, CancellationToken.None));
        var items = System.Text.Json.JsonSerializer.Serialize(inbox.Value);
        Assert.DoesNotContain(sessionB.ToString(), items);
        Assert.DoesNotContain("customerId", items, StringComparison.OrdinalIgnoreCase);
    }

    // ── T21: ordering ────────────────────────────────────────────────────────

    [Fact(DisplayName = "T21: open sessions order oldest-wait first; completed excluded unless includeCompleted")]
    public async Task T21_Inbox_Ordering()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var newest = await SeedSessionAsync(scope, checkedInAt: T0.AddMinutes(30));
        var oldest = await SeedSessionAsync(scope, checkedInAt: T0);
        var middle = await SeedSessionAsync(scope, checkedInAt: T0.AddMinutes(15));

        // A completed session — must not mix into the open list.
        var closed = await SeedSessionAsync(scope, checkedInAt: T0.AddMinutes(5));
        var cs = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync(s => s.Id == closed);
        cs.Checkout(T0.AddHours(1));
        await db.SaveChangesAsync();

        var ctrl = NewController(scope, TenantA, StaffU1, "Staff");
        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetInbox(false, 50, CancellationToken.None));
        var items = Assert.IsAssignableFrom<IReadOnlyList<PriorityInboxItem>>(ok.Value);

        var openIds = items.Select(i => i.SessionId).ToList();
        Assert.Equal(new[] { oldest, middle, newest }, openIds); // oldest wait first
        Assert.DoesNotContain(closed, openIds);

        var okAll = Assert.IsType<OkObjectResult>(await ctrl.GetInbox(true, 50, CancellationToken.None));
        var allItems = Assert.IsAssignableFrom<IReadOnlyList<PriorityInboxItem>>(okAll.Value);
        Assert.Equal(4, allItems.Count);
        Assert.Equal(closed, allItems[^1].SessionId); // completed appended after opens
        Assert.Equal("Completed", allItems[^1].Status);
    }

    // ── T22: acknowledge ─────────────────────────────────────────────────────

    [Fact(DisplayName = "T22: first ack succeeds; same actor idempotent; other actor → 409 ALREADY_ACKNOWLEDGED")]
    public async Task T22_Acknowledge()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);

        var ctrl1 = NewController(scope, TenantA, StaffU1, "Staff");
        Assert.Equal(200, Status(await ctrl1.Acknowledge(sessionId, CancellationToken.None)));

        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync(x => x.Id == sessionId);
        Assert.Equal(PriorityVisitSessionStatus.Acknowledged, s.Status);
        Assert.Equal(StaffU1, s.AcknowledgedByStaffUserId);
        Assert.NotNull(s.AcknowledgedAt);

        // Same actor → idempotent 200.
        Assert.Equal(200, Status(await ctrl1.Acknowledge(sessionId, CancellationToken.None)));

        // Other actor → 409.
        var ctrl2 = NewController(scope, TenantA, StaffU2, "Staff");
        var conflict = await ctrl2.Acknowledge(sessionId, CancellationToken.None);
        Assert.Equal(409, Status(conflict));
        var body = System.Text.Json.JsonSerializer.Serialize((conflict as ObjectResult)!.Value);
        Assert.Contains("ALREADY_ACKNOWLEDGED", body);
    }

    // ── T23/T24: assign ──────────────────────────────────────────────────────

    [Fact(DisplayName = "T23: owner assigns eligible staff → 200; ineligible target → 409")]
    public async Task T23_Assign_Owner()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        SeedStaffUser(db, TenantA, StaffU1, UserRole.Staff);          // on-shift staff
        var offShift = Guid.NewGuid();
        SeedStaffUser(db, TenantA, offShift, UserRole.Staff, onShift: false); // no shift
        var guardId = Guid.NewGuid();
        SeedStaffUser(db, TenantA, guardId, UserRole.Guard);          // wrong role
        await db.SaveChangesAsync();

        var owner = NewController(scope, TenantA, OwnerU, "Owner");
        Assert.Equal(200, Status(await owner.Assign(sessionId,
            new PriorityAssignRequest(StaffU1), CancellationToken.None)));

        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync(x => x.Id == sessionId);
        Assert.Equal(PriorityVisitSessionStatus.Assigned, s.Status);
        Assert.Equal(StaffU1, s.AssignedToStaffUserId);

        // Ineligible targets rejected.
        var session2 = await SeedSessionAsync(scope);
        Assert.Equal(409, Status(await owner.Assign(session2,
            new PriorityAssignRequest(offShift), CancellationToken.None)));
        Assert.Equal(409, Status(await owner.Assign(session2,
            new PriorityAssignRequest(guardId), CancellationToken.None)));
        Assert.Equal(409, Status(await owner.Assign(session2,
            new PriorityAssignRequest(Guid.NewGuid()), CancellationToken.None))); // unknown user
    }

    [Fact(DisplayName = "T24: staff assigning someone else → 403; self-assign works when eligible")]
    public async Task T24_Assign_Staff_Rules()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        SeedStaffUser(db, TenantA, StaffU1, UserRole.Staff);
        SeedStaffUser(db, TenantA, StaffU2, UserRole.Staff);
        await db.SaveChangesAsync();

        var staff1 = NewController(scope, TenantA, StaffU1, "Staff");
        Assert.Equal(403, Status(await staff1.Assign(sessionId,
            new PriorityAssignRequest(StaffU2), CancellationToken.None)));

        Assert.Equal(200, Status(await staff1.Assign(sessionId,
            new PriorityAssignRequest(StaffU1), CancellationToken.None)));
    }

    // ── T25/T26: complete ────────────────────────────────────────────────────

    [Fact(DisplayName = "T25: acknowledged/assigned staff + owner complete → close + PrioritySessionEnded outbox; unrelated actor → 403")]
    public async Task T25_Complete_Authz()
    {
        using var scope = NewScope();
        var db = Db(scope);

        // Unrelated staff → 403.
        var s1 = await SeedSessionAsync(scope);
        var stranger = NewController(scope, TenantA, StaffU2, "Staff");
        Assert.Equal(403, Status(await stranger.Complete(s1, CancellationToken.None)));

        // Acknowledged staff → 200 + closed + outbox event.
        var acked = NewController(scope, TenantA, StaffU1, "Staff");
        Assert.Equal(200, Status(await acked.Acknowledge(s1, CancellationToken.None)));
        Assert.Equal(200, Status(await acked.Complete(s1, CancellationToken.None)));

        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync(x => x.Id == s1);
        Assert.Equal(PriorityVisitSessionStatus.Completed, s.Status);
        Assert.Equal(PrioritySessionEndReason.StaffCompleted, s.EndReason);
        Assert.Equal(StaffU1, s.CompletedByStaffUserId);
        Assert.Null(s.OpenSessionKey);
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));

        // Owner can always complete.
        var s2 = await SeedSessionAsync(scope);
        var owner = NewController(scope, TenantA, OwnerU, "Owner");
        Assert.Equal(200, Status(await owner.Complete(s2, CancellationToken.None)));

        // Assigned staff can complete.
        var s3 = await SeedSessionAsync(scope);
        SeedStaffUser(db, TenantA, StaffU1, UserRole.Staff);
        await db.SaveChangesAsync();
        var owner2 = NewController(scope, TenantA, OwnerU, "Owner");
        Assert.Equal(200, Status(await owner2.Assign(s3,
            new PriorityAssignRequest(StaffU1), CancellationToken.None)));
        var assigned = NewController(scope, TenantA, StaffU1, "Staff");
        Assert.Equal(200, Status(await assigned.Complete(s3, CancellationToken.None)));
    }

    [Fact(DisplayName = "T26: repeated complete by same actor → idempotent 200, no duplicate outbox event")]
    public async Task T26_Complete_Idempotent()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var s1 = await SeedSessionAsync(scope);
        var owner = NewController(scope, TenantA, OwnerU, "Owner");
        Assert.Equal(200, Status(await owner.Complete(s1, CancellationToken.None)));
        Assert.Equal(200, Status(await owner.Complete(s1, CancellationToken.None)));
        Assert.Equal(200, Status(await owner.Complete(s1, CancellationToken.None)));

        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    // ── T27: expired → 410, no resurrect ─────────────────────────────────────

    [Fact(DisplayName = "T27: completing an expired session → 410, no resurrect, no staff-complete")]
    public async Task T27_Complete_Expired()
    {
        using var scope = NewScope();
        var db = Db(scope);
        // Session checked in 5h ago with 4h timeout → already past ExpiresAt.
        var expired = await SeedSessionAsync(scope,
            checkedInAt: DateTime.UtcNow.AddHours(-5), timeout: TimeSpan.FromHours(4));
        var owner = NewController(scope, TenantA, OwnerU, "Owner");
        Assert.Equal(410, Status(await owner.Complete(expired, CancellationToken.None)));

        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync(x => x.Id == expired);
        Assert.Equal(PriorityVisitSessionStatus.Expired, s.Status);     // lazy-expired, not completed
        Assert.Equal(PrioritySessionEndReason.Timeout, s.EndReason);
        Assert.Null(s.CompletedByStaffUserId);                          // no resurrect
    }

    // ── feature flag guard (regression 1) ────────────────────────────────────

    [Fact(DisplayName = "Guard: Priority_Enabled OFF → inbox + actions denied (403)")]
    public async Task Flag_Off_Denies()
    {
        _flags.PriorityOn = false;
        using var scope = NewScope();
        var sessionId = await SeedSessionAsync(scope);
        var ctrl = NewController(scope, TenantA, StaffU1, "Staff");

        Assert.Equal(403, Status(await ctrl.GetInbox(false, 50, CancellationToken.None)));
        Assert.Equal(403, Status(await ctrl.Acknowledge(sessionId, CancellationToken.None)));
        Assert.Equal(403, Status(await ctrl.Complete(sessionId, CancellationToken.None)));
    }

    // ── realtime-token + push subscribe endpoints ────────────────────────────

    [Fact(DisplayName = "Token endpoint: authenticated staff gets a valid token for own tenant")]
    public async Task Realtime_Token_Endpoint()
    {
        using var scope = NewScope();
        var ctrl = NewController(scope, TenantA, StaffU1, "Staff");
        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetRealtimeToken(CancellationToken.None));
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("token", json);
        Assert.Contains("expiresAt", json);

        // And the returned token validates via the service.
        var tokenSvc = scope.ServiceProvider.GetRequiredService<IPriorityRealtimeTokenService>();
        var tokenStr = System.Text.Json.JsonDocument.Parse(json).RootElement
            .GetProperty("token").GetString()!;
        Assert.Equal(StaffU1, tokenSvc.ValidateToken(tokenStr, TenantA));
    }
}
