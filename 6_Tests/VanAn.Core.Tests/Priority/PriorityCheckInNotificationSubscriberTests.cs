using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NATS.Client;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §4.4/§6): Gateway subscriber for owner notification center — T11, T12.
/// Consumes "vanan.shoperp.priority.check.in.completed", dedups via ProcessedSyncEvent,
/// creates ONE TenantNotification with NotificationCategory.Priority — body carries no PII.
/// </summary>
public class PriorityCheckInNotificationSubscriberTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid SessionId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid EventId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private const string Subject = "vanan.shoperp.priority.check.in.completed";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _rootSp;

    public PriorityCheckInNotificationSubscriberTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<VanAnDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<VanAnDbContext>());
        services.AddScoped<INotificationCenterService>(sp =>
            new NotificationCenterService(
                sp.GetRequiredService<VanAnDbContext>(),
                NullLogger<NotificationCenterService>.Instance));
        _rootSp = services.BuildServiceProvider();
        using var scope = _rootSp.CreateScope();
        scope.ServiceProvider.GetRequiredService<VanAnDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _rootSp.Dispose();
        _connection.Dispose();
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId { get; private set; } = TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }

    private PriorityCheckInNotificationSubscriber NewSubscriber()
        => new(_rootSp,
               new ConfigurationBuilder().Build(),
               NullLogger<PriorityCheckInNotificationSubscriber>.Instance);

    private static byte[] Payload(Guid eventId) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
    {
        eventId,
        sessionId = SessionId,
        tenantId = TenantA,
        customerId = Guid.NewGuid(),          // present in the outbox event — must NOT leak into notification body
        method = "Qr",
        occurredAtUtc = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Utc),
        correlationId = SessionId
    }));

    private static MsgHeader Header(Guid eventId)
    {
        var h = new MsgHeader();
        h[NatsSyncWorker.HeaderEventId] = eventId.ToString();
        return h;
    }

    // ── T11: dedup via ProcessedSyncEvent + Reference idempotency ────────────

    [Fact(DisplayName = "T11: duplicate eventId (header or payload) → exactly 1 TenantNotification, category Priority, no PII")]
    public async Task T11_Duplicate_Single_Notification()
    {
        var sub = NewSubscriber();

        var r1 = await sub.HandleMessageAsync(Payload(EventId), Subject, Header(EventId), CancellationToken.None);
        var r2 = await sub.HandleMessageAsync(Payload(EventId), Subject, Header(EventId), CancellationToken.None);
        var r3 = await sub.HandleMessageAsync(Payload(EventId), Subject, Header(EventId), CancellationToken.None);

        Assert.Equal(PriorityOwnerNotifyResult.Notified, r1);
        Assert.Equal(PriorityOwnerNotifyResult.Duplicate, r2);
        Assert.Equal(PriorityOwnerNotifyResult.Duplicate, r3);

        using var scope = _rootSp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var notifications = await db.TenantNotifications.IgnoreQueryFilters().ToListAsync();
        var n = Assert.Single(notifications);
        Assert.Equal(NotificationCategory.Priority, n.Category);
        Assert.Equal("PriorityVisitSession", n.ReferenceType);
        Assert.Equal(SessionId, n.ReferenceId);
        Assert.Equal("/priority/inbox", n.ActionUrl);
        Assert.Equal(new TenantId(TenantA), n.TenantId);

        // Body carries no customer identifiers (B10/card §4.4).
        Assert.DoesNotContain("customerId", n.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("customerId", n.Title, StringComparison.OrdinalIgnoreCase);

        // ProcessedSyncEvent recorded the eventId.
        Assert.True(await db.ProcessedSyncEvents.IgnoreQueryFilters()
            .AnyAsync(e => e.EventId == EventId));
    }

    [Fact(DisplayName = "T11b: eventId in payload only (no header) still dedups")]
    public async Task T11b_Payload_EventId_Dedup()
    {
        var sub = NewSubscriber();
        var r1 = await sub.HandleMessageAsync(Payload(EventId), Subject, null, CancellationToken.None);
        var r2 = await sub.HandleMessageAsync(Payload(EventId), Subject, null, CancellationToken.None);
        Assert.Equal(PriorityOwnerNotifyResult.Notified, r1);
        Assert.Equal(PriorityOwnerNotifyResult.Duplicate, r2);

        using var scope = _rootSp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        Assert.Equal(1, await db.TenantNotifications.IgnoreQueryFilters().CountAsync());
    }

    [Fact(DisplayName = "T11c: malformed payload → dropped (permanent, no poison loop); missing ids → dropped")]
    public async Task T11c_Invalid_Dropped()
    {
        var sub = NewSubscriber();
        var r1 = await sub.HandleMessageAsync(
            Encoding.UTF8.GetBytes("{not json"), Subject, null, CancellationToken.None);
        var r2 = await sub.HandleMessageAsync(
            Encoding.UTF8.GetBytes("{\"eventId\":\"" + Guid.NewGuid() + "\"}"), Subject, null, CancellationToken.None);
        Assert.Equal(PriorityOwnerNotifyResult.DroppedInvalidPayload, r1);
        Assert.Equal(PriorityOwnerNotifyResult.DroppedInvalidPayload, r2);

        using var scope = _rootSp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        Assert.Equal(0, await db.TenantNotifications.IgnoreQueryFilters().CountAsync());
    }

    // ── T12: category Priority=11 append-only, existing values intact ────────

    [Fact(DisplayName = "T12: NotificationCategory.Priority == 11; existing 1–10 unchanged; name serializes 'Priority'")]
    public void T12_Enum_AppendOnly()
    {
        Assert.Equal(11, (int)NotificationCategory.Priority);
        Assert.Equal("Priority", NotificationCategory.Priority.ToString());
        Assert.Equal(NotificationCategory.Priority, (NotificationCategory)11);

        // Existing values unchanged (append-only contract — no reorder).
        Assert.Equal(1, (int)NotificationCategory.OrderStatus);
        Assert.Equal(2, (int)NotificationCategory.Loyalty);
        Assert.Equal(3, (int)NotificationCategory.Promotion);
        Assert.Equal(4, (int)NotificationCategory.Gift);
        Assert.Equal(5, (int)NotificationCategory.System);
        Assert.Equal(6, (int)NotificationCategory.Security);
        Assert.Equal(7, (int)NotificationCategory.Chat);
        Assert.Equal(8, (int)NotificationCategory.Booking);
        Assert.Equal(9, (int)NotificationCategory.Payment);
        Assert.Equal(10, (int)NotificationCategory.BizReg);
    }

    // ── T13: cross-subscriber dedupe isolation (RACE fix 2026-12-24) ─────────
    // Regression cho silent-drop bug: cùng eventId đã được subscriber KHÁC (DataSync)
    // xử lý → notification subscriber vẫn PHẢI xử lý của chính mình. Trước fix,
    // PK đơn EventId khiến dedupe check của notification thấy row của DataSync → skip
    // (silent drop) hoặc race insert → duplicate key crash.

    [Fact(DisplayName = "T13: eventId đã xử lý bởi subscriber khác (DataSync) → notification vẫn xử lý độc lập")]
    public async Task T13_CrossSubscriber_IndependentProcessing()
    {
        // Pre-seed row như DataSync đã ingest cùng eventId (khác Subscriber).
        using (var seedScope = _rootSp.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<VanAnDbContext>();
            seedDb.ProcessedSyncEvents.Add(new VanAn.CoreHub.Infrastructure.ProcessedSyncEvent
            {
                EventId = EventId,
                Subscriber = "DataSync",
                Subject = Subject,
                EventType = "PriorityCheckInCompleted",
                ProcessedAt = DateTime.UtcNow
            });
            await seedDb.SaveChangesAsync();
        }

        var sub = NewSubscriber();
        var r1 = await sub.HandleMessageAsync(Payload(EventId), Subject, Header(EventId), CancellationToken.None);
        Assert.Equal(PriorityOwnerNotifyResult.Notified, r1);

        using var scope = _rootSp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        Assert.Equal(1, await db.TenantNotifications.IgnoreQueryFilters().CountAsync());
        // 2 rows cùng EventId, khác Subscriber — composite key cho phép.
        Assert.Equal(2, await db.ProcessedSyncEvents.IgnoreQueryFilters()
            .CountAsync(e => e.EventId == EventId));
    }

    [Fact(DisplayName = "T13b: redelivery cùng subscriber vẫn dedupe (composite key không phá idempotency)")]
    public async Task T13b_SameSubscriber_StillDedupes()
    {
        var sub = NewSubscriber();
        var r1 = await sub.HandleMessageAsync(Payload(EventId), Subject, Header(EventId), CancellationToken.None);
        var r2 = await sub.HandleMessageAsync(Payload(EventId), Subject, Header(EventId), CancellationToken.None);
        Assert.Equal(PriorityOwnerNotifyResult.Notified, r1);
        Assert.Equal(PriorityOwnerNotifyResult.Duplicate, r2);

        using var scope = _rootSp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        Assert.Equal(1, await db.TenantNotifications.IgnoreQueryFilters().CountAsync());
        Assert.Equal(1, await db.ProcessedSyncEvents.IgnoreQueryFilters()
            .CountAsync(e => e.EventId == EventId));
    }
}
