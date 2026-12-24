using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NATS.Client;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR4A §4.2: grant revocation consumer — fail-closed khi session kết thúc hoặc
/// consent bị thu hồi. Subscribes:
///   vanan.shoperp.priority.session.ended  → revoke grants của session
///   vanan.cloud.consent.revoked           → revoke grants của customer theo purpose
/// Idempotent: ProcessedSyncEvents dedupe (PA-7 pattern) + Revoke domain no-op.
/// Degraded mode nếu NATS down — grant TTL (≤30 phút) vẫn bound thời gian sống.
/// </summary>
public class PriorityConciergeGrantRevocationSubscriber : BackgroundService
{
    private const string SubscriberName = "PriorityConciergeGrantRevocation";
    internal const string SessionEndedSubject = "vanan.shoperp.priority.session.ended";
    internal const string ConsentRevokedSubject = "vanan.cloud.consent.revoked";

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PriorityConciergeGrantRevocationSubscriber> _logger;
    private IConnection? _connection;

    public PriorityConciergeGrantRevocationSubscriber(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<PriorityConciergeGrantRevocationSubscriber> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var url = _configuration.GetValue<string>("Nats:Url")
            ?? _configuration.GetValue<string>("NATS:Url")
            ?? _configuration.GetValue<string>("NATS__Url")
            ?? "nats://localhost:4222";

        try
        {
            var opts = ConnectionFactory.GetDefaultOptions();
            opts.Url = url;
            opts.MaxReconnect = 5;
            opts.ReconnectWait = 2000;
            opts.Name = "vanan-gateway-priority-grant-revocation";

            _connection = new ConnectionFactory().CreateConnection(opts);
            _ = _connection.SubscribeAsync(SessionEndedSubject, async (_, args) =>
                await HandleAsync(args.Message.Data, args.Message.Subject, stoppingToken));
            _ = _connection.SubscribeAsync(ConsentRevokedSubject, async (_, args) =>
                await HandleAsync(args.Message.Data, args.Message.Subject, stoppingToken));

            _logger.LogInformation(
                "PriorityConciergeGrantRevocationSubscriber connected {Url} → {S1} + {S2}",
                url, SessionEndedSubject, ConsentRevokedSubject);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "PriorityConciergeGrantRevocationSubscriber: NATS unavailable — degraded (grant TTL still bounds).");
        }

        return Task.CompletedTask;
    }

    /// <summary>Internal for tests — processes one revocation message.</summary>
    internal async Task HandleAsync(byte[] data, string subject, CancellationToken ct)
    {
        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(Encoding.UTF8.GetString(data));
        }
        catch (JsonException)
        {
            _logger.LogWarning("ConciergeGrantRevocation: malformed payload ({Subject}) — drop", subject);
            return;
        }
        using var doc = parsed;

        Guid? eventId = doc.RootElement.TryGetProperty("eventId", out var e) && e.TryGetGuid(out var eg) ? eg : null;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityConciergeCallService>();

        if (eventId.HasValue
            && await db.ProcessedSyncEvents.IgnoreQueryFilters().AnyAsync(x => x.EventId == eventId.Value && x.Subscriber == SubscriberName, ct))
        {
            return; // already ingested
        }

        var revoked = 0;
        try
        {
            if (subject == SessionEndedSubject)
            {
                if (!doc.RootElement.TryGetProperty("sessionId", out var s) || !s.TryGetGuid(out var sessionId)
                    || !doc.RootElement.TryGetProperty("tenantId", out var t) || !t.TryGetGuid(out var tenantId))
                    return;
                revoked = await svc.RevokeForSessionEndAsync(tenantId, sessionId, "session_ended", ct);
            }
            else if (subject == ConsentRevokedSubject)
            {
                if (!doc.RootElement.TryGetProperty("customerId", out var c) || !c.TryGetGuid(out var customerId))
                    return;
                var purposeStr = doc.RootElement.TryGetProperty("purpose", out var p) ? p.GetString() : null;
                if (!Enum.TryParse<ConsentPurposeKind>(purposeStr, ignoreCase: true, out var purpose))
                    return;
                revoked = await svc.RevokeForCustomerConsentAsync(customerId, purpose, "consent_revoked", ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "ConciergeGrantRevocation transient failure ({Subject})", subject);
            return; // not consumed — upstream resend keeps consistency
        }

        if (eventId.HasValue)
        {
            try
            {
                db.ProcessedSyncEvents.Add(new ProcessedSyncEvent
                {
                    EventId = eventId.Value,
                    Subscriber = SubscriberName,
                    Subject = subject,
                    EventType = subject == SessionEndedSubject ? "PrioritySessionEnded" : "ConsentRevoked",
                    ProcessedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // concurrent dup insert → treated as processed
            }
        }

        if (revoked > 0)
            _logger.LogInformation("ConciergeGrantRevocation: revoked {Count} grant(s) via {Subject}", revoked, subject);
    }

    public override void Dispose()
    {
        _connection?.Dispose();
        base.Dispose();
    }
}
