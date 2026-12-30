using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client;
using System.Text;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.Gateway.Services
{
    /// <summary>
    /// W-1-T4 (S4): Subscribes to NATS events published by ShopERP's NatsSyncWorker
    /// and writes the synced data to PostgreSQL (VanAnDbContext).
    ///
    /// Runs in Gateway scope — Gateway has IVanAnDbContext registered as VanAnDbContext (PostgreSQL).
    /// This is the "PG write side" of the ADR-001 v2 Edge sync flow:
    ///   ShopERP SQLite Outbox → NatsSyncWorker → NATS → DataSyncSubscriber → PostgreSQL
    ///
    /// Degraded mode: if NATS is unavailable, the service starts normally and logs a warning.
    /// Sync is best-effort — missing events will be re-delivered by NATS (no ack = redelivery).
    /// </summary>
    public class DataSyncSubscriber : BackgroundService
    {
        private const string SyncSubscriberName = "DataSync";
        private readonly IServiceProvider _serviceProvider;
        private readonly IConfiguration _configuration;
        private readonly ILogger<DataSyncSubscriber> _logger;
        private IConnection? _subscriptionConnection;

        public DataSyncSubscriber(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILogger<DataSyncSubscriber> logger)
        {
            _serviceProvider = serviceProvider;
            _configuration = configuration;
            _logger = logger;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // W-1-T4: NATS URL from config — Gateway uses "Nats:Url" (see appsettings.json)
            // Also check "NATS:Url" / "NATS__Url" for compatibility with ShopERP naming convention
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
                opts.Name = "vanan-gateway-data-sync-subscriber";

                _subscriptionConnection = new ConnectionFactory().CreateConnection(opts);

                // Subscribe to all ShopERP sync events (subject prefix matches NatsSyncWorker.BuildSubject)
                _ = _subscriptionConnection.SubscribeAsync("vanan.shoperp.>", async (sender, args) =>
                {
                    await HandleSyncEventAsync(args.Message.Data, args.Message.Subject, args.Message.Header, stoppingToken);
                });

                _logger.LogInformation(
                    "DataSyncSubscriber connected to NATS {Url}, subscribed to vanan.shoperp.>",
                    url);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "DataSyncSubscriber: NATS unavailable at {Url}. Running in degraded mode — sync will resume when NATS is available.",
                    url);
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// Routes sync event to the appropriate handler based on NATS subject.
        /// Subjects follow NatsSyncWorker.BuildSubject convention: "vanan.shoperp.{eventtype}"
        /// where eventtype is lowercased and underscores replaced with dots.
        /// </summary>
        private async Task HandleSyncEventAsync(byte[] data, string subject, MsgHeader? header, CancellationToken cancellationToken)
        {
            // PA-7: envelope metadata via NATS headers (payload format unchanged).
            // eventId → ingest idempotency (ProcessedSyncEvents); routingKey → ACK addressing.
            Guid? eventId = null;
            string? routingKey = null;
            if (header is not null)
            {
                if (Guid.TryParse(header[VanAn.CoreHub.Services.NatsSyncWorker.HeaderEventId], out var eid))
                    eventId = eid;
                var rk = header[VanAn.CoreHub.Services.NatsSyncWorker.HeaderRoutingKey];
                if (!string.IsNullOrEmpty(rk))
                    routingKey = rk;
            }

            try
            {
                string json = Encoding.UTF8.GetString(data);
                using JsonDocument doc = JsonDocument.Parse(json);

                // Extract event type from subject: "vanan.shoperp.order.completed" → "order.completed"
                string eventType = subject.StartsWith("vanan.shoperp.", StringComparison.Ordinal)
                    ? subject["vanan.shoperp.".Length..]
                    : subject;
                // PA-7: subjects may carry a trailing routingKey segment (".{guid}") —
                // strip it so the type still matches switch cases.
                var lastDot = eventType.LastIndexOf('.');
                if (lastDot > 0 && Guid.TryParse(eventType[(lastDot + 1)..], out _))
                    eventType = eventType[..lastDot];

                using IServiceScope scope = _serviceProvider.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
                var scopeSp = scope.ServiceProvider;

                // PA-7 dedup: same outbox eventId already ingested → skip work, but re-ACK
                // (the first ACK may have been lost — the cell resends until it gets one).
                if (eventId.HasValue
                    && await dbContext.ProcessedSyncEvents
                        .IgnoreQueryFilters()
                        .AnyAsync(e => e.EventId == eventId.Value && e.Subscriber == SyncSubscriberName, cancellationToken))
                {
                    _logger.LogDebug("DataSyncSubscriber: duplicate event {EventId} — skip + re-ack", eventId);
                    await PublishSyncAckAsync(eventId.Value, eventType, routingKey, scopeSp, cancellationToken);
                    return;
                }

                switch (eventType)
                {
                    case "order.completed":
                    case "ordercompleted":
                        await SyncOrderCompletedAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "order.statuschanged":
                    case "orderstatuschanged":
                    case "order.status.changed":
                        await SyncOrderStatusAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "order.slot.changed":
                    case "orderslotchanged":
                        // VS3 (venue-slots): đổi bàn trên ShopERP → cập nhật Order.SlotCode PG.
                        await SyncOrderSlotAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "order.created":
                    case "ordercreated":
                        await SyncOrderCreatedAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "order.payment.status.changed":
                    case "orderpaymentstatuschanged":
                        await SyncPaymentStatusAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "customer.created":
                    case "customercreated":
                        await SyncCustomerCreatedAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "product.created":
                    case "productcreated":
                        // DISABLED per Option C (Phase 3, 2026-07-19): Gateway PG no longer stores products.
                        // Products live in ShopERP SQLite. Client provides snapshot at checkout.
                        _logger.LogDebug("DataSyncSubscriber: product.sync disabled per Option C — event ignored");
                        break;
                    case "product.updated":
                    case "productupdated":
                        // DISABLED per Option C
                        _logger.LogDebug("DataSyncSubscriber: product.sync disabled per Option C — event ignored");
                        break;
                    case "product.deleted":
                    case "productdeleted":
                        // DISABLED per Option C
                        _logger.LogDebug("DataSyncSubscriber: product.sync disabled per Option C — event ignored");
                        break;
                    case "shop.feature.settings.changed":
                    case "shopfeaturesettingschanged":
                        await SyncShopFeatureSettingsAsync(doc.RootElement, scopeSp, cancellationToken);
                        break;
                    case "priority.config.changed":
                    case "priorityconfigchanged":
                        await SyncTenantPriorityConfigAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    case "order.eta.set":
                    case "orderetaset":
                        await SyncOrderEtaAsync(doc.RootElement, dbContext, cancellationToken);
                        break;
                    case "user.status.changed":
                    case "userstatuschanged":
                        await SyncUserStatusToAtrsAsync(doc.RootElement, cancellationToken);
                        break;
                    case "user.password.changed":
                    case "userpasswordchanged":
                        await SyncUserPasswordChangedAsync(doc.RootElement, dbContext, scopeSp, cancellationToken);
                        break;
                    default:
                        _logger.LogDebug("DataSyncSubscriber: unhandled event type {EventType} (subject={Subject})",
                            eventType, subject);
                        break;
                }

                // PA-7: record ingest → dedup future redeliveries; then ACK so the cell
                // can stamp SyncedAt. Concurrent duplicate insert hits the PK → treated
                // as a dup (handler work already committed by the other delivery).
                if (eventId.HasValue)
                {
                    try
                    {
                        dbContext.ProcessedSyncEvents.Add(new ProcessedSyncEvent
                        {
                            EventId = eventId.Value,
                            Subscriber = SyncSubscriberName,
                            Subject = subject,
                            EventType = eventType,
                            RoutingKey = routingKey,
                            ProcessedAt = DateTime.UtcNow
                        });
                        await dbContext.SaveChangesAsync(cancellationToken);
                    }
                    catch (DbUpdateException dbEx) when (dbEx.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true
                        || dbEx.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        _logger.LogDebug("DataSyncSubscriber: concurrent dup insert for {EventId} — treated as processed", eventId);
                    }
                    await PublishSyncAckAsync(eventId.Value, eventType, routingKey, scopeSp, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DataSyncSubscriber: failed to process sync event (subject={Subject})", subject);
                // Do not ack — NATS will redeliver (if queue group configured)
            }
        }

        /// <summary>
        /// PA-7: end-to-end durable ACK — after the event committed to central PG,
        /// publish vanan.cloud.cell.synced.{routingKey} so the cell's
        /// CellSyncAckSubscriber can stamp OutboxMessage.SyncedAt.
        /// </summary>
        private async Task PublishSyncAckAsync(
            Guid eventId, string eventType, string? routingKey,
            IServiceProvider scopeSp, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(routingKey))
                return; // no return address — keyless legacy events just get dedup'd

            try
            {
                var publisher = scopeSp.GetService<VanAn.CoreHub.Infrastructure.Messaging.INatsEventPublisher>();
                if (publisher is null)
                    return;
                var payload = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    outboxEventId = eventId,
                    eventType,
                    syncedAt = DateTime.UtcNow
                });
                await publisher.PublishAsync($"vanan.cloud.cell.synced.{routingKey}", payload, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "DataSyncSubscriber: ACK publish failed for {EventId} — cell will resend", eventId);
            }
        }

        /// <summary>
        /// CAFE TAKE-AWAY FR-S3: ETA phút do bếp chọn trên ShopERP board — ghi vào
        /// PickupCodeRecords.EtaMinutes (PG) để Pickup Ticket hiển thị cho khách.
        /// Idempotent — set lại ghi đè giá trị mới nhất.
        /// </summary>
        internal async Task SyncOrderEtaAsync(JsonElement data, IVanAnDbContext dbContext, CancellationToken ct)
        {
            if (!data.TryGetProperty("orderId", out var orderIdProp)
                || !data.TryGetProperty("etaMinutes", out var etaProp))
            {
                _logger.LogWarning("SyncOrderEtaAsync: missing orderId/etaMinutes in event data");
                return;
            }
            Guid orderId = orderIdProp.GetGuid();
            int etaMinutes = etaProp.GetInt32();
            if (etaMinutes <= 0) return;

            var record = await dbContext.PickupCodeRecords
                .FirstOrDefaultAsync(r => r.Id == orderId, ct);
            if (record == null)
            {
                _logger.LogDebug("SyncOrderEtaAsync: no pickup record for order {OrderId} — ETA skipped (dine-in?)", orderId);
                return;
            }
            record.SetEtaMinutes(etaMinutes);
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Synced ETA {EtaMinutes}m for order {OrderId} → PickupCodeRecords", etaMinutes, orderId);
        }

        /// <summary>
        /// Sync OrderCompleted event — order is already in PostgreSQL (created via Gateway API).
        /// This handler ensures the order's CompletedAt + Status fields are up-to-date in PostgreSQL
        /// in case the completion happened while ShopERP was offline.
        /// Sets tenant context from payload so VanAnDbContext query filter works correctly.
        /// </summary>
        internal async Task SyncOrderCompletedAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("orderId", out var orderIdProp))
            {
                _logger.LogWarning("SyncOrderCompletedAsync: missing orderId in event data");
                return;
            }

            Guid orderId = orderIdProp.GetGuid();

            // Set tenant context from payload so query filter finds the order.
            // OrderCompletedEvent serializes TenantId as {"value":"guid"} (TenantId value object with CamelCase).
            Guid tenantId = Guid.Empty;
            if (data.TryGetProperty("tenantId", out var tidProp))
            {
                if (tidProp.ValueKind == JsonValueKind.Object)
                    tenantId = tidProp.TryGetProperty("value", out var valProp) ? valProp.GetGuid() : Guid.Empty;
                else
                    tenantId = tidProp.GetGuid();
            }
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncOrderCompletedAsync: missing tenantId for order {OrderId} — cannot set tenant context", orderId);
                return;
            }
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            var order = await dbContext.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order == null)
            {
                _logger.LogWarning("SyncOrderCompletedAsync: order {OrderId} not found in PostgreSQL (tenant {TenantId}) — skipping", orderId, tenantId);
                return;
            }

            // Order already exists in PostgreSQL (created via Gateway API).
            // If status is not yet "completed", transition it.
            if (order.Status.Value != "completed")
            {
                order.UpdateOrderStatus(new OrderStatusId("completed"));
                order.MarkAsCompleted();
                await dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("Synced OrderCompleted for order {OrderId} → PostgreSQL status=completed (tenant {TenantId})", orderId, tenantId);

                // Issue #187: ShopERP-driven completion bypassed the Gateway completion hooks —
                // salesman commissions were never created for orders completed from the
                // ShopERP/POS/kitchen side. Run the side-effects now (best-effort, idempotent).
                await RunCompletionSideEffectsAsync(order, dbContext, scopeSp, ct);
            }
            else
            {
                _logger.LogDebug("SyncOrderCompletedAsync: order {OrderId} already completed in PostgreSQL", orderId);
            }
        }

        /// <summary>
        /// Issue #187: completion side-effects for orders that were completed on the ShopERP
        /// side and synced to PostgreSQL. OrderWorkflowService.HandleOrderCompletedAsync runs
        /// these only in the scope where TransitionStatusAsync is called — the NATS sync path
        /// previously just flipped the status, so SalesmanId/ReferralProductId orders never got
        /// a SalesReferral → collaborator wallet was never credited.
        ///
        /// Best-effort: failures are logged and must NOT break the status sync.
        /// Idempotent: a referral is only created when none exists for the order yet (the
        /// completion may arrive via both order.completed and order.status.changed events).
        /// </summary>
        private async Task RunCompletionSideEffectsAsync(Order order, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!order.SalesmanId.HasValue || !order.ReferralProductId.HasValue)
                return;

            var salesmanService = scopeSp.GetService<VanAn.CoreHub.Services.ISalesmanService>();
            if (salesmanService == null)
            {
                _logger.LogWarning(
                    "Order {OrderId} has a salesman referral but ISalesmanService is not available in this scope — commission not created (issue #187)",
                    order.Id);
                return;
            }

            try
            {
                bool alreadyReferral = await dbContext.SalesReferrals
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(r => r.OrderId == order.Id, ct);
                if (alreadyReferral)
                {
                    _logger.LogDebug("Order {OrderId} already has a SalesReferral — skipping commission creation (issue #187)", order.Id);
                    return;
                }

                var referral = await salesmanService.CreateCommissionAsync(order.Id);
                if (referral != null)
                {
                    _logger.LogInformation(
                        "DataSyncSubscriber: Salesman commission created for order {OrderId} (sync completion): salesman={SalesmanId}, product={ProductId}, commission={Amount}, status={Status}",
                        order.Id, referral.SalesmanId, referral.ProductId, referral.CommissionAmount, referral.CommissionStatus);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DataSyncSubscriber: Failed to create salesman commission for order {OrderId} — status sync will continue (issue #187)", order.Id);
            }
        }

        /// <summary>
        /// Sync OrderStatusChanged event — update order status in PostgreSQL.
        /// Payload shape (from OrderWorkflowService.EnqueueOrderStatusChangedEvent):
        ///   { orderId, tenantId, oldStatus, newStatus, timestamp }
        /// Sets tenant context from payload so VanAnDbContext query filter works correctly.
        /// </summary>
        internal async Task SyncOrderStatusAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("orderId", out var orderIdProp))
            {
                _logger.LogWarning("SyncOrderStatusAsync: missing orderId in event data");
                return;
            }

            Guid orderId = orderIdProp.GetGuid();
            string newStatus = data.TryGetProperty("newStatus", out var nsProp) ? nsProp.GetString() ?? "" : "";

            if (string.IsNullOrEmpty(newStatus))
            {
                _logger.LogWarning("SyncOrderStatusAsync: missing newStatus for order {OrderId}", orderId);
                return;
            }

            // Set tenant context from payload so query filter finds the order.
            // Order always has a TenantId (determined from Product at creation time).
            Guid tenantId = data.TryGetProperty("tenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncOrderStatusAsync: missing tenantId for order {OrderId} — cannot set tenant context", orderId);
                return;
            }
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            var order = await dbContext.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order == null)
            {
                _logger.LogWarning("SyncOrderStatusAsync: order {OrderId} not found in PostgreSQL (tenant {TenantId}) — skipping", orderId, tenantId);
                return;
            }

            if (order.Status.Value != newStatus)
            {
                string oldStatus = order.Status.Value;
                order.UpdateOrderStatus(new OrderStatusId(newStatus));
                // Issue #195 (Q2): ghi transition vào OrderStatusHistory (PG mirror).
                await dbContext.OrderStatusHistories.AddAsync(
                    new OrderStatusHistory(order.TenantId, order.Id, oldStatus, newStatus, "sync:shoperp", null), ct);
                await dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("Synced order {OrderId} status → {Status} in PostgreSQL (tenant {TenantId})", orderId, newStatus, tenantId);

                // Issue #187: ShopERP-driven completion bypassed the Gateway completion hooks —
                // salesman commissions were never created for orders completed from the
                // ShopERP/POS/kitchen side. Run the side-effects now (best-effort, idempotent).
                if (newStatus == "completed")
                {
                    await RunCompletionSideEffectsAsync(order, dbContext, scopeSp, ct);
                }

                // NF-3: Broadcast to KhachLink OrderTracking via LocationHub order_{orderId}.
                // Previously ShopERP-driven status changes (confirmed/preparing/ready/completed)
                // updated PG silently — buyers only saw them via 15s polling. Registered on
                // Gateway only; GetService is null-safe for test scopes without the service.
                var notifier = scopeSp.GetService<VanAn.CoreHub.Interfaces.IOrderNotificationService>();
                if (notifier != null)
                {
                    _ = notifier.NotifyOrderStatusChangedAsync(orderId, tenantId, oldStatus, newStatus);
                }

                // NF-4: Role fan-out for ShopERP-initiated transitions. The SQLite replica
                // may lack SalesmanId/ShipperId, so the push event ShopERP published had no
                // role recipients. Resolve them from the PG order (just saved above) and
                // republish a rolesOnly "order.status.changed" — ShopERP's
                // PushNotificationBackgroundService pushes only the missing roles.
                if (newStatus is "completed" or "cancelled")
                {
                    try
                    {
                        bool hasSalesman = JsonPayloadHelpers.GetOptionalGuid(data, "salesmanId").HasValue;
                        bool hasShipper = JsonPayloadHelpers.GetOptionalGuid(data, "assignedShipperId").HasValue;
                        Guid? salesmanId = newStatus == "completed" && !hasSalesman ? order.SalesmanId : null;
                        Guid? shipperId = newStatus == "cancelled" && !hasShipper ? order.ShipperId : null;

                        if (salesmanId.HasValue || shipperId.HasValue)
                        {
                            var publisher = scopeSp.GetService<VanAn.CoreHub.Infrastructure.Messaging.INatsEventPublisher>();
                            if (publisher != null)
                            {
                                var rolePayload = JsonSerializer.SerializeToUtf8Bytes(new
                                {
                                    orderId,
                                    tenantId,
                                    customerId = (Guid?)null,
                                    newStatus,
                                    salesmanId,
                                    assignedShipperId = shipperId,
                                    rolesOnly = true,
                                    timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
                                });
                                await publisher.PublishAsync("order.status.changed", rolePayload);
                                _logger.LogInformation(
                                    "DataSyncSubscriber: republished rolesOnly order.status.changed for {OrderId} (salesman={SalesmanId}, shipper={ShipperId})",
                                    orderId, salesmanId, shipperId);
                            }
                        }
                    }
                    catch (Exception roleEx)
                    {
                        _logger.LogWarning(roleEx, "DataSyncSubscriber: role fan-out republish failed for {OrderId}", orderId);
                    }
                }
            }
        }

        /// <summary>
        /// VS3 (venue-slots): Sync OrderSlotChanged — cập nhật Order.SlotCode trên PG.
        /// Payload (VenueSlotService.EnqueueSlotChangedAsync):
        ///   { orderId, tenantId, slotCode, fromSlotCode, timestamp }
        /// Direction: SQLite→PG (subject vanan.shoperp.order.slot.changed).
        /// </summary>
        internal async Task SyncOrderSlotAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("orderId", out var orderIdProp)
                || !data.TryGetProperty("slotCode", out var slotProp))
            {
                _logger.LogWarning("SyncOrderSlotAsync: missing orderId/slotCode in event data");
                return;
            }

            Guid orderId = orderIdProp.GetGuid();
            string? slotCode = slotProp.ValueKind == JsonValueKind.Null ? null : slotProp.GetString();

            Guid tenantId = data.TryGetProperty("tenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncOrderSlotAsync: missing tenantId for order {OrderId} — cannot set tenant context", orderId);
                return;
            }
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            var order = await dbContext.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order == null)
            {
                _logger.LogWarning("SyncOrderSlotAsync: order {OrderId} not found in PostgreSQL (tenant {TenantId}) — skipping", orderId, tenantId);
                return;
            }

            if (!string.Equals(order.SlotCode, slotCode, StringComparison.Ordinal))
            {
                order.SetSlotCode(slotCode);
                await dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("Synced order {OrderId} slot → {SlotCode} in PostgreSQL (tenant {TenantId})",
                    orderId, slotCode, tenantId);
            }
        }

        /// <summary>
        /// Sync OrderCreated event — upsert order to PostgreSQL.
        /// Covers the offline case where ShopERP created the order locally (Edge Mode POS).
        /// Direction: SQLite→PG (subject vanan.shoperp.order.created).
        /// </summary>
        internal async Task SyncOrderCreatedAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("OrderId", out var orderIdProp))
            {
                _logger.LogWarning("SyncOrderCreatedAsync: missing OrderId in event data");
                return;
            }

            Guid orderId = orderIdProp.GetGuid();
            // Set tenant context from payload so query filter works correctly.
            Guid tenantId = data.TryGetProperty("TenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncOrderCreatedAsync: missing TenantId for order {OrderId}", orderId);
                return;
            }
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            // Issue #194: thông báo owner "Đơn hàng mới" cho đơn tạo trên ShopERP (POS/edge).
            // Chạy TRƯỚC exists check — đơn có thể đã tồn tại nhưng notification chưa ghi
            // (ShopERP offline lúc tạo đơn → CreateForOwnerAsync ở OrderService bị swallow).
            // Idempotent: dedupe theo (TenantId, ReferenceType="OrderCreated", ReferenceId=orderId).
            var notificationCenter = scopeSp.GetService<VanAn.CoreHub.Services.INotificationCenterService>();
            if (notificationCenter != null)
            {
                await notificationCenter.CreateForOwnerAsync(
                    new TenantId(tenantId),
                    NotificationCategory.OrderStatus,
                    "Đơn hàng mới",
                    $"Đơn mới #{orderId.ToString()[..8]}",
                    $"/orders/{orderId}",
                    "OrderCreated", orderId,
                    ct: ct);
            }

            bool exists = await dbContext.Orders.AnyAsync(o => o.Id == orderId, ct);
            if (exists)
            {
                _logger.LogDebug("SyncOrderCreatedAsync: order {OrderId} already exists in PostgreSQL", orderId);
                return;
            }

            // Full upsert: deserialize complete Order graph from event payload.
            TenantId tenantIdObj = new(tenantId);

            // Build OrderItems from payload
            var items = new List<OrderItem>();
            if (data.TryGetProperty("Items", out var itemsProp))
            {
                foreach (var item in itemsProp.EnumerateArray())
                {
                    Guid itemId = item.TryGetProperty("ItemId", out var idProp) ? idProp.GetGuid() : Guid.NewGuid();
                    Guid productId = item.GetProperty("ProductId").GetGuid();
                    int quantity = item.GetProperty("Quantity").GetInt32();
                    decimal unitPrice = item.GetProperty("UnitPrice").GetDecimal();
                    string productName = item.TryGetProperty("ProductName", out var pnProp) ? pnProp.GetString() ?? "" : "";
                    decimal vatRate = item.TryGetProperty("VatRate", out var vrProp) ? vrProp.GetDecimal() : 0.10m;

                    var orderItem = OrderItem.Create(itemId, tenantIdObj, orderId, productId, quantity, unitPrice, productName, vatRate);
                    items.Add(orderItem);
                }
            }

            // F9b (QC 2026-12-25): parse CustomerId từ payload — trước đây hardcode null → POS order
            // của khách VIP sync lên PG mất customer context (không reconcile/reporting được).
            // Chỉ link khi customer tồn tại trong PG: walk-in stub SQLite không có counterpart ở PG,
            // link mù → FK violation crash sync. Platform customer (VIP) đã có sẵn trong PG.
            Guid? customerId = null;
            if (data.TryGetProperty("CustomerId", out var cidProp)
                && cidProp.ValueKind == JsonValueKind.String
                && Guid.TryParse(cidProp.GetString(), out Guid cid)
                && cid != Guid.Empty)
            {
                if (await dbContext.Customers.IgnoreQueryFilters().AnyAsync(c => c.Id == cid, ct))
                {
                    customerId = cid;
                }
                else
                {
                    _logger.LogDebug("SyncOrderCreatedAsync: customer {CustomerId} không tồn tại trong PG — order {OrderId} sync không link customer",
                        cid, orderId);
                }
            }

            Order order = Order.Create(orderId, tenantIdObj, customerId, items);

            // F9b: sync priority session + fee snapshot — cùng contract với chiều PG→SQLite.
            Guid? prioritySessionId = null;
            if (data.TryGetProperty("PrioritySessionId", out var psProp)
                && psProp.ValueKind == JsonValueKind.String
                && Guid.TryParse(psProp.GetString(), out Guid psGuid)
                && psGuid != Guid.Empty)
            {
                prioritySessionId = psGuid;
                order.LinkPrioritySession(psGuid);
            }
            if (data.TryGetProperty("PriorityServiceFee", out var feeProp)
                && feeProp.ValueKind == JsonValueKind.Number
                && data.TryGetProperty("PriorityServiceFeeConfigVersion", out var verProp)
                && verProp.ValueKind == JsonValueKind.Number)
            {
                decimal feeAmount = feeProp.GetDecimal();
                int configVersion = verProp.GetInt32();
                if (!order.PriorityServiceFee.HasValue)
                {
                    order.ApplyPriorityServiceFee(feeAmount, configVersion, prioritySessionId);
                }
            }

            // Set customer info if provided
            if (data.TryGetProperty("CustomerInfo", out var infoProp))
            {
                string name = infoProp.TryGetProperty("FullName", out var n) ? n.GetString() ?? "" : "";
                string phone = infoProp.TryGetProperty("PhoneNumber", out var p) ? p.GetString() ?? "" : "";
                string email = infoProp.TryGetProperty("Email", out var e) ? e.GetString() ?? "" : "";
                string address = infoProp.TryGetProperty("Address", out var a) ? a.GetString() ?? "" : "";

                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(phone))
                {
                    order.SetCustomerInfo(new CustomerInfo(name, phone, email, address));
                }
            }

            // Set device ID if provided
            if (data.TryGetProperty("CustomerDeviceId", out var devProp))
            {
                string? deviceId = devProp.GetString();
                if (!string.IsNullOrWhiteSpace(deviceId))
                    order.SetCustomerDeviceId(deviceId);
            }

            // Issue #195: nguồn đơn (pos/checkout/booking) — giữ khi sync SQLite→PG.
            if (data.TryGetProperty("SourceType", out var srcProp))
            {
                string? srcType = srcProp.GetString();
                if (!string.IsNullOrWhiteSpace(srcType))
                    order.SetSourceType(srcType);
            }

            // Set status if provided (default is "pending")
            if (data.TryGetProperty("Status", out var statusProp))
            {
                string? status = statusProp.GetString();
                if (!string.IsNullOrWhiteSpace(status) && status != "pending")
                {
                    order.UpdateOrderStatus(new OrderStatusId(status));
                }
            }

            await dbContext.Orders.AddAsync(order, ct);
            // Issue #195 (Q2): bản ghi tạo đơn vào OrderStatusHistory (PG mirror).
            await dbContext.OrderStatusHistories.AddAsync(
                new OrderStatusHistory(order.TenantId, order.Id, "", order.Status.Value, "sync:shoperp", "order_created"), ct);
            await dbContext.SaveChangesAsync(ct);

            _logger.LogInformation("SyncOrderCreatedAsync: synced order {OrderId} → PostgreSQL ({ItemCount} items)",
                orderId, items.Count);
        }

        /// <summary>
        /// Sync CustomerCreated event — upsert customer to PostgreSQL.
        /// Customers are typically created via OTP verify flow (Gateway → ShopERP CustomerIdentityController).
        /// This handler covers the offline case.
        /// Sets tenant context from payload so VanAnDbContext query filter works correctly.
        /// </summary>
        internal async Task SyncCustomerCreatedAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("CustomerId", out var idProp))
            {
                _logger.LogWarning("SyncCustomerCreatedAsync: missing CustomerId in event data");
                return;
            }

            Guid customerId = idProp.GetGuid();
            // Set tenant context from payload so query filter works correctly.
            Guid tenantId = data.TryGetProperty("TenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncCustomerCreatedAsync: missing TenantId for customer {CustomerId} — cannot set tenant context", customerId);
                return;
            }
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            bool exists = await dbContext.Customers.AnyAsync(c => c.Id == customerId, ct);
            if (exists)
            {
                _logger.LogDebug("SyncCustomerCreatedAsync: customer {CustomerId} already exists in PostgreSQL", customerId);
                return;
            }

            // TD-CUSTSYNC-001: Full upsert — create customer in PG from event payload.
            // Payload shape: { CustomerId, TenantId, FullName, PhoneNumber, Email, DeviceId, LoyaltyPoints, IdentityLevel }
            string fullName = data.TryGetProperty("FullName", out var fnProp) ? fnProp.GetString() ?? "Khách lẻ" : "Khách lẻ";
            string phoneNumber = data.TryGetProperty("PhoneNumber", out var phProp) ? phProp.GetString() ?? "" : "";
            string? email = data.TryGetProperty("Email", out var emProp) ? emProp.GetString() : null;
            Guid? deviceId = data.TryGetProperty("DeviceId", out var devProp) && devProp.ValueKind == JsonValueKind.String
                ? Guid.TryParse(devProp.GetString(), out var did) ? did : null
                : data.TryGetProperty("DeviceId", out var devProp2) && devProp2.ValueKind == JsonValueKind.Null ? null : null;

            var newCustomer = new Customer(new TenantId(tenantId), fullName, phoneNumber, email);
            // Single-identity: align BaseEntity.Id with CustomerId from event
            typeof(BaseEntity).GetProperty("Id")!.SetValue(newCustomer, customerId);
            typeof(Customer).GetProperty("CustomerId")!.SetValue(newCustomer, new CustomerId(customerId));

            // Propagate IdentityLevel — ctor defaults to Social, which would misclassify
            // synced guest stubs as real accounts (CustomerMergeService only touches Guest).
            if (data.TryGetProperty("IdentityLevel", out var ilProp) && ilProp.TryGetInt32(out var il))
            {
                var level = (IdentityLevel)il;
                if (level == IdentityLevel.Guest)
                    newCustomer.MarkAsGuestStub();
                else
                    newCustomer.UpgradeIdentityLevel(level);
            }

            if (deviceId.HasValue)
            {
                newCustomer.UpdateCustomerDetails(fullName, phoneNumber, email, "Bronze", deviceId, true);
            }

            _ = await dbContext.Customers.AddAsync(newCustomer, ct);
            _ = await dbContext.SaveChangesAsync(ct);

            _logger.LogInformation(
                "SyncCustomerCreatedAsync: customer {CustomerId} upserted to PostgreSQL (Name={FullName}, Phone={Phone})",
                customerId, fullName, phoneNumber);
        }

        /// <summary>
        /// Sync ProductCreated/ProductUpdated event — upsert product to PostgreSQL.
        /// Payload shape (from ShopERP product event publisher):
        ///   { ProductId, TenantId, Name, Description, Price, CostPrice, Category, IsActive, ImageUrl, VatRate }
        /// Sets tenant context from payload so VanAnDbContext query filter works correctly.
        /// Fail-safe: if tenantId missing → log + refuse to process (no bypass).
        /// </summary>
        internal async Task SyncProductUpsertAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("ProductId", out var idProp))
            {
                _logger.LogWarning("SyncProductUpsertAsync: missing ProductId in event data");
                return;
            }

            Guid productId = idProp.GetGuid();
            Guid tenantId = data.TryGetProperty("TenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncProductUpsertAsync: missing TenantId for product {ProductId} — refusing to process (fail-safe)", productId);
                return;
            }

            // Set tenant context from payload so query filter finds the product.
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            Product? existing = await dbContext.Products.FirstOrDefaultAsync(p => p.Id == productId, ct);

            string name = data.TryGetProperty("Name", out var nProp) ? nProp.GetString() ?? "" : "";
            string description = data.TryGetProperty("Description", out var dProp) ? dProp.GetString() ?? "" : "";
            decimal price = data.TryGetProperty("Price", out var pProp) ? pProp.GetDecimal() : 0m;
            decimal costPrice = data.TryGetProperty("CostPrice", out var cpProp) ? cpProp.GetDecimal() : 0m;
            string category = data.TryGetProperty("Category", out var cProp) ? cProp.GetString() ?? "" : "";
            bool isActive = data.TryGetProperty("IsActive", out var iaProp) ? iaProp.GetBoolean() : true;
            string? imageUrl = data.TryGetProperty("ImageUrl", out var imgProp) ? imgProp.GetString() : null;
            decimal vatRate = data.TryGetProperty("VatRate", out var vrProp) ? vrProp.GetDecimal() : 0.08m;

            if (existing == null)
            {
                // Create new product in PostgreSQL
                var product = new Product(
                    new TenantId(tenantId), name, description, price, category, isActive, imageUrl, vatRate, costPrice);
                // Sync both PK (Id) and business key (ProductId) to match source.
                // Product constructor sets Id = ProductId.Value (auto-generated Guid), so we must
                // override BOTH to match the event's ProductId.
                typeof(Product).GetProperty("ProductId")!.SetValue(product, new ProductId(productId));
                typeof(BaseEntity).GetProperty("Id")!.SetValue(product, productId);
                dbContext.Products.Add(product);
                await dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("Synced ProductCreated for product {ProductId} → PostgreSQL (tenant {TenantId})", productId, tenantId);
            }
            else
            {
                // Update existing product fields via reflection (domain entity has protected setters)
                typeof(Product).GetProperty("Name")!.SetValue(existing, name);
                typeof(Product).GetProperty("Description")!.SetValue(existing, description);
                typeof(Product).GetProperty("Price")!.SetValue(existing, price);
                typeof(Product).GetProperty("CostPrice")!.SetValue(existing, costPrice);
                typeof(Product).GetProperty("Category")!.SetValue(existing, category);
                typeof(Product).GetProperty("IsActive")!.SetValue(existing, isActive);
                typeof(Product).GetProperty("ImageUrl")!.SetValue(existing, imageUrl);
                typeof(Product).GetProperty("VatRate")!.SetValue(existing, vatRate);
                await dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("Synced ProductUpdated for product {ProductId} → PostgreSQL (tenant {TenantId})", productId, tenantId);
            }
        }

        /// <summary>
        /// Sync ProductDeleted event — soft-delete product in PostgreSQL.
        /// Payload shape: { ProductId, TenantId }
        /// Sets tenant context from payload so VanAnDbContext query filter works correctly.
        /// Fail-safe: if tenantId missing → log + refuse to process (no bypass).
        /// </summary>
        internal async Task SyncProductDeletedAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("ProductId", out var idProp))
            {
                _logger.LogWarning("SyncProductDeletedAsync: missing ProductId in event data");
                return;
            }

            Guid productId = idProp.GetGuid();
            Guid tenantId = data.TryGetProperty("TenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncProductDeletedAsync: missing TenantId for product {ProductId} — refusing to process (fail-safe)", productId);
                return;
            }

            // Set tenant context from payload so query filter finds the product.
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            Product? product = await dbContext.Products.FirstOrDefaultAsync(p => p.Id == productId, ct);

            if (product == null)
            {
                _logger.LogDebug("SyncProductDeletedAsync: product {ProductId} not found in PostgreSQL (already deleted or wrong tenant)", productId);
                return;
            }

            // Soft-delete: set IsDeleted = true (BaseEntity pattern)
            typeof(BaseEntity).GetProperty("IsDeleted")!.SetValue(product, true);
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Synced ProductDeleted for product {ProductId} → PostgreSQL (soft-deleted, tenant {TenantId})", productId, tenantId);
        }

        /// <summary>
        /// Sync OrderPaymentStatusChanged event — update order PaymentStatus in PostgreSQL.
        /// Payload shape (from OrderService.ConfirmPaymentAsync):
        ///   { orderId, tenantId, paymentStatus, timestamp }
        /// Sets tenant context from payload so VanAnDbContext query filter works correctly.
        /// </summary>
        internal async Task SyncPaymentStatusAsync(JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("orderId", out var orderIdProp))
            {
                _logger.LogWarning("SyncPaymentStatusAsync: missing orderId in event data");
                return;
            }

            Guid orderId = orderIdProp.GetGuid();
            string paymentStatus = data.TryGetProperty("paymentStatus", out var psProp) ? psProp.GetString() ?? "" : "";

            if (string.IsNullOrEmpty(paymentStatus))
            {
                _logger.LogWarning("SyncPaymentStatusAsync: missing paymentStatus for order {OrderId}", orderId);
                return;
            }

            Guid tenantId = data.TryGetProperty("tenantId", out var tidProp) ? tidProp.GetGuid() : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncPaymentStatusAsync: missing tenantId for order {OrderId} — cannot set tenant context", orderId);
                return;
            }
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            var order = await dbContext.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order == null)
            {
                _logger.LogWarning("SyncPaymentStatusAsync: order {OrderId} not found in PostgreSQL (tenant {TenantId}) — skipping", orderId, tenantId);
                return;
            }

            if (order.PaymentStatus != paymentStatus)
            {
                typeof(Order).GetProperty("PaymentStatus")!.SetValue(order, paymentStatus);
                await dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("Synced order {OrderId} payment status → {PaymentStatus} in PostgreSQL (tenant {TenantId})", orderId, paymentStatus, tenantId);
            }
            else
            {
                _logger.LogDebug("SyncPaymentStatusAsync: order {OrderId} already {PaymentStatus} in PostgreSQL", orderId, paymentStatus);
            }

            // PA-10: cell-issued local receipt — mirror number lên order + upsert CellReceipts
            // (receipt↔voucher reconcile map). Idempotent: cùng (CellCode, LocalReceiptNumber) → skip.
            string? localReceiptNumber = data.TryGetProperty("localReceiptNumber", out var lrnProp)
                && lrnProp.ValueKind == JsonValueKind.String ? lrnProp.GetString() : null;
            string? cellCode = data.TryGetProperty("cellCode", out var ccProp)
                && ccProp.ValueKind == JsonValueKind.String ? ccProp.GetString() : null;
            if (!string.IsNullOrWhiteSpace(localReceiptNumber) && !string.IsNullOrWhiteSpace(cellCode))
            {
                if (order.LocalReceiptNumber == null)
                {
                    order.AssignLocalReceiptNumber(localReceiptNumber);
                }

                var existingReceipt = await dbContext.CellReceipts
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(r => r.CellCode == cellCode && r.LocalReceiptNumber == localReceiptNumber, ct);
                if (existingReceipt == null)
                {
                    dbContext.CellReceipts.Add(new VanAn.CoreHub.Infrastructure.CellReceipt
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        OrderId = orderId,
                        CellCode = cellCode,
                        LocalReceiptNumber = localReceiptNumber,
                        IssuedAt = data.TryGetProperty("timestamp", out var tsProp)
                            && tsProp.ValueKind == JsonValueKind.String
                            && DateTime.TryParse(tsProp.GetString(), out var ts) ? ts : DateTime.UtcNow,
                        ReceivedAt = DateTime.UtcNow
                    });
                    _logger.LogInformation("Mirrored cell receipt {LocalReceiptNumber} (cell {CellCode}, order {OrderId})", localReceiptNumber, cellCode, orderId);
                }
                await dbContext.SaveChangesAsync(ct);
            }
        }

        /// <summary>
        /// #185-3: Sync ShopFeatureSettingsChanged event — upsert the tenant's
        /// ShopFeatureSettings row in PostgreSQL. Closes the SQLite→PG config drift
        /// (loyalty toggle edited in /settings/shop-features never reached the
        /// Gateway-side order flow readers: estimate / banner / award gate).
        /// Payload shape: { tenantId, settings: { &lt;camelCase ShopFeatureSettingsDto&gt; } }
        /// Fail-safe: missing tenantId/settings → log + refuse (no cross-tenant writes).
        /// Idempotent: full-state upsert — redelivery just rewrites the same values.
        /// </summary>
        internal async Task SyncShopFeatureSettingsAsync(JsonElement data, IServiceProvider scopeSp, CancellationToken ct)
        {
            Guid tenantId = data.TryGetProperty("tenantId", out var tidProp) && tidProp.ValueKind == JsonValueKind.String
                ? tidProp.GetGuid()
                : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncShopFeatureSettingsAsync: missing tenantId — refusing to process (fail-safe)");
                return;
            }

            if (!data.TryGetProperty("settings", out var settingsProp) || settingsProp.ValueKind != JsonValueKind.Object)
            {
                _logger.LogWarning("SyncShopFeatureSettingsAsync: missing settings payload for tenant {TenantId}", tenantId);
                return;
            }

            var dto = settingsProp.Deserialize<ShopFeatureSettingsDto>(
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            if (dto == null)
            {
                _logger.LogWarning("SyncShopFeatureSettingsAsync: could not deserialize settings for tenant {TenantId}", tenantId);
                return;
            }

            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            var settingsService = scopeSp.GetRequiredService<IShopFeatureSettingsService>();
            await settingsService.UpsertSyncedSettingsAsync(tenantId, dto, ct);

            _logger.LogInformation(
                "Synced ShopFeatureSettings for tenant {TenantId} → PostgreSQL (Loyalty={LoyaltyEnabled})",
                tenantId, dto.Loyalty_Program_Enabled);
        }

        /// <summary>
        /// PR2D: Sync PriorityConfigChanged event — upsert PG replica của TenantPriorityConfig.
        /// Canonical ở ShopERP SQLite; replica này phục vụ checkout fee resolve trên Gateway.
        /// Payload: { tenantId, closedIds:[guid...], config: {id,version,mode,serviceFeePercent,
        /// serviceFeeFixedVnd,effectiveFrom,effectiveTo,changedByUserId} }.
        /// Idempotent: unique (TenantId,Version) — redelivery insert-conflict → treat as done;
        /// closed rows re-close no-op qua ApplySyncedClose.
        /// </summary>
        internal async Task SyncTenantPriorityConfigAsync(
            JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            Guid tenantId = data.TryGetProperty("tenantId", out var tidProp) && tidProp.ValueKind == JsonValueKind.String
                ? tidProp.GetGuid()
                : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                _logger.LogWarning("SyncTenantPriorityConfigAsync: missing tenantId — refusing (fail-safe)");
                return;
            }
            // PR3A: confirm event kèm full config snapshot — upsert TRƯỚC rồi apply
            // confirm-state (NATS at-least-once + out-of-order: confirm có thể tới trước
            // upsert event; snapshot đủ để tạo row rồi apply luôn).
            var hasAccountantConfirm = data.TryGetProperty("accountantConfirm", out var acProp)
                && acProp.ValueKind == JsonValueKind.Object;
            var hasAiGuidance = data.TryGetProperty("aiGuidance", out var agProp)
                && agProp.ValueKind == JsonValueKind.Object;
            // PR6C3: in-place pricing update — version row đã tồn tại nên upsert skip,
            // cần apply riêng theo pattern aiGuidance.
            var hasVipPricing = data.TryGetProperty("vipCheckinPricing", out var vpProp)
                && vpProp.ValueKind == JsonValueKind.Object;
            // PR7A: VIP silo toggle + settlement % — cùng pattern in-place.
            var hasVipSilo = data.TryGetProperty("vipSilo", out var vsProp)
                && vsProp.ValueKind == JsonValueKind.Object;

            if (!data.TryGetProperty("config", out var cfgProp) || cfgProp.ValueKind != JsonValueKind.Object)
            {
                if (!hasAccountantConfirm && !hasAiGuidance && !hasVipPricing && !hasVipSilo)
                    _logger.LogWarning("SyncTenantPriorityConfigAsync: missing config payload for tenant {TenantId}", tenantId);
                if (hasAccountantConfirm)
                    await SyncAccountantConfirmAsync(acProp, tenantId, dbContext, scopeSp, ct);
                if (hasAiGuidance)
                    await SyncAiGuidanceAsync(agProp, tenantId, dbContext, scopeSp, ct);
                if (hasVipPricing)
                    await SyncVipCheckinPricingAsync(vpProp, tenantId, dbContext, scopeSp, ct);
                if (hasVipSilo)
                    await SyncVipSiloAsync(vsProp, tenantId, dbContext, scopeSp, ct);
                return;
            }

            if (!Enum.TryParse<ServiceFeeMode>(cfgProp.GetProperty("mode").GetString(), ignoreCase: true, out var mode))
            {
                _logger.LogWarning("SyncTenantPriorityConfigAsync: invalid mode for tenant {TenantId}", tenantId);
                return;
            }
            var version = cfgProp.GetProperty("version").GetInt32();
            decimal? percent = cfgProp.TryGetProperty("serviceFeePercent", out var p) && p.ValueKind == JsonValueKind.Number
                ? p.GetDecimal() : null;
            decimal? fixedVnd = cfgProp.TryGetProperty("serviceFeeFixedVnd", out var f) && f.ValueKind == JsonValueKind.Number
                ? f.GetDecimal() : null;
            var effectiveFrom = cfgProp.GetProperty("effectiveFrom").GetDateTime();
            DateTime? effectiveTo = cfgProp.TryGetProperty("effectiveTo", out var et) && et.ValueKind == JsonValueKind.String
                ? et.GetDateTime() : null;
            Guid? changedBy = cfgProp.TryGetProperty("changedByUserId", out var cb) && cb.ValueKind == JsonValueKind.String
                ? cb.GetGuid() : null;

            var tenantIdObj = new TenantId(tenantId);
            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);

            // 1) Đóng các open versions cũ (closedIds hoặc mọi row open trước effectiveFrom).
            var closedIds = new HashSet<Guid>();
            if (data.TryGetProperty("closedIds", out var closedProp) && closedProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in closedProp.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String && el.TryGetGuid(out var g)) closedIds.Add(g);
                }
            }
            var openRows = await dbContext.TenantPriorityConfigs
                .Where(c => c.TenantId == tenantIdObj && c.EffectiveTo == null)
                .ToListAsync(ct);
            foreach (var row in openRows)
            {
                // Đóng row open có EffectiveFrom < new.EffectiveFrom (chain semantics) —
                // giới hạn theo closedIds khi payload khai báo; else đóng tất cả open < from.
                // KHÔNG đóng row cùng version đang upsert: PG timestamptz giữ 6 digits
                // (.921013) trong khi JSON payload giữ 7 (.9210134) → so sánh EffectiveFrom
                // của CHÍNH row đó lệch 1 tick → self-close (RV PR3A 2026-12-20).
                bool shouldClose = row.Version != version && (closedIds.Count > 0
                    ? closedIds.Contains(row.Id)
                    : row.EffectiveFrom < effectiveFrom);
                if (shouldClose)
                {
                    row.ApplySyncedClose(effectiveFrom); // idempotent + drift-detect
                }
            }

            // 2) Upsert version row — unique (TenantId,Version): conflict = redelivery → skip.
            bool exists = await dbContext.TenantPriorityConfigs
                .AnyAsync(c => c.TenantId == tenantIdObj && c.Version == version, ct);
            if (!exists)
            {
                var entity = TenantPriorityConfig.Create(
                    tenantIdObj, mode, percent, fixedVnd, effectiveFrom, version,
                    reason: "synced-from-shoperp", changedBy, effectiveTo);
                // PR4B: enableAiGuidance trong snapshot (out-of-order: aiGuidance-only
                // event có thể tới trước upsert — snapshot đủ để apply flag luôn).
                if (cfgProp.TryGetProperty("enableAiGuidance", out var ag) && ag.ValueKind == JsonValueKind.True)
                    entity.SetAiGuidanceEnabled(true, changedBy);
                // PR6C3: VIP checkin pricing trong snapshot — burn subscriber đọc từ replica này.
                decimal vipFee = cfgProp.TryGetProperty("vipCheckinFeeVnd", out var vf) && vf.ValueKind == JsonValueKind.Number
                    ? vf.GetDecimal() : 0m;
                int? discPct = cfgProp.TryGetProperty("annualDiscountPercent", out var dp) && dp.ValueKind == JsonValueKind.Number
                    ? dp.GetInt32() : null;
                if (vipFee > 0m || discPct is not null)
                    entity.SetVipCheckinPricing(vipFee, discPct);
                // PR7A: silo flag trong snapshot (out-of-order safe như aiGuidance/pricing).
                bool vipSiloEnabled = cfgProp.TryGetProperty("vipSiloEnabled", out var vs)
                    && vs.ValueKind == JsonValueKind.True;
                decimal? siloSettle = cfgProp.TryGetProperty("vipSiloSettlementPercent", out var ss)
                    && ss.ValueKind == JsonValueKind.Number ? ss.GetDecimal() : null;
                if (vipSiloEnabled || siloSettle is not null)
                    entity.SetVipSilo(vipSiloEnabled, siloSettle);
                dbContext.TenantPriorityConfigs.Add(entity);
            }

            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Synced TenantPriorityConfig for tenant {TenantId} → PG replica (v{Version}, mode={Mode})",
                tenantId, version, mode);

            // 3) Sau upsert — apply confirm-state + aiGuidance + vipPricing (row vừa tạo/tồn tại sẵn).
            if (hasAccountantConfirm)
                await SyncAccountantConfirmAsync(acProp, tenantId, dbContext, scopeSp, ct);
            if (hasAiGuidance)
                await SyncAiGuidanceAsync(agProp, tenantId, dbContext, scopeSp, ct);
            if (hasVipPricing)
                await SyncVipCheckinPricingAsync(vpProp, tenantId, dbContext, scopeSp, ct);
            if (hasVipSilo)
                await SyncVipSiloAsync(vsProp, tenantId, dbContext, scopeSp, ct);
        }

        /// <summary>PR7A: apply VIP silo toggle lên row khớp (TenantId,Version) — idempotent, pattern vipCheckinPricing.</summary>
        private async Task SyncVipSiloAsync(
            JsonElement vsProp, Guid tenantId, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            int? version = vsProp.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt32() : null;
            var enabled = vsProp.TryGetProperty("enabled", out var en)
                && en.ValueKind == JsonValueKind.True;
            decimal? settlePct = vsProp.TryGetProperty("settlementPercent", out var sp) && sp.ValueKind == JsonValueKind.Number
                ? sp.GetDecimal() : null;

            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);
            var tenantIdObj = new TenantId(tenantId);
            var row = await dbContext.TenantPriorityConfigs
                .FirstOrDefaultAsync(c => version != null && c.TenantId == tenantIdObj && c.Version == version.Value, ct);
            if (row is null)
            {
                _logger.LogWarning("SyncVipSiloAsync: config v{Version} not found in PG replica for tenant {TenantId} — lagged sync",
                    version, tenantId);
                return;
            }
            row.SetVipSilo(enabled, settlePct);
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Synced VIP silo toggle for config v{Version} tenant {TenantId} (enabled={Enabled}, settle={Settle})",
                version, tenantId, enabled, settlePct);
        }

        /// <summary>PR4B: apply aiGuidance toggle-state lên row khớp (TenantId,Version) — idempotent.</summary>
        private async Task SyncAiGuidanceAsync(
            JsonElement agProp, Guid tenantId, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            int? version = agProp.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt32() : null;
            Guid? byUserId = agProp.TryGetProperty("changedByUserId", out var bu) && bu.ValueKind == JsonValueKind.String
                ? bu.GetGuid() : null;
            var enabled = agProp.TryGetProperty("enableAiGuidance", out var en) && en.ValueKind == JsonValueKind.True;

            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);
            var tenantIdObj = new TenantId(tenantId);
            var row = await dbContext.TenantPriorityConfigs
                .FirstOrDefaultAsync(c => version != null && c.TenantId == tenantIdObj && c.Version == version.Value, ct);
            if (row is null)
            {
                _logger.LogWarning("SyncAiGuidanceAsync: config v{Version} not found in PG replica for tenant {TenantId} — lagged sync",
                    version, tenantId);
                return;
            }
            row.SetAiGuidanceEnabled(enabled, byUserId);
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Synced AI guidance toggle for config v{Version} tenant {TenantId} (enabled={Enabled})",
                version, tenantId, enabled);
        }

        /// <summary>PR6C3: apply VIP checkin pricing lên row khớp (TenantId,Version) — idempotent, pattern aiGuidance.</summary>
        private async Task SyncVipCheckinPricingAsync(
            JsonElement vpProp, Guid tenantId, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            int? version = vpProp.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt32() : null;
            Guid? byUserId = vpProp.TryGetProperty("changedByUserId", out var bu) && bu.ValueKind == JsonValueKind.String
                ? bu.GetGuid() : null;
            var feeVnd = vpProp.TryGetProperty("feeVnd", out var fv) && fv.ValueKind == JsonValueKind.Number
                ? fv.GetDecimal() : 0m;
            int? discPct = vpProp.TryGetProperty("annualDiscountPercent", out var dp) && dp.ValueKind == JsonValueKind.Number
                ? dp.GetInt32() : null;

            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);
            var tenantIdObj = new TenantId(tenantId);
            var row = await dbContext.TenantPriorityConfigs
                .FirstOrDefaultAsync(c => version != null && c.TenantId == tenantIdObj && c.Version == version.Value, ct);
            if (row is null)
            {
                _logger.LogWarning("SyncVipCheckinPricingAsync: config v{Version} not found in PG replica for tenant {TenantId} — lagged sync",
                    version, tenantId);
                return;
            }
            row.SetVipCheckinPricing(feeVnd, discPct);
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Synced VIP checkin pricing for config v{Version} tenant {TenantId} (fee={Fee}, discount={Disc})",
                version, tenantId, feeVnd, discPct);
        }

        /// <summary>PR3A: apply accountant confirm-state lên row khớp configId (idempotent).</summary>
        private async Task SyncAccountantConfirmAsync(
            JsonElement acProp, Guid tenantId, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            Guid configId = acProp.TryGetProperty("configId", out var cid) && cid.ValueKind == JsonValueKind.String
                ? cid.GetGuid() : Guid.Empty;
            if (configId == Guid.Empty)
            {
                _logger.LogWarning("SyncAccountantConfirmAsync: missing configId for tenant {TenantId}", tenantId);
                return;
            }
            DateTime? confirmedAt = acProp.TryGetProperty("accountantConfirmedAt", out var ca) && ca.ValueKind == JsonValueKind.String
                ? ca.GetDateTime() : null;
            string? byName = acProp.TryGetProperty("accountantConfirmedByName", out var bn) && bn.ValueKind == JsonValueKind.String
                ? bn.GetString() : null;
            Guid? byUserId = acProp.TryGetProperty("accountantConfirmedByUserId", out var bu) && bu.ValueKind == JsonValueKind.String
                ? bu.GetGuid() : null;

            // Replica PK khác canonical (Create() mint Id mới) — match theo (TenantId,Version)
            // khi payload khai báo version; configId giữ cho drift-log.
            int? version = acProp.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt32() : null;

            var tenantProvider = scopeSp.GetRequiredService<ITenantProvider>();
            tenantProvider.SetTenant(tenantId);
            var tenantIdObj = new TenantId(tenantId);
            var row = await dbContext.TenantPriorityConfigs
                .FirstOrDefaultAsync(c => c.Id == configId
                    || (version != null && c.TenantId == tenantIdObj && c.Version == version.Value), ct);
            if (row is null)
            {
                _logger.LogWarning("SyncAccountantConfirmAsync: config {ConfigId} v{Version} not found in PG replica for tenant {TenantId} — lagged sync",
                    configId, version, tenantId);
                return;
            }
            row.ApplySyncedAccountantConfirm(confirmedAt, byName, byUserId);
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Synced accountant confirm-state for config {ConfigId} tenant {TenantId} (confirmed={Confirmed})",
                configId, tenantId, confirmedAt is not null);
        }

        public override void Dispose()
        {
            try
            {
                _subscriptionConnection?.Drain();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "DataSyncSubscriber: error during Drain on Dispose");
            }
            _subscriptionConnection?.Dispose();
            GC.SuppressFinalize(this);
        }
        /// <summary>ATRS-17 (FR-001): ShopERP lock/delete user → atrs internal account-status sync (best-effort).</summary>
        private async Task SyncUserStatusToAtrsAsync(JsonElement payload, CancellationToken cancellationToken)
        {
            try
            {
                var identityType = payload.TryGetProperty("identityType", out var it) ? it.GetString() : null;
                var userId = payload.TryGetProperty("userId", out var u) && u.TryGetGuid(out var uid) ? (Guid?)uid : null;
                var status = payload.TryGetProperty("status", out var st) ? st.GetString() : null;
                if (string.IsNullOrWhiteSpace(identityType) || !userId.HasValue || string.IsNullOrWhiteSpace(status))
                {
                    _logger.LogWarning("DataSyncSubscriber: user.status.changed thiếu field — ignore");
                    return;
                }

                var baseUrl = _configuration["Atrs:BaseUrl"] ?? "http://atrs:5080";
                var apiKey = _configuration["Atrs:InternalApiKey"];
                if (string.IsNullOrEmpty(apiKey))
                {
                    _logger.LogWarning("DataSyncSubscriber: Atrs:InternalApiKey chưa cấu hình — bỏ qua sync atrs");
                    return;
                }

                using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(8) };
                http.DefaultRequestHeaders.Add("X-Internal-Api-Key", apiKey);
                var body = System.Text.Json.JsonSerializer.Serialize(new
                {
                    identityType,
                    identityId = userId.Value,
                    status
                });
                var resp = await http.PostAsync("/api/v1/internal/account-status",
                    new StringContent(body, Encoding.UTF8, "application/json"), cancellationToken);
                _logger.LogInformation("DataSyncSubscriber: atrs account-status sync {Type}/{Id} → {Status}: {Code}",
                    identityType, userId, status, (int)resp.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "DataSyncSubscriber: atrs account-status sync fail (best-effort)");
            }
        }

        /// <summary>
        /// PA-9: cell-originated password change (offline-capable self-service).
        /// Applies the new bcrypt hash to central PG + bumps TokenVersion (revokes
        /// outstanding JWTs minted with old credentials) + republishes
        /// vanan.cloud.user.upserted so EVERY cell mirror refreshes — including
        /// cells other than the origin (same payload shape as TenantOnboardingService).
        /// </summary>
        internal async Task SyncUserPasswordChangedAsync(
            JsonElement data, IVanAnDbContext dbContext, IServiceProvider scopeSp, CancellationToken ct)
        {
            if (!data.TryGetProperty("UserId", out var uidProp) || !uidProp.TryGetGuid(out var userId) || userId == Guid.Empty)
            {
                _logger.LogWarning("SyncUserPasswordChangedAsync: missing/invalid UserId — skip");
                return;
            }
            var passwordHash = data.TryGetProperty("PasswordHash", out var phProp) ? phProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(passwordHash))
            {
                _logger.LogWarning("SyncUserPasswordChangedAsync: missing PasswordHash for {UserId} — skip", userId);
                return;
            }

            var user = await dbContext.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null)
            {
                _logger.LogWarning("SyncUserPasswordChangedAsync: user {UserId} not in central PG — skip", userId);
                return;
            }

            user.ChangePassword(passwordHash);
            user.BumpTokenVersion();
            await dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("SyncUserPasswordChangedAsync: user {UserId} hash updated + tv={Tv}", userId, user.TokenVersion);

            // Republish the full upsert contract → every cell SQLite mirror refreshes.
            var publisher = scopeSp.GetService<VanAn.CoreHub.Infrastructure.Messaging.INatsEventPublisher>();
            if (publisher is null)
            {
                _logger.LogWarning("SyncUserPasswordChangedAsync: no INatsEventPublisher — mirrors will converge via next sync");
                return;
            }
            try
            {
                var upsert = new
                {
                    UserId = user.Id,
                    TenantId = user.TenantId.Value,
                    Username = user.Username,
                    PasswordHash = user.PasswordHash,
                    DisplayName = user.DisplayName,
                    Role = (int)user.Role,
                    IsActive = user.IsActive,
                    TrustLevel = (int)user.TrustLevel,
                    MustChangePassword = user.MustChangePassword
                };
                await publisher.PublishAsync("vanan.cloud.user.upserted",
                    JsonSerializer.SerializeToUtf8Bytes(upsert), headers: null, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SyncUserPasswordChangedAsync: upserted republish failed for {UserId} (PG already updated)", userId);
            }
        }

    }
}
