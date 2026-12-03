using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NATS.Client;
using VanAn.ShopERP.Modules.CustomerContext;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// CC-claim (2026-12-03): Subscribes to NATS "vanan.cloud.vehicle.claimed.*" events
    /// published by Gateway GuardService.ClaimAsync. Gắn CustomerId vào StoreVisitEvent
    /// đã ghi lúc guard issue — khách claim QR là tự động "được nhận diện" tại quầy.
    ///
    /// Subject: vanan.cloud.vehicle.claimed.{tenantId} (wildcard subscription — all tenants).
    /// Pattern: LoyaltySyncSubscriber — scoped IVisitClaimHandler per message.
    /// </summary>
    public class VehicleClaimSyncSubscriber : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly IConfiguration _configuration;
        private readonly ILogger<VehicleClaimSyncSubscriber> _logger;
        private readonly VanAn.CoreHub.Services.IBackgroundServiceToggleService _toggleService;
        private IConnection? _subscriptionConnection;

        public VehicleClaimSyncSubscriber(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILogger<VehicleClaimSyncSubscriber> logger,
            VanAn.CoreHub.Services.IBackgroundServiceToggleService toggleService)
        {
            _serviceProvider = serviceProvider;
            _configuration = configuration;
            _logger = logger;
            _toggleService = toggleService;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            string subject = "vanan.cloud.vehicle.claimed.>";

            string url = _configuration.GetValue<string>("Nats:Url")
                ?? _configuration.GetValue<string>("NATS:Url")
                ?? _configuration.GetValue<string>("NATS__Url")
                ?? _configuration.GetValue<string>("ConnectionStrings:Nats")
                ?? "nats://localhost:4222";

            try
            {
                _subscriptionConnection = CreateSubscriptionConnection(url);
                _ = _subscriptionConnection.SubscribeAsync(subject, async (sender, args) =>
                {
                    await HandleClaimAsync(args.Message.Data, stoppingToken);
                });
                RecordSubscription(subject);

                _logger.LogInformation(
                    "VehicleClaimSyncSubscriber connected to NATS {Url}, subscribed to {Subject}",
                    url, subject);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "VehicleClaimSyncSubscriber: NATS unavailable at {Url}. Degraded mode — claim auto-assign sẽ resume khi NATS có lại. Subject: {Subject}",
                    url, subject);
            }

            return Task.CompletedTask;
        }

        internal async Task HandleClaimAsync(byte[] data, CancellationToken cancellationToken)
        {
            if (!await _toggleService.IsEnabledAsync("VehicleClaimSyncSubscriber", cancellationToken))
                return;

            try
            {
                var evt = JsonSerializer.Deserialize<VehicleClaimedEventPayload>(
                    Encoding.UTF8.GetString(data),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (evt is null || evt.TenantId == Guid.Empty || evt.CustomerId == Guid.Empty)
                {
                    _logger.LogWarning("VehicleClaimSyncSubscriber: payload thiếu tenantId/customerId — bỏ qua");
                    return;
                }

                using IServiceScope scope = _serviceProvider.CreateScope();
                var handler = scope.ServiceProvider.GetRequiredService<IVisitClaimHandler>();
                var handled = await handler.HandleAsync(
                    new VehicleClaimedEvent(
                        evt.TenantId, evt.VehicleSessionId, evt.CustomerId,
                        evt.PlateNumber, evt.IssuedAtUtc, evt.ClaimedAtUtc),
                    cancellationToken);

                _logger.LogDebug(
                    "VehicleClaimSyncSubscriber: claim session {SessionId} customer {CustomerId} handled={Handled}",
                    evt.VehicleSessionId, evt.CustomerId, handled);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "VehicleClaimSyncSubscriber: failed to handle vehicle.claimed message");
            }
        }

        /// <summary>
        /// Creates the NATS subscription connection. Extracted as protected virtual
        /// to enable testing without a real NATS server (test subclass overrides).
        /// </summary>
        protected virtual IConnection CreateSubscriptionConnection(string url)
        {
            var opts = ConnectionFactory.GetDefaultOptions();
            opts.Url = url;
            opts.MaxReconnect = 5;
            opts.ReconnectWait = 2000;
            opts.Name = "vanan-shoperp-vehicle-claim-sync-subscriber";
            return new ConnectionFactory().CreateConnection(opts);
        }

        /// <summary>
        /// Records a subscribed subject string. Test subclasses override to capture
        /// the subject for assertion. Production implementation is a no-op.
        /// </summary>
        protected virtual void RecordSubscription(string subject) { }

        public override void Dispose()
        {
            _subscriptionConnection?.Dispose();
            base.Dispose();
            GC.SuppressFinalize(this);
        }

        /// <summary>DTO khớp payload publish từ GuardService.PublishVehicleClaimedAsync (camelCase).</summary>
        private sealed class VehicleClaimedEventPayload
        {
            public Guid TenantId { get; set; }
            public Guid VehicleSessionId { get; set; }
            public Guid CustomerId { get; set; }
            public string? PlateNumber { get; set; }
            public DateTime IssuedAtUtc { get; set; }
            public DateTime ClaimedAtUtc { get; set; }
        }
    }
}
