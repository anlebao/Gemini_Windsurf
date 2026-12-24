using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NATS.Client;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Services.Priority;

/// <summary>Outcome của một message — tests assert drop-vs-notify-vs-dedup.</summary>
public enum PriorityOwnerNotifyResult
{
    /// <summary>TenantNotification tạo mới cho owner.</summary>
    Notified = 1,
    /// <summary>eventId đã xử lý (ProcessedSyncEvent) — skip.</summary>
    Duplicate = 2,
    /// <summary>Payload hỏng/thiếu ids — permanent drop, không poison loop.</summary>
    DroppedInvalidPayload = 3,
    /// <summary>Lỗi tạm — không consume; upstream redelivery-safe.</summary>
    TransientError = 4
}

/// <summary>
/// PR2B (task card §4.4): owner in-app audit trail cho priority check-in.
/// Consume "vanan.shoperp.priority.check.in.completed" → TenantNotification
/// category Priority (11), ReferenceType "PriorityVisitSession", ReferenceId
/// sessionId, actionUrl /priority/inbox. Dedup bằng eventId qua ProcessedSyncEvent
/// (NATS header X-Outbox-Event-Id, fallback payload eventId) + Reference idempotency
/// của INotificationCenterService. Body KHÔNG chứa customerId/PII.
/// Lifecycle = DataSyncSubscriber/PriorityConsentInvalidationSubscriber: degraded
/// khi NATS down, một connection, per-message dispatch.
/// </summary>
public class PriorityCheckInNotificationSubscriber : BackgroundService
{
    internal const string Subject = "vanan.shoperp.priority.check.in.completed";
    private const string SubscriberName = "PriorityCheckInNotification";
    private const string Subscription = "vanan.shoperp.priority.check.in.>"; // trailing routingKey wildcard
    internal const string ReferenceType = "PriorityVisitSession";
    internal const string ActionUrl = "/priority/inbox";

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PriorityCheckInNotificationSubscriber> _logger;
    private IConnection? _subscriptionConnection;

    public PriorityCheckInNotificationSubscriber(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<PriorityCheckInNotificationSubscriber> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string url = _configuration.GetValue<string>("Nats:Url")
            ?? _configuration.GetValue<string>("NATS:Url")
            ?? _configuration.GetValue<string>("NATS__Url")
            ?? "nats://localhost:4222";

        try
        {
            var opts = ConnectionFactory.GetDefaultOptions();
            opts.Url = url;
            opts.MaxReconnect = 5;
            opts.ReconnectWait = 2000;
            opts.Name = "vanan-gateway-priority-checkin-notify";

            _subscriptionConnection = new ConnectionFactory().CreateConnection(opts);
            _ = _subscriptionConnection.SubscribeAsync(Subscription, async (_, args) =>
            {
                await HandleMessageAsync(args.Message.Data, args.Message.Subject, args.Message.Header, stoppingToken);
            });

            _logger.LogInformation(
                "PriorityCheckInNotificationSubscriber connected to NATS {Url}, subscribed {Subject}",
                url, Subscription);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "PriorityCheckInNotificationSubscriber: NATS unavailable at {Url}. Running degraded.", url);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Handles one check-in event. Internal for VanAn.Core.Tests (InternalsVisibleTo).
    /// </summary>
    internal async Task<PriorityOwnerNotifyResult> HandleMessageAsync(
        byte[] data, string subject, MsgHeader? header, CancellationToken cancellationToken)
    {
        // eventId: header trước, fallback payload.eventId (outbox payload luôn có).
        Guid? eventId = null;
        if (header is not null
            && Guid.TryParse(header[NatsSyncWorker.HeaderEventId], out var hid))
            eventId = hid;

        try
        {
            string json = Encoding.UTF8.GetString(data);
            using JsonDocument doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (eventId is null
                && root.TryGetProperty("eventId", out var eidProp)
                && eidProp.ValueKind == JsonValueKind.String
                && Guid.TryParse(eidProp.GetString(), out var pid))
                eventId = pid;

            if (!TryGetGuid(root, "tenantId", out var tenantId)
                || !TryGetGuid(root, "sessionId", out var sessionId)
                || tenantId == Guid.Empty || sessionId == Guid.Empty
                || eventId is null)
            {
                _logger.LogWarning(
                    "PriorityCheckInNotificationSubscriber: invalid payload (subject={Subject}) — dropping",
                    subject);
                return PriorityOwnerNotifyResult.DroppedInvalidPayload;
            }

            DateTime occurredAtUtc = DateTime.UtcNow;
            if (root.TryGetProperty("occurredAtUtc", out var occ)
                && occ.ValueKind == JsonValueKind.String
                && DateTime.TryParse(occ.GetString(), out var parsed))
                occurredAtUtc = parsed.ToUniversalTime();

            using var scope = _serviceProvider.CreateScope();
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<IVanAnDbContext>();

            // Dedup eventId → ProcessedSyncEvent (idempotent redelivery).
            if (await db.ProcessedSyncEvents.IgnoreQueryFilters()
                    .AnyAsync(e => e.EventId == eventId.Value && e.Subscriber == SubscriberName, cancellationToken))
            {
                _logger.LogDebug("Priority check-in notify dedup: eventId={EventId}", eventId);
                return PriorityOwnerNotifyResult.Duplicate;
            }

            // Tenant scope cho TenantNotification write (PG query filters).
            sp.GetRequiredService<ITenantProvider>().SetTenant(tenantId);

            var notificationCenter = sp.GetRequiredService<INotificationCenterService>();
            await notificationCenter.CreateForOwnerAsync(
                new TenantId(tenantId),
                NotificationCategory.Priority,
                "Khách Priority check-in",
                $"Có khách Priority check-in lúc {occurredAtUtc:HH:mm}. Mở inbox để xem thông tin được chia sẻ.",
                ActionUrl,
                ReferenceType,
                sessionId,
                ct: cancellationToken);

            db.ProcessedSyncEvents.Add(new ProcessedSyncEvent
            {
                EventId = eventId.Value,
                Subscriber = SubscriberName,
                Subject = subject,
                EventType = "PriorityCheckInCompleted",
                ProcessedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
            return PriorityOwnerNotifyResult.Notified;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex,
                "PriorityCheckInNotificationSubscriber: malformed JSON (subject={Subject}) — dropping", subject);
            return PriorityOwnerNotifyResult.DroppedInvalidPayload;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "PriorityCheckInNotificationSubscriber: transient failure (subject={Subject})", subject);
            return PriorityOwnerNotifyResult.TransientError;
        }
    }

    private static bool TryGetGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var p)
            && ((p.ValueKind == JsonValueKind.String && Guid.TryParse(p.GetString(), out value))
                || p.TryGetGuid(out value));
    }

    public override void Dispose()
    {
        _subscriptionConnection?.Dispose();
        base.Dispose();
    }
}
