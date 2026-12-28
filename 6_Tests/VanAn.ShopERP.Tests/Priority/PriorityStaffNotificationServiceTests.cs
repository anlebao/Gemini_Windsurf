using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §6): notification fan-out after check-in — T9, T10.
/// T9: push 410/404 → subscription deactivated; other send errors don't throw;
///     check-in stays green (fail-open); realtime ping always fires.
/// T10: no eligible staff → no push but no error; SignalR ping still sent.
/// </summary>
public class PriorityStaffNotificationServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid StaffU1 = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly Guid StaffU2 = Guid.Parse("33333333-3333-3333-3333-333333333302");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTime T0 = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

    private static string SubJson(string endpoint) =>
        $"{{\"endpoint\":\"{endpoint}\",\"keys\":{{\"p256dh\":\"BP256dh_testkey\",\"auth\":\"authsecret\"}}}}";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly FakePushSender _sender = new();
    private readonly FakeRealtimeNotifier _ping = new();

    private sealed class FakePushSender : IStaffPushSender
    {
        public List<(string Json, string Payload)> Sent { get; } = new();
        public string? GoneForEndpoint { get; set; }
        public bool FailAllWithError { get; set; }
        public Task<StaffPushSendOutcome> SendAsync(string subscriptionJson, string payloadJson, CancellationToken ct)
        {
            Sent.Add((subscriptionJson, payloadJson));
            if (GoneForEndpoint is not null && subscriptionJson.Contains(GoneForEndpoint))
                return Task.FromResult(StaffPushSendOutcome.SubscriptionGone);
            if (FailAllWithError)
                return Task.FromResult(StaffPushSendOutcome.Error);
            return Task.FromResult(StaffPushSendOutcome.Sent);
        }
    }

    private sealed class FakeRealtimeNotifier : IPriorityRealtimeNotifier
    {
        public List<PrioritySessionChangedPayload> Pings { get; } = new();
        public Task NotifySessionChangedAsync(PrioritySessionChangedPayload payload, CancellationToken ct)
        {
            Pings.Add(payload);
            return Task.CompletedTask;
        }
    }

    public PriorityStaffNotificationServiceTests()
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
        services.AddScoped<IPrioritySessionTimeoutProvider, PrioritySessionTimeoutProvider>();
        services.AddScoped<IPriorityVisitSessionService, PriorityVisitSessionService>();
        services.AddScoped<IPriorityStaffEligibilityService, PriorityStaffEligibilityService>();
        services.AddSingleton<IStaffPushSender>(_sp => _sender);
        services.AddSingleton<IPriorityRealtimeNotifier>(_sp => _ping);
        services.AddScoped<IPriorityStaffNotificationService, PriorityStaffNotificationService>();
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

    private async Task SeedEligibleStaffAsync(ShopERPDbContext db, Guid staffUserId)
    {
        var u = DemoUser.Create(new TenantId(TenantA), $"u_{Guid.NewGuid():N}", "hash", "Staff", UserRole.Staff);
        typeof(DemoUser).GetProperty(nameof(DemoUser.Id))!.SetValue(u, staffUserId); // deterministic id
        db.Users.Add(u);
        db.Shifts.Add(new Shift(new TenantId(TenantA), ShiftType.Morning, staffUserId));
        // PR-D: eligibility cứng — staff phải có VIP assignment mới nhận fan-out.
        db.VipStaffAssignments.Add(VipStaffAssignment.Create(new TenantId(TenantA), staffUserId, Guid.NewGuid()));
        await db.SaveChangesAsync();
    }

    private async Task SeedSubscriptionAsync(ShopERPDbContext db, Guid staffUserId, string endpoint)
    {
        db.StaffPushSubscriptions.Add(
            StaffPushSubscription.Create(new TenantId(TenantA), staffUserId, SubJson(endpoint)));
        await db.SaveChangesAsync();
    }

    private static PriorityVisitSession NewSession()
        => PriorityVisitSession.Create(new TenantId(TenantA), CustomerX,
            PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key");

    // ── T9: push outcomes → subscription lifecycle; fan-out fail-open ────────

    [Fact(DisplayName = "T9: 410/404 push → subscription deactivated; other errors → stays active; no throw")]
    public async Task T9_Push_Outcomes()
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        await SeedEligibleStaffAsync(db, StaffU1);
        await SeedEligibleStaffAsync(db, StaffU2);
        await SeedSubscriptionAsync(db, StaffU1, "https://push.example.com/ep-gone");
        await SeedSubscriptionAsync(db, StaffU2, "https://push.example.com/ep-networkfail");

        _sender.GoneForEndpoint = "ep-gone";
        _sender.FailAllWithError = true; // every non-gone send errors

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityStaffNotificationService>();
        await svc.NotifySessionCreatedAsync(NewSession(), CancellationToken.None); // must not throw

        var gone = await db.StaffPushSubscriptions.IgnoreQueryFilters()
            .SingleAsync(s => s.StaffUserId == StaffU1);
        var stillOk = await db.StaffPushSubscriptions.IgnoreQueryFilters()
            .SingleAsync(s => s.StaffUserId == StaffU2);
        Assert.False(gone.IsActive);        // 410/404 → deactivated
        Assert.True(stillOk.IsActive);      // transient error → kept for retry
        Assert.Equal(2, _sender.Sent.Count);
        Assert.Single(_ping.Pings);          // realtime ping still fired
        Assert.Equal(TenantA, _ping.Pings[0].TenantId);
    }

    [Fact(DisplayName = "T9b: check-in triggers fan-out after commit (service wired into CheckInAsync)")]
    public async Task T9b_CheckIn_Fanout_Hooked()
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        await SeedEligibleStaffAsync(db, StaffU1);
        await SeedSubscriptionAsync(db, StaffU1, "https://push.example.com/ep-live");

        var sessions = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
        var r = await sessions.CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0),
            CancellationToken.None);
        Assert.False(r.Existing);

        // Fan-out happened: ping + push.
        Assert.Single(_ping.Pings);
        Assert.Single(_sender.Sent);
    }

    // ── T10: empty eligibility → no push, no error, ping still fires ─────────

    [Fact(DisplayName = "T10: no eligible staff → zero push sends but realtime ping still delivered; no throw")]
    public async Task T10_No_Eligible_Staff()
    {
        using var scope = NewScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityStaffNotificationService>();
        await svc.NotifySessionCreatedAsync(NewSession(), CancellationToken.None);

        Assert.Empty(_sender.Sent);
        Assert.Single(_ping.Pings);
    }

    [Fact(DisplayName = "T10b: fan-out exception cannot break check-in (fail-open, B10)")]
    public async Task T10b_Fanout_FailOpen()
    {
        // A notifier that throws — check-in must still succeed.
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        var conn = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        await conn.OpenAsync();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(conn));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<IVisitRecorder, VisitRecorder>();
        services.AddScoped<IVisitNotifier, NullVisitNotifier>();
        services.AddScoped<IOutboxRepository, OutboxRepository>();
        services.AddMemoryCache();
        services.AddScoped<IPrioritySessionTimeoutProvider, PrioritySessionTimeoutProvider>();
        services.AddScoped<IPriorityStaffNotificationService, ThrowingNotifier>();
        services.AddScoped<IPriorityVisitSessionService, PriorityVisitSessionService>();
        await using var sp2 = services.BuildServiceProvider();
        await using var scope = sp2.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreatedAsync();

        var r = await scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>()
            .CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0),
                CancellationToken.None);
        Assert.False(r.Existing); // check-in committed despite notifier throwing
        await conn.DisposeAsync();
    }

    private sealed class ThrowingNotifier : IPriorityStaffNotificationService
    {
        public Task NotifySessionCreatedAsync(PriorityVisitSession session, CancellationToken ct)
            => throw new InvalidOperationException("boom — fan-out must never kill check-in");
    }
}
