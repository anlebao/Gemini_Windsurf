using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client;
using System.Text;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// PA-7 (edge cell write-path): receives central-ingest ACKs on
    /// "vanan.cloud.cell.synced.{shopInstanceId}" and stamps
    /// OutboxMessage.SyncedAt — the end-to-end "central committed" signal.
    ///
    /// Flow: cell outbox → NatsSyncWorker (header X-Outbox-Event-Id) →
    ///   leaf → hub → central NATS → DataSyncSubscriber (dedup + ingest) →
    ///   ACK publish → leaf back to cell → THIS subscriber → SyncedAt.
    /// Unacked events are resent by NatsSyncWorker (Sync__AwaitAck).
    /// </summary>
    public class CellSyncAckSubscriber : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly IConfiguration _configuration;
        private readonly ILogger<CellSyncAckSubscriber> _logger;
        private IConnection? _connection;

        public CellSyncAckSubscriber(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILogger<CellSyncAckSubscriber> logger)
        {
            _serviceProvider = serviceProvider;
            _configuration = configuration;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!Guid.TryParse(
                    _configuration.GetValue<string>("ShopInstance:Id")
                        ?? Environment.GetEnvironmentVariable("SHOP_INSTANCE_ID"),
                    out Guid shopInstanceId) || shopInstanceId == Guid.Empty)
            {
                _logger.LogWarning(
                    "CellSyncAckSubscriber: SHOP_INSTANCE_ID not configured — ACK subscription disabled");
                return;
            }

            string subject = $"vanan.cloud.cell.synced.{shopInstanceId}";
            string url = _configuration.GetValue<string>("Nats:Url")
                ?? _configuration.GetValue<string>("NATS:Url")
                ?? _configuration.GetValue<string>("NATS__Url")
                ?? _configuration.GetValue<string>("ConnectionStrings:Nats")
                ?? "nats://localhost:4222";

            int retryDelay = 2000;
            const int maxRetryDelay = 30000;

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _connection = CreateConnection(url);
                    _ = _connection.SubscribeAsync(subject, async (sender, args) =>
                    {
                        await HandleAckAsync(args.Message.Data, stoppingToken);
                    });
                    RecordSubscription(subject);

                    _logger.LogInformation(
                        "CellSyncAckSubscriber connected to NATS {Url}, subscribed to {Subject} (ShopInstanceId={ShopInstanceId})",
                        url, subject, shopInstanceId);

                    await Task.Delay(Timeout.Infinite, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "CellSyncAckSubscriber: NATS unavailable at {Url}. Retrying in {RetryDelay}ms.",
                        url, retryDelay);
                    try
                    {
                        await Task.Delay(retryDelay, stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    retryDelay = Math.Min(retryDelay * 2, maxRetryDelay);
                }
            }

            _logger.LogInformation("CellSyncAckSubscriber stopped.");
        }

        /// <summary>Extracted for tests — production creates a real NATS connection.</summary>
        protected virtual IConnection CreateConnection(string url)
        {
            var opts = ConnectionFactory.GetDefaultOptions();
            opts.Url = url;
            opts.MaxReconnect = 5;
            opts.ReconnectWait = 2000;
            opts.Name = "vanan-cell-sync-ack-subscriber";
            return new ConnectionFactory().CreateConnection(opts);
        }

        /// <summary>Records the subscribed subject. Test subclasses override to capture.</summary>
        protected virtual void RecordSubscription(string subject) { }

        /// <summary>ACK payload: { outboxEventId, eventType, syncedAt } → stamp SyncedAt.</summary>
        internal async Task HandleAckAsync(byte[] data, CancellationToken cancellationToken)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(data));
                if (!doc.RootElement.TryGetProperty("outboxEventId", out var idProp)
                    || !Guid.TryParse(idProp.GetString(), out Guid eventId))
                {
                    _logger.LogWarning("CellSyncAckSubscriber: malformed ACK payload — no outboxEventId");
                    return;
                }

                using IServiceScope scope = _serviceProvider.CreateScope();
                var outbox = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();
                await outbox.MarkSyncedAsync(eventId, cancellationToken);
                _logger.LogDebug("CellSyncAckSubscriber: marked SyncedAt for {EventId}", eventId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CellSyncAckSubscriber: failed to handle ACK");
            }
        }
    }
}
