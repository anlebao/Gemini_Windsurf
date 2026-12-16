using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client;
using System.Text;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// PR2F (SRS AC-04 "session đóng" + §7.3 "tắt Priority Mode → session đóng ngay"):
    /// NATS subscriber đóng <see cref="PriorityVisitSession"/> đang mở của customer khi
    /// Gateway phát event thu hồi quyền. Trước PR2F, opt-out/mode-off/consent-revoke chỉ
    /// chặn check-in mới — session Active sống tới 240min timeout.
    ///
    /// Subscriptions (PG outbox → NatsSyncWorker prefix "cloud"):
    ///   vanan.cloud.consent.revoked   — payload {customerId, purpose, scopeTenantId?};
    ///                                 chỉ xử lý purpose=Presence. scopeTenantId!=null →
    ///                                 chỉ tenant đó; null (global revoke/opt-out) → mọi
    ///                                 tenant trên shop instance này.
    ///   vanan.cloud.priority.mode.off — payload {customerId, tenantId}; mode là global
    ///                                 flag → đóng mọi open session của customer.
    ///
    /// Action: load open sessions (OpenSessionKey != null) → session.Cancel(now, reason)
    /// → save → enqueue PrioritySessionEnded outbox (cùng shape PR2A) → SignalR inbox
    /// refresh xảy ra qua đường PSE/outbox hiện có.
    ///
    /// Idempotent/fail-safe (theo card PR2F §2.3):
    ///   - Không có session open / đã đóng → no-op, ACK.
    ///   - Duplicate delivery → Cancel() throw trên session đã đóng được guard bằng
    ///     IsOpen() trước khi gọi — delivery lặp là no-op.
    ///   - Payload malformed → log + ACK (không retry loop).
    ///   - NATS down → degraded log; PrioritySessionTimeoutWorker vẫn là fallback cuối.
    /// Toggle: BackgroundServices:EnablePrioritySessionEndSubscriber (KnownServices, ON).
    /// </summary>
    public class PrioritySessionEndSubscriber : BackgroundService
    {
        public const string ServiceName = "PrioritySessionEndSubscriber";

        private const string ConsentRevokedSubject = "vanan.cloud.consent.revoked";
        private const string ModeOffSubject = "vanan.cloud.priority.mode.off";

        private static readonly JsonSerializerOptions PayloadJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private readonly IServiceProvider _serviceProvider;
        private readonly IConfiguration _configuration;
        private readonly ILogger<PrioritySessionEndSubscriber> _logger;
        private readonly IBackgroundServiceToggleService _toggleService;
        private IConnection? _subscriptionConnection;

        public PrioritySessionEndSubscriber(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILogger<PrioritySessionEndSubscriber> logger,
            IBackgroundServiceToggleService toggleService)
        {
            _serviceProvider = serviceProvider;
            _configuration = configuration;
            _logger = logger;
            _toggleService = toggleService;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            string url = _configuration.GetValue<string>("Nats:Url")
                ?? _configuration.GetValue<string>("NATS:Url")
                ?? _configuration.GetValue<string>("NATS__Url")
                ?? _configuration.GetValue<string>("ConnectionStrings:Nats")
                ?? "nats://localhost:4222";

            try
            {
                var options = ConnectionFactory.GetDefaultOptions();
                options.Url = url;
                options.Name = "vanan-shoperp-priority-session-end";
                _subscriptionConnection = new ConnectionFactory().CreateConnection(options);

                _ = _subscriptionConnection.SubscribeAsync(ConsentRevokedSubject, async (sender, args) =>
                {
                    await HandleConsentRevokedAsync(args.Message.Data, stoppingToken);
                });
                _ = _subscriptionConnection.SubscribeAsync(ModeOffSubject, async (sender, args) =>
                {
                    await HandleModeOffAsync(args.Message.Data, stoppingToken);
                });

                _logger.LogInformation(
                    "PrioritySessionEndSubscriber connected to NATS {Url}, subscribed to {ConsentSubject} + {ModeSubject}",
                    url, ConsentRevokedSubject, ModeOffSubject);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "PrioritySessionEndSubscriber: NATS unavailable at {Url}. Running in degraded mode — session-close will resume when NATS is available (timeout worker remains as fallback).",
                    url);
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// consent.revoked {eventId, customerId, purpose, purposeVersion, scopeTenantId?, occurredAtUtc}.
        /// Chỉ Presence revoke mới đóng session — các purpose khác (ProfileSharing...) không
        /// ảnh hưởng quyền "đang ở điểm" (card PR2F T2).
        /// </summary>
        internal async Task HandleConsentRevokedAsync(byte[] data, CancellationToken cancellationToken)
        {
            if (!await _toggleService.IsEnabledAsync(ServiceName, cancellationToken))
                return;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(data));
                var root = doc.RootElement;

                string? purpose = root.TryGetProperty("purpose", out var p) ? p.GetString() : null;
                if (!string.Equals(purpose, ConsentPurposeKind.Presence.ToString(), StringComparison.Ordinal))
                    return;

                if (!TryGetGuid(root, "customerId", out Guid customerId) || customerId == Guid.Empty)
                {
                    _logger.LogWarning("PrioritySessionEndSubscriber: consent.revoked missing customerId — ACK skip");
                    return;
                }

                // scopeTenantId absent/null → global revoke → đóng session trên mọi tenant của instance.
                Guid? scopeTenantId = TryGetGuid(root, "scopeTenantId", out Guid scoped) && scoped != Guid.Empty
                    ? scoped
                    : null;

                await EndOpenSessionsAsync(customerId, scopeTenantId, PrioritySessionEndReason.ConsentRevoked, cancellationToken);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "PrioritySessionEndSubscriber: malformed consent.revoked payload — ACK skip");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PrioritySessionEndSubscriber: failed handling consent.revoked");
            }
        }

        /// <summary>
        /// priority.mode.off {eventId, customerId, tenantId, occurredAtUtc} — mode là global
        /// flag → đóng mọi open session của customer bất kể tenant (card PR2F §2.2).
        /// </summary>
        internal async Task HandleModeOffAsync(byte[] data, CancellationToken cancellationToken)
        {
            if (!await _toggleService.IsEnabledAsync(ServiceName, cancellationToken))
                return;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(data));
                var root = doc.RootElement;

                if (!TryGetGuid(root, "customerId", out Guid customerId) || customerId == Guid.Empty)
                {
                    _logger.LogWarning("PrioritySessionEndSubscriber: priority.mode.off missing customerId — ACK skip");
                    return;
                }

                await EndOpenSessionsAsync(customerId, null, PrioritySessionEndReason.PriorityModeOff, cancellationToken);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "PrioritySessionEndSubscriber: malformed priority.mode.off payload — ACK skip");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PrioritySessionEndSubscriber: failed handling priority.mode.off");
            }
        }

        /// <summary>
        /// Đóng mọi open session của customer (tuỳ scope tenant) + enqueue
        /// PrioritySessionEnded. Open session được định danh bằng OpenSessionKey != null
        /// (unique-when-set, clear khi đóng) — re-check IsOpen() trước Cancel để
        /// duplicate delivery thành no-op.
        /// </summary>
        private async Task EndOpenSessionsAsync(
            Guid customerId,
            Guid? scopeTenantId,
            PrioritySessionEndReason reason,
            CancellationToken cancellationToken)
        {
            using IServiceScope scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

            var query = db.PriorityVisitSessions
                .IgnoreQueryFilters()
                .Where(s => s.CustomerId == customerId && s.OpenSessionKey != null);
            if (scopeTenantId.HasValue)
            {
                var tenant = new TenantId(scopeTenantId.Value);
                query = query.Where(s => s.TenantId == tenant);
            }

            var sessions = await query.ToListAsync(cancellationToken);
            var now = DateTime.UtcNow;
            int closed = 0;

            foreach (var session in sessions.Where(s => s.IsOpen()))
            {
                session.Cancel(now, reason);
                await outbox.EnqueueAsync(new OutboxEvent(
                    session.TenantId, new ElectronicInvoiceId(Guid.Empty),
                    EventTypes.PrioritySessionEnded,
                    JsonSerializer.Serialize(new
                    {
                        eventId = Guid.NewGuid(),
                        sessionId = session.Id,
                        tenantId = session.TenantId.Value,
                        customerId = session.CustomerId,
                        method = session.CheckInMethod.ToString(),
                        endReason = session.EndReason?.ToString(),
                        endedAtUtc = session.EndedAt,
                        occurredAtUtc = now
                    }, PayloadJson),
                    correlationId: session.Id), cancellationToken);
                closed++;
            }

            if (closed > 0)
            {
                _ = await db.SaveChangesAsync(cancellationToken);
                _logger.LogInformation(
                    "PrioritySessionEndSubscriber: closed {Count} open session(s) for customer {CustomerId} (reason={Reason}, scopeTenant={ScopeTenant})",
                    closed, customerId, reason, scopeTenantId?.ToString() ?? "all");
            }
        }

        private static bool TryGetGuid(JsonElement root, string name, out Guid value)
        {
            value = Guid.Empty;
            return root.TryGetProperty(name, out var prop)
                && prop.ValueKind == JsonValueKind.String
                && Guid.TryParse(prop.GetString(), out value);
        }
    }
}
