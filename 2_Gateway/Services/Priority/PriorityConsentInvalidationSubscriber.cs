using System.Text;
using System.Text.Json;
using NATS.Client;

namespace VanAn.Gateway.Services.Priority;

/// <summary>Outcome of one invalidation message — lets tests assert drop-vs-process.</summary>
public enum PriorityInvalidationResult
{
    /// <summary>Valid payload → cache invalidated (idempotent).</summary>
    Invalidated = 1,
    /// <summary>Malformed/missing customerId → permanent error; dropped to avoid a poison loop.</summary>
    DroppedInvalidPayload = 2,
    /// <summary>Transient failure — message is not consumed (redelivery-safe).</summary>
    TransientError = 3
}

/// <summary>
/// PR1B (card §4.2): NATS invalidation subscriber. Listens to the PR1A outbox events
/// published by NatsSyncWorker with prefix "cloud":
///   vanan.cloud.consent.&gt;        — ConsentGranted / ConsentRevoked
///   vanan.cloud.sharing.grant.&gt;  — SharingGrantCreated / SharingGrantRevoked
///
/// Lifecycle follows DataSyncSubscriber: degraded mode when NATS is unavailable, one shared
/// subscription connection, per-message dispatch. Semantics:
/// - invalid payload (no/invalid customerId) → warn + drop (permanent, no poison loop);
/// - valid payload → InvalidateCustomer (idempotent — duplicates are safe, no dedup table);
/// - transient exception → error log, message not consumed.
///
/// Revocation guarantee: immediate via this channel when NATS is up; bounded ≤ positive
/// TTL (30s) by cache expiry when NATS is down (card §4.3 — accepted eventual window).
/// </summary>
public class PriorityConsentInvalidationSubscriber : BackgroundService
{
    internal const string ConsentSubject = "vanan.cloud.consent.>";
    internal const string SharingGrantSubject = "vanan.cloud.sharing.grant.>";

    private readonly PriorityAccessDecisionCache _cache;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PriorityConsentInvalidationSubscriber> _logger;
    private IConnection? _subscriptionConnection;

    public PriorityConsentInvalidationSubscriber(
        PriorityAccessDecisionCache cache,
        IConfiguration configuration,
        ILogger<PriorityConsentInvalidationSubscriber> logger)
    {
        _cache = cache;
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
            opts.Name = "vanan-gateway-priority-invalidation-subscriber";

            _subscriptionConnection = new ConnectionFactory().CreateConnection(opts);

            _ = _subscriptionConnection.SubscribeAsync(ConsentSubject, async (_, args) =>
            {
                await HandleMessageAsync(args.Message.Data, args.Message.Subject, stoppingToken);
            });
            _ = _subscriptionConnection.SubscribeAsync(SharingGrantSubject, async (_, args) =>
            {
                await HandleMessageAsync(args.Message.Data, args.Message.Subject, stoppingToken);
            });

            _logger.LogInformation(
                "PriorityConsentInvalidationSubscriber connected to NATS {Url}, subscribed to {Consent} + {Grants}",
                url, ConsentSubject, SharingGrantSubject);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "PriorityConsentInvalidationSubscriber: NATS unavailable at {Url}. Running degraded — TTL expiry still bounds revocation.",
                url);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Handles one consent/sharing-grant event. Internal for VanAn.Core.Tests (InternalsVisibleTo).
    /// </summary>
    internal Task<PriorityInvalidationResult> HandleMessageAsync(byte[] data, string subject, CancellationToken cancellationToken)
    {
        try
        {
            string json = Encoding.UTF8.GetString(data);
            using JsonDocument doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("customerId", out var customerProp)
                || customerProp.ValueKind != JsonValueKind.String
                || !customerProp.TryGetGuid(out var customerId)
                || customerId == Guid.Empty)
            {
                // Permanent error → drop. Retrying a malformed payload only creates a poison loop.
                _logger.LogWarning(
                    "PriorityConsentInvalidationSubscriber: invalid payload (subject={Subject}) — dropping",
                    subject);
                return Task.FromResult(PriorityInvalidationResult.DroppedInvalidPayload);
            }

            _cache.InvalidateCustomer(customerId);
            _logger.LogInformation(
                "Priority consent invalidation applied: customer={CustomerId} subject={Subject}",
                customerId, subject);
            return Task.FromResult(PriorityInvalidationResult.Invalidated);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex,
                "PriorityConsentInvalidationSubscriber: malformed JSON (subject={Subject}) — dropping",
                subject);
            return Task.FromResult(PriorityInvalidationResult.DroppedInvalidPayload);
        }
        catch (Exception ex)
        {
            // Transient — do not consume; upstream resend/TTL keeps the system consistent.
            _logger.LogError(ex,
                "PriorityConsentInvalidationSubscriber: transient failure (subject={Subject})",
                subject);
            return Task.FromResult(PriorityInvalidationResult.TransientError);
        }
    }

    public override void Dispose()
    {
        _subscriptionConnection?.Dispose();
        base.Dispose();
    }
}
