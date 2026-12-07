using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// CAFE TAKE-AWAY W2 — PickupCodeStoreService (ShopERP app-layer SQLite):
/// lưu/đọc mã lấy đồ theo orderId (NATS payload PickupCode từ W3-1 Gateway).
/// Raw DDL idempotent (pattern metering) — tránh EF migration drift.
/// </summary>
public class PickupCodeStoreServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PickupCodeStoreServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddDbContext<ShopERPDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<PickupCodeStoreService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose() { _sp.Dispose(); _connection.Dispose(); }

    private PickupCodeStoreService Svc(IServiceScope s) => s.ServiceProvider.GetRequiredService<PickupCodeStoreService>();

    [Fact(DisplayName = "W2: lưu + đọc mã lấy đồ theo orderId round-trip")]
    public async Task Save_And_Get_Roundtrip()
    {
        using var scope = _sp.CreateScope();
        var svc = Svc(scope);
        var orderId = Guid.NewGuid();
        await svc.UpsertAsync(orderId, "A042");
        Assert.Equal("A042", await svc.GetAsync(orderId));
        Assert.Null(await svc.GetAsync(Guid.NewGuid()));
    }

    [Fact(DisplayName = "W2: upsert idempotent — cùng order lưu lại giữ mã cũ")]
    public async Task Upsert_Idempotent()
    {
        using var scope = _sp.CreateScope();
        var svc = Svc(scope);
        var orderId = Guid.NewGuid();
        await svc.UpsertAsync(orderId, "A001");
        await svc.UpsertAsync(orderId, "A999"); // payload trùng/retry — không đè
        Assert.Equal("A001", await svc.GetAsync(orderId));
    }

    [Fact(DisplayName = "W2: aging calc — quá prep-time ×1 vàng, ×2 đỏ, trong hạn bình thường")]
    public void Aging_Levels()
    {
        Assert.Equal("normal", KitchenAgingHelper.AgingLevel(TimeSpan.FromMinutes(3), prepMinutes: 10));
        Assert.Equal("warn", KitchenAgingHelper.AgingLevel(TimeSpan.FromMinutes(12), prepMinutes: 10));
        Assert.Equal("critical", KitchenAgingHelper.AgingLevel(TimeSpan.FromMinutes(21), prepMinutes: 10));
    }

    // ── FR-S3: ETA → outbox "OrderEtaSet" → PG PickupCodeRecords.EtaMinutes ──

    private sealed class FakeOutbox : VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository
    {
        public VanAn.Shared.Domain.OutboxEvent? Last;
        public Task EnqueueAsync(VanAn.Shared.Domain.OutboxEvent e, CancellationToken ct = default)
        { Last = e; return Task.CompletedTask; }
        public Task<List<VanAn.Shared.Domain.OutboxEvent>> GetPendingEventsAsync(int batchSize = 50, CancellationToken ct = default)
            => Task.FromResult(new List<VanAn.Shared.Domain.OutboxEvent>());
        public Task MarkAsProcessedAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task MarkAsFailedAsync(Guid id, string errorDetails, CancellationToken ct = default) => Task.CompletedTask;
        public Task<VanAn.Shared.Domain.OutboxEvent?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<VanAn.Shared.Domain.OutboxEvent?>(null);
        public Task<List<VanAn.Shared.Domain.OutboxEvent>> GetUnackedEventsAsync(DateTime resendAfterUtc, int maxResends, int batchSize = 50, CancellationToken ct = default)
            => Task.FromResult(new List<VanAn.Shared.Domain.OutboxEvent>());
        public Task MarkSyncedAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task BumpSyncResendAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact(DisplayName = "FR-S3: EnqueueEtaAsync đẩy outbox OrderEtaSet {orderId, tenantId, etaMinutes}")]
    public async Task EnqueueEta_Writes_Outbox_Event()
    {
        var fake = new FakeOutbox();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var svc = new PickupCodeStoreService(db, fake);
        var tenantId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

        await svc.EnqueueEtaAsync(tenantId, orderId, 10);

        Assert.NotNull(fake.Last);
        Assert.Equal("OrderEtaSet", fake.Last!.EventType);
        var payload = System.Text.Json.JsonDocument.Parse(fake.Last.EventData).RootElement;
        Assert.Equal(orderId, payload.GetProperty("orderId").GetGuid());
        Assert.Equal(10, payload.GetProperty("etaMinutes").GetInt32());
    }

    [Fact(DisplayName = "FR-S3: EnqueueEtaAsync fail-open — không outbox hoặc minutes<=0 → no-op")]
    public async Task EnqueueEta_NoOp_Safely()
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var svc = new PickupCodeStoreService(db, null);
        await svc.EnqueueEtaAsync(Guid.NewGuid(), Guid.NewGuid(), 10); // không throw

        var svc2 = new PickupCodeStoreService(db, new FakeOutbox());
        await svc2.EnqueueEtaAsync(Guid.NewGuid(), Guid.NewGuid(), 0); // minutes<=0 → no-op
    }
}