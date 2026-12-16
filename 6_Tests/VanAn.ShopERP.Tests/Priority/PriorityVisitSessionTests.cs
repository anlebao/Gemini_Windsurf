using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2A (task_pr2a_visit_session_checkin §6): PriorityVisitSession domain + service SQLite real
/// (DataSource=test_{guid};Mode=Memory;Cache=Shared — NUNCA EF InMemory).
/// Cubre T1–T23 (worker en PrioritySessionTimeoutWorkerTests; Gateway en Integration.Tests).
/// </summary>
public class PriorityVisitSessionTests : IDisposable
{
    protected static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    protected static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    protected static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    protected static readonly Guid CustomerY = Guid.Parse("22222222-2222-2222-2222-222222222222");
    protected static readonly DateTime T0 = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PriorityVisitSessionTests()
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

    protected IServiceScope NewScope() => _sp.CreateScope();

    protected static ShopERPDbContext Db(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

    protected static IPriorityVisitSessionService Svc(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();

    protected async Task SeedSettingAsync(string key, string value)
    {
        using var scope = NewScope();
        var db = Db(scope);
        db.SystemSettings.Add(new SystemSetting(new TenantId(Guid.Empty), key, value));
        await db.SaveChangesAsync();
    }

    // ── T1: validaciones del entity ctor ──────────────────────────────────────

    [Fact(DisplayName = "T1: ctor rechaza tenant empty / customer empty / expiry<=checkedIn / idempotency >100")]
    public void T1_Create_Validates()
    {
        Assert.Throws<ArgumentException>(() => PriorityVisitSession.Create(
            new TenantId(Guid.Empty), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key"));
        Assert.Throws<ArgumentException>(() => PriorityVisitSession.Create(
            new TenantId(TenantA), Guid.Empty, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key"));
        Assert.Throws<ArgumentException>(() => PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.Zero, "key"));
        Assert.Throws<ArgumentException>(() => PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key",
            idempotencyKey: new string('x', 101)));
        Assert.Throws<ArgumentException>(() => PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, (PriorityCheckInMethod)99, T0, TimeSpan.FromHours(4), "key"));
    }

    // ── T2: single-identity ───────────────────────────────────────────────────

    [Fact(DisplayName = "T2: Id == PriorityVisitSessionId.Value; EF model ignora el VO")]
    public void T2_SingleIdentity()
    {
        var session = PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key");
        Assert.Equal(session.PriorityVisitSessionId.Value, session.Id);

        using var scope = NewScope();
        var entityType = Db(scope).Model.FindEntityType(typeof(PriorityVisitSession));
        Assert.NotNull(entityType);
        Assert.Null(entityType!.FindProperty(nameof(PriorityVisitSession.PriorityVisitSessionId)));
    }

    // ── T3: persist roundtrip ─────────────────────────────────────────────────

    [Fact(DisplayName = "T3: persist/roundtrip conserva UTC, status, timeout")]
    public async Task T3_Persist_Roundtrip()
    {
        var expires = T0 + TimeSpan.FromHours(4);
        using var scope = NewScope();
        var db = Db(scope);
        var session = PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4),
            PriorityVisitSession.BuildOpenSessionKey(TenantA, CustomerX), idempotencyKey: "k1");
        db.PriorityVisitSessions.Add(session);
        await db.SaveChangesAsync();

        var loaded = await db.PriorityVisitSessions.SingleAsync(s => s.Id == session.Id);
        Assert.Equal(T0, loaded.CheckedInAt);
        Assert.Equal(expires, loaded.ExpiresAt);
        Assert.Equal(PriorityVisitSessionStatus.Active, loaded.Status);
        Assert.Equal(CustomerX, loaded.CustomerId);
        Assert.True(loaded.IsOpen());
        Assert.False(loaded.IsExpiredAt(T0));
        Assert.True(loaded.IsExpiredAt(expires));
    }

    // ── T4: unique OpenSessionKey ─────────────────────────────────────────────

    [Fact(DisplayName = "T4: unique OpenSessionKey — segundo insert con misma key falla")]
    public async Task T4_OpenSessionKey_Unique()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var key = PriorityVisitSession.BuildOpenSessionKey(TenantA, CustomerX);
        db.PriorityVisitSessions.Add(PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), key));
        await db.SaveChangesAsync();

        db.PriorityVisitSessions.Add(PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Geofence, T0, TimeSpan.FromHours(4), key));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ── T5: OpenSessionKey null después de close permite nueva session ────────

    [Fact(DisplayName = "T5: session cerrada libera OpenSessionKey — nueva session OK")]
    public async Task T5_ClosedSession_FreesKey()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var key = PriorityVisitSession.BuildOpenSessionKey(TenantA, CustomerX);
        var s1 = PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), key);
        s1.Checkout(T0.AddHours(1));
        db.PriorityVisitSessions.Add(s1);
        await db.SaveChangesAsync();
        Assert.Null(s1.OpenSessionKey);

        db.PriorityVisitSessions.Add(PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0.AddHours(2), TimeSpan.FromHours(4), key));
        await db.SaveChangesAsync(); // no unique conflict
    }

    // ── T6: idempotency replay ────────────────────────────────────────────────

    [Fact(DisplayName = "T6: mismo IdempotencyKey → misma session, sin rows/event duplicados")]
    public async Task T6_Idempotency_Replay()
    {
        using var scope = NewScope();
        var cmd = new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr,
            IdempotencyKey: "dup-1", UtcNow: T0);
        var r1 = await Svc(scope).CheckInAsync(cmd, CancellationToken.None);
        var r2 = await Svc(scope).CheckInAsync(cmd, CancellationToken.None);

        Assert.Equal(r1.SessionId, r2.SessionId);
        Assert.True(r2.Existing);
        var db = Db(scope);
        Assert.Equal(1, await db.PriorityVisitSessions.CountAsync());
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PriorityCheckInCompleted));
    }

    // ── T7: distinto tenant, mismo customer ──────────────────────────────────

    [Fact(DisplayName = "T7: mismo customer puede tener 1 open session POR tenant")]
    public async Task T7_PerTenant_Sessions()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var ra = await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var rb = await svc.CheckInAsync(new PriorityCheckInCommand(TenantB, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        Assert.NotEqual(ra.SessionId, rb.SessionId);
        Assert.False(rb.Existing);
    }

    // ── T8/T9: checkout ──────────────────────────────────────────────────────

    [Fact(DisplayName = "T8: Checkout → Completed + EndReason.Checkout + EndedAt UTC + key liberada")]
    public async Task T8_Checkout()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var r = await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);

        var co = await svc.CheckOutAsync(TenantA, r.SessionId, CustomerX, CancellationToken.None);
        Assert.True(co.Found);
        Assert.True(co.Changed);
        Assert.Equal(PriorityVisitSessionStatus.Completed, co.Status);

        var db = Db(scope);
        var s = await db.PriorityVisitSessions.SingleAsync(x => x.Id == r.SessionId);
        Assert.Equal(PrioritySessionEndReason.Checkout, s.EndReason);
        Assert.NotNull(s.EndedAt);
        Assert.Equal(DateTimeKind.Utc, s.EndedAt!.Value.Kind);
        Assert.Null(s.OpenSessionKey);
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    [Fact(DisplayName = "T9: Checkout repetido → idempotente, no cambia EndedAt ni duplica evento")]
    public async Task T9_Checkout_Idempotent()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var r = await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var co1 = await svc.CheckOutAsync(TenantA, r.SessionId, CustomerX, CancellationToken.None);
        var co2 = await svc.CheckOutAsync(TenantA, r.SessionId, CustomerX, CancellationToken.None);

        Assert.True(co2.Found);
        Assert.False(co2.Changed);
        Assert.Equal(co1.EndedAt, co2.EndedAt);
        var db = Db(scope);
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    // ── T10/T11/T12: expire + guards ─────────────────────────────────────────

    [Fact(DisplayName = "T10: Expire sesión vencida → Expired + EndReason.Timeout + key liberada")]
    public void T10_Expire()
    {
        var s = PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key");
        var now = T0.AddHours(5);
        Assert.True(s.IsExpiredAt(now));
        s.Expire(now);
        Assert.Equal(PriorityVisitSessionStatus.Expired, s.Status);
        Assert.Equal(PrioritySessionEndReason.Timeout, s.EndReason);
        Assert.Equal(now, s.EndedAt);
        Assert.Null(s.OpenSessionKey);
        Assert.False(s.IsOpen());
    }

    [Fact(DisplayName = "T11: Expire antes de tiempo → InvalidOperationException (no-op)")]
    public void T11_Expire_NotDue()
    {
        var s = PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key");
        Assert.False(s.IsExpiredAt(T0.AddHours(1)));
        Assert.Throws<InvalidOperationException>(() => s.Expire(T0.AddHours(1)));
    }

    [Fact(DisplayName = "T12: sesión cerrada no puede acknowledge/assign/complete/expire/checkout")]
    public void T12_Closed_NoTransitions()
    {
        var s = PriorityVisitSession.Create(
            new TenantId(TenantA), CustomerX, PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key");
        s.Checkout(T0.AddHours(1));
        Assert.Throws<InvalidOperationException>(() => s.Acknowledge(Guid.NewGuid(), T0.AddHours(2)));
        Assert.Throws<InvalidOperationException>(() => s.AssignTo(Guid.NewGuid(), T0.AddHours(2)));
        Assert.Throws<InvalidOperationException>(() => s.MarkStaffCompleted(Guid.NewGuid(), T0.AddHours(2)));
        Assert.Throws<InvalidOperationException>(() => s.Expire(T0.AddHours(5)));
        Assert.Throws<InvalidOperationException>(() => s.Checkout(T0.AddHours(2)));
        Assert.Throws<InvalidOperationException>(() => s.Cancel(T0.AddHours(2), PrioritySessionEndReason.Cancelled));
    }

    // ── T13/T14: timeout provider ────────────────────────────────────────────

    [Fact(DisplayName = "T13: TimeoutProvider default 240 min sin setting")]
    public async Task T13_Timeout_Default240()
    {
        using var scope = NewScope();
        var provider = scope.ServiceProvider.GetRequiredService<IPrioritySessionTimeoutProvider>();
        Assert.Equal(TimeSpan.FromMinutes(240), await provider.GetTimeoutAsync(TenantA, CancellationToken.None));
    }

    [Fact(DisplayName = "T14: override válido parsea; inválido/<30/>720 → fallback 240")]
    public async Task T14_Timeout_Override_And_Invalid()
    {
        using var scope = NewScope();
        var provider = scope.ServiceProvider.GetRequiredService<IPrioritySessionTimeoutProvider>();

        var tValid = Guid.NewGuid();
        await SeedSettingAsync($"Priority:{tValid}:SessionTimeoutMinutes", "120");
        Assert.Equal(TimeSpan.FromMinutes(120), await provider.GetTimeoutAsync(tValid, CancellationToken.None));

        foreach (var bad in new[] { "abc", "10", "900", "" })
        {
            var tBad = Guid.NewGuid();
            await SeedSettingAsync($"Priority:{tBad}:SessionTimeoutMinutes", bad);
            Assert.Equal(TimeSpan.FromMinutes(240), await provider.GetTimeoutAsync(tBad, CancellationToken.None));
        }
    }

    // ── T15/T16/T17/T18: check-in + visit recorder ───────────────────────────

    [Fact(DisplayName = "T15 (A13): CheckIn crea session + visit Qr/Confirmed SIN row Customer local")]
    public async Task T15_CheckIn_Qr_NoLocalCustomer()
    {
        using var scope = NewScope();
        var db = Db(scope);
        Assert.Equal(0, await db.Customers.IgnoreQueryFilters().CountAsync()); // A13: no Customer local

        var r = await Svc(scope).CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);

        Assert.False(r.Existing);
        Assert.Equal(PriorityVisitSessionStatus.Active, r.Status);
        Assert.Equal(T0, r.CheckedInAt);
        Assert.Equal(T0.AddMinutes(240), r.ExpiresAt);

        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(VisitSource.Qr, visit.Source);
        Assert.Equal(VisitConfidence.Confirmed, visit.Confidence);
        Assert.Equal(CustomerX, visit.CustomerId);
    }

    [Fact(DisplayName = "T16: CheckIn geofence → visit Geofence/Inferred")]
    public async Task T16_CheckIn_Geofence()
    {
        using var scope = NewScope();
        await Svc(scope).CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Geofence, UtcNow: T0), CancellationToken.None);
        var visit = await Db(scope).StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(VisitSource.Geofence, visit.Source);
        Assert.Equal(VisitConfidence.Inferred, visit.Confidence);
    }

    [Fact(DisplayName = "T17: StoreVisitEvent queda linked con PrioritySessionId = session.Id")]
    public async Task T17_Visit_Linked()
    {
        using var scope = NewScope();
        var r = await Svc(scope).CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var visit = await Db(scope).StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(r.SessionId, visit.PrioritySessionId);
    }

    [Fact(DisplayName = "T18: dedupe hit — visit sin link se enlaza; visit linked a OTRA session no se sobreescribe")]
    public async Task T18_Dedupe_Link_Rules()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var svc = Svc(scope);

        // Caso 1: visit vieja sin link → se enlaza a la nueva session
        var r1 = await svc.CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var visitId = (await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync()).Id;
        // simular visit histórica sin link (como si viniera de otro flow)
        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        // cerrar session actual y "deslinkear" la visit para simular visit pre-sesión
        typeof(StoreVisitEvent).GetProperty(nameof(StoreVisitEvent.PrioritySessionId))!
            .SetValue(visit, null);
        await svc.CheckOutAsync(TenantA, r1.SessionId, CustomerX, CancellationToken.None);

        var r2 = await svc.CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var visit2 = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync(v => v.Id == visitId);
        Assert.Equal(r2.SessionId, visit2.PrioritySessionId); // dedupe hit re-linked

        // Caso 2: visit linked a OTRA session → no overwrite
        visit2.LinkPrioritySession(r2.SessionId); // ya mismo — no-op
        Assert.Equal(r2.SessionId, visit2.PrioritySessionId);
        Assert.Throws<InvalidOperationException>(() => visit2.LinkPrioritySession(Guid.NewGuid()));
    }

    // ── T19: open session existente ──────────────────────────────────────────

    [Fact(DisplayName = "T19: CheckIn con open session → existing=true, sin session/visit/event nuevos")]
    public async Task T19_CheckIn_ExistingOpen()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var r1 = await svc.CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var r2 = await svc.CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Geofence, UtcNow: T0.AddMinutes(30)), CancellationToken.None);

        Assert.True(r2.Existing);
        Assert.Equal(r1.SessionId, r2.SessionId);
        var db = Db(scope);
        Assert.Equal(1, await db.PriorityVisitSessions.CountAsync());
        Assert.Equal(1, await db.StoreVisitEvents.IgnoreQueryFilters().CountAsync());
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PriorityCheckInCompleted));
    }

    // ── T20: atomicidad + payload sin PII ────────────────────────────────────

    [Fact(DisplayName = "T20: session + visit-link + PriorityCheckInCompleted en el mismo commit; payload sin name/phone")]
    public async Task T20_Atomic_And_NoPII()
    {
        using var scope = NewScope();
        var r = await Svc(scope).CheckInAsync(
            new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);

        var db = Db(scope);
        var session = await db.PriorityVisitSessions.SingleAsync(s => s.Id == r.SessionId);
        var visit = await db.StoreVisitEvents.IgnoreQueryFilters().SingleAsync();
        var evt = await db.OutboxMessages.IgnoreQueryFilters()
            .SingleAsync(m => m.EventType == EventTypes.PriorityCheckInCompleted);

        Assert.Equal(session.Id, visit.PrioritySessionId);
        Assert.Contains(session.Id.ToString(), evt.EventData);
        Assert.DoesNotContain("fullName", evt.EventData);
        Assert.DoesNotContain("phone", evt.EventData);
        Assert.DoesNotContain("phoneNumber", evt.EventData);
        Assert.Contains("occurredAtUtc", evt.EventData);
    }

    // ── T22/T23: ExpireDueSessions (worker path) ─────────────────────────────

    [Fact(DisplayName = "T22: ExpireDueSessions cierra sólo vencidas + encola PrioritySessionEnded")]
    public async Task T22_ExpireDueSessions_Batch()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var db = Db(scope);

        // 2 vencidas (customerX tenantA, customerY tenantB) + 1 activa
        await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        await svc.CheckInAsync(new PriorityCheckInCommand(TenantB, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        var activeR = await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerY, PriorityCheckInMethod.Qr, UtcNow: T0.AddHours(4)), CancellationToken.None);

        var expired = await svc.ExpireDueSessionsAsync(T0.AddHours(4).AddMinutes(1), 100, CancellationToken.None);

        Assert.Equal(2, expired);
        var sessions = await db.PriorityVisitSessions.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(2, sessions.Count(s => s.Status == PriorityVisitSessionStatus.Expired));
        Assert.Single(sessions, s => s.Status == PriorityVisitSessionStatus.Active && s.Id == activeR.SessionId);
        Assert.Equal(2, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    [Fact(DisplayName = "T23: ExpireDueSessions dos veces → idempotente, sin eventos duplicados")]
    public async Task T23_ExpireDueSessions_Idempotent()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);

        var now = T0.AddHours(5);
        Assert.Equal(1, await svc.ExpireDueSessionsAsync(now, 100, CancellationToken.None));
        Assert.Equal(0, await svc.ExpireDueSessionsAsync(now, 100, CancellationToken.None));
        Assert.Equal(1, await Db(scope).OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    // ── T29/T30: GetActiveSession ────────────────────────────────────────────

    [Fact(DisplayName = "T29: GetActiveSession devuelve la open session; otro customer/tenant → null")]
    public async Task T29_GetActiveSession()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var r = await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);

        var active = await svc.GetActiveSessionAsync(TenantA, CustomerX, T0.AddMinutes(30), CancellationToken.None);
        Assert.NotNull(active);
        Assert.Equal(r.SessionId, active!.Id);

        Assert.Null(await svc.GetActiveSessionAsync(TenantA, CustomerY, T0.AddMinutes(30), CancellationToken.None));
        Assert.Null(await svc.GetActiveSessionAsync(TenantB, CustomerX, T0.AddMinutes(30), CancellationToken.None));
    }

    [Fact(DisplayName = "T30: GetActiveSession lazy-expire → Expired + un solo outbox Timeout + null")]
    public async Task T30_GetActiveSession_LazyExpire()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        var r = await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);

        var now = T0.AddHours(5);
        Assert.Null(await svc.GetActiveSessionAsync(TenantA, CustomerX, now, CancellationToken.None));
        var db = Db(scope);
        var s = await db.PriorityVisitSessions.SingleAsync(x => x.Id == r.SessionId);
        Assert.Equal(PriorityVisitSessionStatus.Expired, s.Status);
        Assert.Equal(PrioritySessionEndReason.Timeout, s.EndReason);
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));

        // segunda llamada → null de nuevo, sin duplicar evento
        Assert.Null(await svc.GetActiveSessionAsync(TenantA, CustomerX, now, CancellationToken.None));
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }
}
