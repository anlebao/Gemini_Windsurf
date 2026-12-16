using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Modules.Priority;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2F (task_pr2f_ac04, SRS AC-04 "session đóng" + §7.3 mode-off): T1–T7.
/// PrioritySessionEndSubscriber đóng open PriorityVisitSession khi Gateway phát
/// consent.revoked(Presence) hoặc priority.mode.off qua NATS.
/// </summary>
public class PrioritySessionEndSubscriberTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CustomerY = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime T0 = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PrioritySessionEndSubscriberTests()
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
        services.AddSingleton<IBackgroundServiceToggleService>(new StubToggle());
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

    private sealed class StubToggle : IBackgroundServiceToggleService
    {
        public bool Enabled = true;
        public Task<bool> IsEnabledAsync(string serviceName, CancellationToken ct = default)
            => Task.FromResult(Enabled);
        public Task<IReadOnlyList<BackgroundServiceToggleDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<BackgroundServiceToggleDto>>(Array.Empty<BackgroundServiceToggleDto>());
        public Task SetEnabledAsync(string serviceName, bool enabled, Guid updatedBy, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private PrioritySessionEndSubscriber NewSubscriber()
        => new(_sp,
               new ConfigurationBuilder().Build(),
               NullLogger<PrioritySessionEndSubscriber>.Instance,
               _sp.GetRequiredService<IBackgroundServiceToggleService>());

    private async Task<Guid> CheckInAsync(Guid tenantId, Guid customerId)
    {
        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
        var result = await svc.CheckInAsync(
            new PriorityCheckInCommand(tenantId, customerId, PriorityCheckInMethod.Qr, UtcNow: T0),
            CancellationToken.None);
        return result.SessionId;
    }

    private static byte[] ConsentRevoked(Guid customerId, string purpose = "Presence", Guid? scopeTenantId = null)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId,
            purpose,
            purposeVersion = 1,
            scopeTenantId,
            occurredAtUtc = T0.AddMinutes(30),
            correlationId = customerId
        }));

    private static byte[] ModeOff(Guid customerId, Guid tenantId)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId,
            tenantId,
            occurredAtUtc = T0.AddMinutes(30)
        }));

    private async Task<PriorityVisitSession?> LoadSessionAsync(Guid sessionId)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return await db.PriorityVisitSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == sessionId);
    }

    private async Task<int> SessionEndedEventsAsync()
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded);
    }

    // ── T1: consent.revoked Presence + session open → Cancelled/ConsentRevoked ──

    [Fact(DisplayName = "T1: consent.revoked Presence + open session → Cancelled/ConsentRevoked + key cleared + PSE outbox")]
    public async Task T1_ConsentRevoked_Presence_ClosesSession()
    {
        var sessionId = await CheckInAsync(TenantA, CustomerX);
        var sub = NewSubscriber();

        await sub.HandleConsentRevokedAsync(ConsentRevoked(CustomerX), CancellationToken.None);

        var s = await LoadSessionAsync(sessionId);
        Assert.NotNull(s);
        Assert.Equal(PriorityVisitSessionStatus.Cancelled, s!.Status);
        Assert.Equal(PrioritySessionEndReason.ConsentRevoked, s.EndReason);
        Assert.Null(s.OpenSessionKey);
        Assert.NotNull(s.EndedAt);
        Assert.True(await SessionEndedEventsAsync() >= 1);
    }

    // ── T2: purpose khác Presence → session giữ nguyên ─────────────────────────

    [Fact(DisplayName = "T2: consent.revoked ProfileSharing → session KHÔNG bị đóng")]
    public async Task T2_OtherPurpose_KeepsSession()
    {
        var sessionId = await CheckInAsync(TenantA, CustomerX);
        var sub = NewSubscriber();

        await sub.HandleConsentRevokedAsync(ConsentRevoked(CustomerX, "ProfileSharing"), CancellationToken.None);

        var s = await LoadSessionAsync(sessionId);
        Assert.NotNull(s);
        Assert.True(s!.IsOpen());
        Assert.NotNull(s.OpenSessionKey);
    }

    // ── T3: scopeTenantId → chỉ tenant đó ─────────────────────────────────────

    [Fact(DisplayName = "T3: consent.revoked scopeTenantId=B → chỉ session tenant B đóng, tenant A giữ")]
    public async Task T3_TenantScoped_OnlyThatTenant()
    {
        var sessionA = await CheckInAsync(TenantA, CustomerX);
        var sessionB = await CheckInAsync(TenantB, CustomerX);
        var sub = NewSubscriber();

        await sub.HandleConsentRevokedAsync(ConsentRevoked(CustomerX, "Presence", TenantB), CancellationToken.None);

        var sA = await LoadSessionAsync(sessionA);
        var sB = await LoadSessionAsync(sessionB);
        Assert.True(sA!.IsOpen());
        Assert.Equal(PriorityVisitSessionStatus.Cancelled, sB!.Status);
        Assert.Equal(PrioritySessionEndReason.ConsentRevoked, sB.EndReason);
    }

    // ── T4: priority.mode.off → Cancelled/PriorityModeOff ──────────────────────

    [Fact(DisplayName = "T4: priority.mode.off → session Cancelled/PriorityModeOff")]
    public async Task T4_ModeOff_ClosesSession()
    {
        var sessionId = await CheckInAsync(TenantA, CustomerX);
        var sub = NewSubscriber();

        await sub.HandleModeOffAsync(ModeOff(CustomerX, TenantA), CancellationToken.None);

        var s = await LoadSessionAsync(sessionId);
        Assert.Equal(PriorityVisitSessionStatus.Cancelled, s!.Status);
        Assert.Equal(PrioritySessionEndReason.PriorityModeOff, s.EndReason);
        Assert.Null(s.OpenSessionKey);
    }

    // ── T5: không có session open → no-op, không exception ────────────────────

    [Fact(DisplayName = "T5: không có session open → no-op ACK, không exception, không outbox mới")]
    public async Task T5_NoOpenSession_NoOp()
    {
        var sub = NewSubscriber();
        var before = await SessionEndedEventsAsync();

        await sub.HandleConsentRevokedAsync(ConsentRevoked(CustomerY), CancellationToken.None);
        await sub.HandleModeOffAsync(ModeOff(CustomerY, TenantA), CancellationToken.None);

        Assert.Equal(before, await SessionEndedEventsAsync());
    }

    // ── T6: duplicate delivery → xử lý idempotent ─────────────────────────────

    [Fact(DisplayName = "T6: duplicate consent.revoked → session đóng 1 lần, lần 2 no-op")]
    public async Task T6_Duplicate_Idempotent()
    {
        var sessionId = await CheckInAsync(TenantA, CustomerX);
        var sub = NewSubscriber();
        var payload = ConsentRevoked(CustomerX);

        await sub.HandleConsentRevokedAsync(payload, CancellationToken.None);
        var afterFirst = await SessionEndedEventsAsync();
        await sub.HandleConsentRevokedAsync(payload, CancellationToken.None);
        await sub.HandleConsentRevokedAsync(payload, CancellationToken.None);

        Assert.Equal(afterFirst, await SessionEndedEventsAsync());
        var s = await LoadSessionAsync(sessionId);
        Assert.Equal(PriorityVisitSessionStatus.Cancelled, s!.Status);
    }

    // ── T7: malformed payload → ACK skip, không throw ──────────────────────────

    [Fact(DisplayName = "T7: malformed payload (bad json / missing customerId) → ACK skip, không throw")]
    public async Task T7_Malformed_AckSkip()
    {
        var sessionId = await CheckInAsync(TenantA, CustomerX);
        var sub = NewSubscriber();

        await sub.HandleConsentRevokedAsync(Encoding.UTF8.GetBytes("{not json"), CancellationToken.None);
        await sub.HandleConsentRevokedAsync(Encoding.UTF8.GetBytes("{\"purpose\":\"Presence\"}"), CancellationToken.None);
        await sub.HandleModeOffAsync(Encoding.UTF8.GetBytes("garbage"), CancellationToken.None);
        await sub.HandleModeOffAsync(Encoding.UTF8.GetBytes("{\"tenantId\":\"" + TenantA + "\"}"), CancellationToken.None);

        var s = await LoadSessionAsync(sessionId);
        Assert.True(s!.IsOpen(), "malformed events must not close the session");
    }

    // ── T11 (service-level e2e): closed session → GetActiveSessionAsync null ────

    [Fact(DisplayName = "T11: sau consent.revoked → GetActiveSessionAsync trả null (end-to-end service level)")]
    public async Task T11_ClosedSession_NotActiveAnymore()
    {
        var sessionId = await CheckInAsync(TenantA, CustomerX);
        var sub = NewSubscriber();

        await sub.HandleConsentRevokedAsync(ConsentRevoked(CustomerX), CancellationToken.None);

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
        var active = await svc.GetActiveSessionAsync(TenantA, CustomerX, DateTime.UtcNow, CancellationToken.None);
        Assert.Null(active);

        // Acknowledged session cũng phải đóng (IsOpen covers Acknowledged/Assigned).
        var session2 = await CheckInAsync(TenantA, CustomerX);
        using var scope2 = _sp.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var s2 = await db2.PriorityVisitSessions.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == session2);
        s2.Acknowledge(Guid.NewGuid(), DateTime.UtcNow);
        await db2.SaveChangesAsync();

        await sub.HandleConsentRevokedAsync(ConsentRevoked(CustomerX), CancellationToken.None);
        var s2After = await LoadSessionAsync(session2);
        Assert.Equal(PriorityVisitSessionStatus.Cancelled, s2After!.Status);
    }
}
