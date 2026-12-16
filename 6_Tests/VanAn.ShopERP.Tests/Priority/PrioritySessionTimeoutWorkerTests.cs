using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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
/// PR2A §4.6 (T22–T24): PrioritySessionTimeoutWorker — poll 60s, batch 100,
/// per-session transaction, toggle BackgroundServices:Enable* default ON.
/// </summary>
public class PrioritySessionTimeoutWorkerTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTime T0 = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PrioritySessionTimeoutWorkerTests()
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

    /// <summary>Subclass testable: expone ExecuteAsync y permite forzar el toggle.</summary>
    private sealed class TestableWorker : PrioritySessionTimeoutWorker
    {
        public bool ToggleOn = true;
        public int Cycles;
        public Exception? LastError;
        public TestableWorker(IServiceProvider sp, IConfiguration config)
            : base(sp, config, NullLogger<PrioritySessionTimeoutWorker>.Instance) { }
        public Task Run(CancellationToken ct) => ExecuteAsync(ct);
        public Task<int> Cycle(DateTime now, CancellationToken ct) => ProcessDueSessionsAsync(now, ct);
        protected override async Task<int> ProcessDueSessionsAsync(DateTime now, CancellationToken ct)
        {
            Cycles++;
            try { return await base.ProcessDueSessionsAsync(now, ct); }
            catch (Exception ex) { LastError = ex; throw; }
        }
    }

    private static IConfiguration Config(int seconds = 60) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Priority:TimeoutWorkerIntervalSeconds"] = seconds.ToString()
        }).Build();

    [Fact(DisplayName = "T22 (worker): ciclo cierra sessions vencidas vía scope propio")]
    public async Task T22_Worker_Cycle_ClosesDue()
    {
        using (var scope = _sp.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
            await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr, UtcNow: T0), CancellationToken.None);
        }

        var worker = new TestableWorker(_sp, Config());
        var now = T0.AddHours(5);
        Assert.Equal(1, await worker.Cycle(now, CancellationToken.None));

        using var verifyScope = _sp.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(PriorityVisitSessionStatus.Expired, s.Status);
        Assert.Equal(PrioritySessionEndReason.Timeout, s.EndReason);
        Assert.Equal(1, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    [Fact(DisplayName = "T24 (worker): toggle OFF → ExecuteAsync no procesa sessions")]
    public async Task T24_Worker_ToggleOff_Skips()
    {
        // Seed con ExpiresAt en el pasado real — ExecuteAsync usa DateTime.UtcNow real.
        using (var seedScope = _sp.CreateScope())
        {
            var svc2 = seedScope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
            await svc2.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr,
                UtcNow: DateTime.UtcNow.AddHours(-5)), CancellationToken.None);
        }

        var toggle = (StubToggle)_sp.GetRequiredService<IBackgroundServiceToggleService>();
        toggle.Enabled = false;

        var worker = new TestableWorker(_sp, Config(15));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        await worker.Run(cts.Token);

        using var verifyScope = _sp.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(PriorityVisitSessionStatus.Active, s.Status); // nunca expiró
        Assert.Equal(0, await db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.EventType == EventTypes.PrioritySessionEnded));
    }

    [Fact(DisplayName = "T24b (worker): toggle ON → ExecuteAsync sí procesa (default ON)")]
    public async Task T24b_Worker_ToggleOn_Processes()
    {
        using (var scope = _sp.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
            await svc.CheckInAsync(new PriorityCheckInCommand(TenantA, CustomerX, PriorityCheckInMethod.Qr,
                UtcNow: DateTime.UtcNow.AddHours(-5)), CancellationToken.None);
        }

        var worker = new TestableWorker(_sp, Config(15));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(900));
        await worker.Run(cts.Token);

        Assert.True(worker.LastError is null, $"cycle threw: {worker.LastError}");
        Assert.True(worker.Cycles > 0, "worker never processed a cycle");

        using var verifyScope = _sp.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var s = await db.PriorityVisitSessions.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(PriorityVisitSessionStatus.Expired, s.Status);
    }
}
