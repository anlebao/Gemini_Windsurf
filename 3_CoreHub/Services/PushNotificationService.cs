using WebPush;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Wave 9: Push Notification Service for Web Push notifications.
    /// Handles VAPID authentication and push notification delivery for order status updates.
    /// 
    /// Session 3: NATS integration for event-driven push notifications
    /// Phase 5: PushNotificationDelivery records for click tracking + notificationId in payload
    /// </summary>
    public class PushNotificationService
    {
        private readonly ILogger<PushNotificationService> _logger;
        private readonly string _vapidPrivateKey;
        private readonly string _vapidPublicKey;
        private readonly string _vapidSubject;
        private readonly IPushSubscriptionRepository _subscriptionRepository;
        private readonly INatsEventPublisher? _natsPublisher; // Nullable for graceful degradation
        private readonly IVanAnDbContext? _dbContext; // Phase 5: for PushNotificationDelivery records
        private readonly INotificationCenterService? _notificationCenter; // BADGE-01: unread count for app icon badge

        public PushNotificationService(
            IConfiguration configuration,
            ILogger<PushNotificationService> logger,
            IPushSubscriptionRepository subscriptionRepository,
            INatsEventPublisher? natsPublisher = null,
            IVanAnDbContext? dbContext = null,
            INotificationCenterService? notificationCenter = null)
        {
            _logger = logger;
            _subscriptionRepository = subscriptionRepository;
            _natsPublisher = natsPublisher;
            _dbContext = dbContext;
            _notificationCenter = notificationCenter;
            
            // VAPID private key from environment variable (security requirement).
            // Dev fallback: read from configuration "PushNotifications:VapidPrivateKey" for local development.
            _vapidPrivateKey = Environment.GetEnvironmentVariable("VAPID_PRIVATE_KEY")
                ?? configuration["PushNotifications:VapidPrivateKey"]
                ?? throw new InvalidOperationException(
                    "VAPID_PRIVATE_KEY environment variable (or PushNotifications:VapidPrivateKey config for dev) is required");

            // VAPID public key from configuration (can be in source code)
            _vapidPublicKey = configuration["PushNotifications:VapidPublicKey"]
                ?? throw new InvalidOperationException("PushNotifications:VapidPublicKey configuration is required");
            
            // VAPID subject (contact email for push notifications)
            _vapidSubject = configuration["PushNotifications:VapidSubject"] 
                ?? "mailto:admin@vanan.com";
            
            _logger.LogInformation("PushNotificationService initialized with VAPID subject: {Subject}, NATS: {NatsEnabled}", 
                _vapidSubject, _natsPublisher != null);
        }

        /// <summary>
        /// Send a push notification for order status change.
        /// Session 3: Enhanced to fetch subscriptions from database
        /// </summary>
        /// <param name="customerId">Customer ID to send notification to</param>
        /// <param name="orderId">Order ID for the notification</param>
        /// <param name="newStatus">New order status</param>
        /// <param name="customerName">Customer name (optional)</param>
        /// <returns>Number of notifications sent successfully</returns>
        public virtual async Task<int> SendOrderStatusNotificationAsync(
            Guid customerId,
            Guid orderId,
            string newStatus,
            string? customerName = null)
        {
            try
            {
                // Get active subscriptions for customer
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);

                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions found for customer {CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        // Phase 5: Generate unique notificationId per push for click tracking
                        var notificationId = Guid.NewGuid();

                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null)
                        {
                            _logger.LogWarning("Failed to deserialize subscription {SubscriptionId}", subscription.PushSubscriptionId);
                            continue;
                        }

                        // Phase 5: Create PushNotificationDelivery record for click tracking
                        // Notification Hub (2026-10-15): ghi nội dung inbox in-app của khách.
                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, $"/order-tracking/{orderId}",
                            NotificationCategory.OrderStatus, "Cập nhật đơn hàng", GetStatusMessage(newStatus), "Order", orderId);
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreateOrderStatusPayload(notificationId, orderId, newStatus, customerName, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);

                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);

                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send push notification for subscription {SubscriptionId}",
                            subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Push notifications sent: {SuccessCount}/{TotalCount} for OrderId: {OrderId}, Status: {Status}",
                    successCount, subscriptions.Count, orderId, newStatus);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send push notifications for OrderId: {OrderId}", orderId);
                return 0;
            }
        }

        /// <summary>
        /// Phase 5: Send a push notification for loyalty points change.
        /// Triggered by NATS "loyalty.points.changed" event via PushNotificationBackgroundService.
        /// </summary>
        /// <param name="customerId">Customer ID to send notification to</param>
        /// <param name="pointsChange">Points change (positive for earn, negative for spend)</param>
        /// <param name="newBalance">New point balance after change</param>
        /// <param name="reason">Reason for the change</param>
        /// <returns>Number of notifications sent successfully</returns>
        public virtual async Task<int> SendLoyaltyPointsChangedNotificationAsync(
            Guid customerId,
            int pointsChange,
            int newBalance,
            string? reason = null)
        {
            try
            {
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);

                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions found for customer {CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        // Phase 5: Generate unique notificationId per push for click tracking
                        var notificationId = Guid.NewGuid();

                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null)
                        {
                            _logger.LogWarning("Failed to deserialize subscription {SubscriptionId}", subscription.PushSubscriptionId);
                            continue;
                        }

                        // Phase 5: Create PushNotificationDelivery record for click tracking
                        // Notification Hub (2026-10-15): ghi nội dung inbox in-app của khách.
                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        string directionStr = pointsChange > 0 ? "+" : "";
                        string loyaltyBody = $"{directionStr}{pointsChange} điểm. Số dư: {newBalance} điểm";
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, "/my-loyalty",
                            NotificationCategory.Loyalty, "Điểm thưởng", loyaltyBody, "Loyalty", null);
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreateLoyaltyPointsPayload(notificationId, pointsChange, newBalance, reason, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);

                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send loyalty push notification for subscription {SubscriptionId}",
                            subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Loyalty push notifications sent: {SuccessCount}/{TotalCount} for CustomerId: {CustomerId}, PointsChange: {PointsChange}",
                    successCount, subscriptions.Count, customerId, pointsChange);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send loyalty push notifications for CustomerId: {CustomerId}", customerId);
                return 0;
            }
        }

        /// <summary>
        /// Phase 5: Create loyalty points change notification payload.
        /// Includes notificationId in data for click tracking.
        /// </summary>
        internal static string CreateLoyaltyPointsPayload(Guid notificationId, int pointsChange, int newBalance, string? reason, int? unreadCount = null)
        {
            string direction = pointsChange > 0 ? "+" : "";
            var notification = new
            {
                type = "loyalty_points_changed",
                title = "Vạn An",
                body = $"{direction}{pointsChange} điểm. Số dư: {newBalance} điểm",
                pointsChange = pointsChange,
                newBalance = newBalance,
                reason = reason ?? "Cập nhật điểm thưởng",
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                actionUrl = "/my-loyalty",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = "/my-loyalty", unreadCount = unreadCount }
            };

            return JsonSerializer.Serialize(notification);
        }

        /// <summary>
        /// Phase 5: Send bulk push notifications to a list of customers (for campaigns).
        /// Creates PushNotificationDelivery records for click tracking.
        /// </summary>
        /// <param name="customerIds">List of customer IDs to send to</param>
        /// <param name="title">Notification title</param>
        /// <param name="body">Notification body</param>
        /// <param name="actionUrl">URL to open on click</param>
        /// <param name="campaignPushJobId">Optional CampaignPushJob ID for tracking</param>
        /// <returns>Tuple of (sentCount, failedCount)</returns>
        public virtual async Task<(int SentCount, int FailedCount)> SendBulkNotificationAsync(
            IReadOnlyList<Guid> customerIds,
            string title,
            string body,
            string? actionUrl = null,
            Guid? campaignPushJobId = null,
            NotificationCategory? category = null,
            string? referenceType = null,
            Guid? referenceId = null)
        {
            if (customerIds.Count == 0)
                return (0, 0);

            int sentCount = 0;
            int failedCount = 0;
            var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
            var webPushClient = new WebPushClient();

            foreach (Guid customerId in customerIds)
            {
                try
                {
                    var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);
                    if (!subscriptions.Any())
                    {
                        failedCount++;
                        continue;
                    }

                    bool anySent = false;
                    foreach (var subscription in subscriptions)
                    {
                        try
                        {
                            var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                            if (pushSubscription == null)
                            {
                                _logger.LogWarning("Subscription {SubscriptionId} has invalid JSON, soft-deleting", subscription.PushSubscriptionId);
                                await _subscriptionRepository.SoftDeleteAsync(subscription.PushSubscriptionId);
                                continue;
                            }

                            // Phase 5: Generate unique notificationId per push for click tracking
                            var notificationId = Guid.NewGuid();

                            // Phase 5: Create PushNotificationDelivery record for click tracking
                            // Notification Hub (2026-10-15): ghi nội dung inbox in-app của khách.
                            // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                            await CreateDeliveryRecordAsync(customerId, notificationId, campaignPushJobId, actionUrl,
                                category ?? NotificationCategory.Promotion, title, body, referenceType, referenceId);
                            var unreadCount = await GetUnreadBadgeAsync(customerId);
                            var payload = CreateCampaignPayload(notificationId, title, body, actionUrl, unreadCount);
                            await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);

                            subscription.Renew();
                            await _subscriptionRepository.UpdateAsync(subscription);
                            anySent = true;
                        }
                        catch (WebPushException wex)
                        {
                            // 410 Gone / 404 Not Found → subscription expired, remove it
                            var status = wex.StatusCode;
                            if (status == System.Net.HttpStatusCode.Gone || status == System.Net.HttpStatusCode.NotFound)
                            {
                                _logger.LogInformation("Subscription {SubscriptionId} expired (HTTP {Status}), soft-deleting",
                                    subscription.PushSubscriptionId, (int)status);
                                await _subscriptionRepository.SoftDeleteAsync(subscription.PushSubscriptionId);
                            }
                            else
                            {
                                _logger.LogError(wex, "WebPush failed for subscription {SubscriptionId}: HTTP {Status} - {Message}",
                                    subscription.PushSubscriptionId, (int)status, wex.Message);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to send bulk push for subscription {SubscriptionId}", subscription.PushSubscriptionId);
                        }
                    }

                    if (anySent) sentCount++; else failedCount++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send bulk push to customer {CustomerId}", customerId);
                    failedCount++;
                }
            }

            _logger.LogInformation("Bulk push complete: Sent={Sent}, Failed={Failed}, Total={Total}",
                sentCount, failedCount, customerIds.Count);
            return (sentCount, failedCount);
        }

        /// <summary>
        /// BADGE-01: unread count cho app icon badge (PWA Badging API).
        /// Gọi SAU CreateDeliveryRecordAsync để count gồm cả thông báo vừa tạo.
        /// Best-effort: null khi NotificationCenter không được inject hoặc query lỗi — push vẫn gửi bình thường.
        /// </summary>
        private async Task<int?> GetUnreadBadgeAsync(Guid customerId)
        {
            if (_notificationCenter == null) return null;
            try
            {
                return await _notificationCenter.UnreadCountForCustomerAsync(customerId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get unread badge count for CustomerId={CustomerId}", customerId);
                return null;
            }
        }

        /// <summary>
        /// Phase 5: Create PushNotificationDelivery record for click tracking.
        /// BADGE-01: called BEFORE the push send — the record doubles as the in-app inbox entry
        /// (Notification Hub), so it must exist even if the web push itself fails.
        /// Best-effort — failures logged but don't block push.
        /// </summary>
        private async Task CreateDeliveryRecordAsync(Guid customerId, Guid notificationId, Guid? campaignPushJobId, string? actionUrl,
            NotificationCategory? category = null, string? title = null, string? body = null,
            string? referenceType = null, Guid? referenceId = null)
        {
            if (_dbContext == null) return;

            try
            {
                var delivery = new PushNotificationDelivery(
                    new TenantId(Guid.Empty), // Set by EF interceptor from current tenant context
                    customerId,
                    campaignPushJobId,
                    actionUrl,
                    category,
                    title,
                    body,
                    referenceType,
                    referenceId);

                // Override the auto-generated NotificationId with our tracking ID
                typeof(PushNotificationDelivery).GetProperty("NotificationId")?.SetValue(delivery, notificationId);

                await _dbContext.PushNotificationDeliveries.AddAsync(delivery);
                await _dbContext.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create PushNotificationDelivery record for CustomerId={CustomerId}, NotificationId={NotificationId}",
                    customerId, notificationId);
            }
        }

        /// <summary>
        /// Phase 5: Create campaign notification payload.
        /// Includes notificationId in data for click tracking.
        /// </summary>
        internal static string CreateCampaignPayload(Guid notificationId, string title, string body, string? actionUrl, int? unreadCount = null)
        {
            var notification = new
            {
                type = "campaign",
                title = title,
                body = body,
                actionUrl = actionUrl ?? "/",
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = actionUrl ?? "/", unreadCount = unreadCount }
            };

            return JsonSerializer.Serialize(notification);
        }

        /// <summary>
        /// Create order status notification payload.
        /// Includes notificationId in data for click tracking (Phase 5).
        /// </summary>
        internal static string CreateOrderStatusPayload(Guid notificationId, Guid orderId, string newStatus, string? customerName, int? unreadCount = null)
        {
            var notification = new
            {
                type = "order_status_changed",
                title = "Vạn An",
                body = GetStatusMessage(newStatus),
                orderId = orderId,
                status = newStatus,
                customerName = customerName ?? "Khách hàng",
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                message = GetStatusMessage(newStatus),
                actionUrl = $"/order-tracking/{orderId}",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = $"/order-tracking/{orderId}", unreadCount = unreadCount }
            };

            return JsonSerializer.Serialize(notification);
        }

        /// <summary>
        /// Get user-friendly status message in Vietnamese.
        /// </summary>
        private static string GetStatusMessage(string status) => status switch
        {
            "pending" => "Đơn hàng của bạn đang chờ xác nhận",
            "confirmed" => "Đơn hàng của bạn đã được xác nhận",
            "preparing" => "Đơn hàng của bạn đang được pha chế",
            "ready" => "Đơn hàng của bạn đã sẵn sàng",
            "delivering" => "Đơn hàng của bạn đang được giao",
            "delivered" => "Đơn hàng của bạn đã được giao thành công",
            "completed" => "Đơn hàng của bạn đã hoàn thành",
            "cancelled" => "Đơn hàng của bạn đã bị hủy",
            _ => $"Trạng thái đơn hàng: {status}"
        };

        /// <summary>
        /// Deserialize a stored push subscription (E16). Two JSON shapes exist in the DB:
        ///   nested {"Endpoint":"...","Keys":{"P256dh":"...","Auth":"..."}} — written by NotificationsController
        ///   flat   {"endpoint":"...","p256dh":"...","auth":"..."}           — WebPush.PushSubscription shape
        /// Matching is case-insensitive. Returns null when endpoint/keys are absent or JSON is invalid.
        /// Internal for VanAn.Core.Tests (InternalsVisibleTo).
        /// </summary>
        internal static WebPush.PushSubscription? DeserializePushSubscription(string subscriptionJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(subscriptionJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;

                var endpoint = FindString(root, "endpoint");
                var p256dh = FindString(root, "p256dh") ?? FindString(root, "keys", "p256dh");
                var auth = FindString(root, "auth") ?? FindString(root, "keys", "auth");

                if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(p256dh) || string.IsNullOrEmpty(auth))
                    return null;

                return new WebPush.PushSubscription(endpoint, p256dh, auth);
            }
            catch (JsonException)
            {
                return null;
            }

            static string? FindString(JsonElement obj, string name, string? nested = null)
            {
                foreach (var prop in obj.EnumerateObject())
                {
                    if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (nested == null)
                        return prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : null;
                    return prop.Value.ValueKind == JsonValueKind.Object ? FindString(prop.Value, nested) : null;
                }
                return null;
            }
        }

        /// <summary>
        /// Loyalty-C WS-C: Send a birthday notification + annual bonus points info to a customer.
        /// Triggered by BirthdayBonusJob on the customer's birthday (UTC date match).
        /// </summary>
        /// <param name="customerId">Customer ID to send notification to</param>
        /// <param name="customerName">Customer name for personalization</param>
        /// <param name="pointsAwarded">Birthday bonus points awarded (0 if mission not configured)</param>
        /// <returns>Number of notifications sent successfully</returns>
        public virtual async Task<int> SendBirthdayNotificationAsync(Guid customerId, string? customerName, int pointsAwarded)
        {
            try
            {
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);
                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions for birthday notification: CustomerId={CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        var notificationId = Guid.NewGuid();
                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null) continue;

                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, "/my-loyalty");
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreateBirthdayPayload(notificationId, customerName, pointsAwarded, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);
                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send birthday push for subscription {SubscriptionId}", subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Birthday push sent: {SuccessCount}/{TotalCount} for CustomerId={CustomerId}, PointsAwarded={Points}",
                    successCount, subscriptions.Count, customerId, pointsAwarded);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send birthday push notifications for CustomerId={CustomerId}", customerId);
                return 0;
            }
        }

        /// <summary>
        /// Loyalty-C WS-C: Send a voucher expiry reminder to a customer.
        /// Triggered by VoucherExpiryReminderJob when a voucher is N days from expiry.
        /// </summary>
        /// <param name="customerId">Customer ID to send notification to</param>
        /// <param name="voucherCode">Voucher code for the notification</param>
        /// <param name="productName">Product name the voucher is for</param>
        /// <param name="expiresAt">Voucher expiry timestamp</param>
        /// <param name="daysRemaining">Days until expiry (for urgency messaging)</param>
        /// <returns>Number of notifications sent successfully</returns>
        public virtual async Task<int> SendVoucherExpiryReminderAsync(
            Guid customerId,
            string voucherCode,
            string? productName,
            DateTime expiresAt,
            int daysRemaining)
        {
            try
            {
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);
                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions for voucher expiry reminder: CustomerId={CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        var notificationId = Guid.NewGuid();
                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null) continue;

                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, "/rewards");
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreateVoucherExpiryPayload(notificationId, voucherCode, productName, expiresAt, daysRemaining, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);
                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send voucher expiry push for subscription {SubscriptionId}", subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Voucher expiry push sent: {SuccessCount}/{TotalCount} for CustomerId={CustomerId}, VoucherCode={VoucherCode}, DaysRemaining={Days}",
                    successCount, subscriptions.Count, customerId, voucherCode, daysRemaining);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send voucher expiry push for CustomerId={CustomerId}, VoucherCode={VoucherCode}", customerId, voucherCode);
                return 0;
            }
        }

        /// <summary>
        /// Loyalty-C WS-C: Send a redemption fulfilled notification to a customer.
        /// Triggered by RedemptionService.FulfillAsync after admin marks voucher as used.
        /// </summary>
        public virtual async Task<int> SendRedemptionFulfilledNotificationAsync(Guid customerId, string voucherCode, string? productName)
        {
            try
            {
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);
                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions for redemption fulfilled: CustomerId={CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        var notificationId = Guid.NewGuid();
                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null) continue;

                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, "/rewards");
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreateRedemptionFulfilledPayload(notificationId, voucherCode, productName, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);
                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send redemption fulfilled push for subscription {SubscriptionId}", subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Redemption fulfilled push sent: {SuccessCount}/{TotalCount} for CustomerId={CustomerId}, VoucherCode={VoucherCode}",
                    successCount, subscriptions.Count, customerId, voucherCode);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send redemption fulfilled push for CustomerId={CustomerId}, VoucherCode={VoucherCode}", customerId, voucherCode);
                return 0;
            }
        }

        /// <summary>
        /// Loyalty-C WS-C: Send a redemption cancelled notification (with points refund info) to a customer.
        /// Triggered by RedemptionService.CancelAsync after admin cancels + refunds points.
        /// </summary>
        public async Task<int> SendRedemptionCancelledNotificationAsync(Guid customerId, string voucherCode, int pointsRefunded)
        {
            try
            {
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);
                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions for redemption cancelled: CustomerId={CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        var notificationId = Guid.NewGuid();
                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null) continue;

                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, "/my-loyalty");
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreateRedemptionCancelledPayload(notificationId, voucherCode, pointsRefunded, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);
                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send redemption cancelled push for subscription {SubscriptionId}", subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Redemption cancelled push sent: {SuccessCount}/{TotalCount} for CustomerId={CustomerId}, VoucherCode={VoucherCode}, PointsRefunded={Points}",
                    successCount, subscriptions.Count, customerId, voucherCode, pointsRefunded);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send redemption cancelled push for CustomerId={CustomerId}, VoucherCode={VoucherCode}", customerId, voucherCode);
                return 0;
            }
        }

        /// <summary>
        /// WS-2: Send a promo campaign notification to a customer.
        /// Triggered by PromoCampaignJob for bulk marketing pushes.
        /// </summary>
        public async Task<int> SendPromoNotificationAsync(Guid customerId, string title, string message, string? url = null)
        {
            try
            {
                var subscriptions = await _subscriptionRepository.GetByCustomerIdAsync(customerId);
                if (!subscriptions.Any())
                {
                    _logger.LogInformation("No active push subscriptions for promo: CustomerId={CustomerId}", customerId);
                    return 0;
                }

                int successCount = 0;
                var vapidDetails = new VapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);
                var webPushClient = new WebPushClient();

                foreach (var subscription in subscriptions)
                {
                    try
                    {
                        var notificationId = Guid.NewGuid();
                        var pushSubscription = DeserializePushSubscription(subscription.SubscriptionJson);
                        if (pushSubscription == null) continue;

                        // BADGE-01: record trước khi build payload để unreadCount gồm cả thông báo này.
                        await CreateDeliveryRecordAsync(customerId, notificationId, null, url ?? "/");
                        var unreadCount = await GetUnreadBadgeAsync(customerId);
                        var payload = CreatePromoPayload(notificationId, title, message, url, unreadCount);

                        await webPushClient.SendNotificationAsync(pushSubscription, payload, vapidDetails);
                        subscription.Renew();
                        await _subscriptionRepository.UpdateAsync(subscription);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send promo push for subscription {SubscriptionId}", subscription.PushSubscriptionId);
                    }
                }

                _logger.LogInformation("Promo push sent: {SuccessCount}/{TotalCount} for CustomerId={CustomerId}, Title={Title}",
                    successCount, subscriptions.Count, customerId, title);
                return successCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send promo push for CustomerId={CustomerId}", customerId);
                return 0;
            }
        }

        /// <summary>Loyalty-C WS-C: Create redemption fulfilled notification payload.</summary>
        internal static string CreateRedemptionFulfilledPayload(Guid notificationId, string voucherCode, string? productName, int? unreadCount = null)
        {
            string product = string.IsNullOrWhiteSpace(productName) ? "voucher" : productName;
            string body = $"Voucher {product} ({voucherCode}) đã được xác nhận. Đến quán để nhận hàng.";
            var notification = new
            {
                type = "redemption_fulfilled",
                title = "Vạn An",
                body = body,
                voucherCode = voucherCode,
                productName = product,
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                actionUrl = "/rewards",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = "/rewards", unreadCount = unreadCount }
            };
            return JsonSerializer.Serialize(notification);
        }

        /// <summary>Loyalty-C WS-C: Create redemption cancelled notification payload.</summary>
        internal static string CreateRedemptionCancelledPayload(Guid notificationId, string voucherCode, int pointsRefunded, int? unreadCount = null)
        {
            string body = $"Đổi điểm đã hủy — hoàn {pointsRefunded} điểm. Voucher {voucherCode} đã hết hiệu lực.";
            var notification = new
            {
                type = "redemption_cancelled",
                title = "Vạn An",
                body = body,
                voucherCode = voucherCode,
                pointsRefunded = pointsRefunded,
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                actionUrl = "/my-loyalty",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = "/my-loyalty", unreadCount = unreadCount }
            };
            return JsonSerializer.Serialize(notification);
        }

        /// <summary>WS-2: Create promo campaign notification payload.</summary>
        internal static string CreatePromoPayload(Guid notificationId, string title, string message, string? url, int? unreadCount = null)
        {
            var notification = new
            {
                type = "promo",
                title = string.IsNullOrWhiteSpace(title) ? "Khuyến mãi" : title,
                body = message,
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                actionUrl = url ?? "/",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = url ?? "/", unreadCount = unreadCount }
            };
            return JsonSerializer.Serialize(notification);
        }

        /// <summary>Loyalty-C WS-C: Create birthday notification payload.</summary>
        internal static string CreateBirthdayPayload(Guid notificationId, string? customerName, int pointsAwarded, int? unreadCount = null)
        {
            string name = string.IsNullOrWhiteSpace(customerName) ? "Bạn" : customerName;
            string body = pointsAwarded > 0
                ? $"Chúc sinh nhật {name}! +{pointsAwarded} điểm thưởng từ Vạn An."
                : $"Chúc mừng sinh nhật {name}! Vạn An chúc bạn một ngày thật đặc biệt.";
            var notification = new
            {
                type = "birthday_bonus",
                title = "Vạn An",
                body = body,
                pointsAwarded = pointsAwarded,
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                actionUrl = "/my-loyalty",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = "/my-loyalty", unreadCount = unreadCount }
            };
            return JsonSerializer.Serialize(notification);
        }

        /// <summary>Loyalty-C WS-C: Create voucher expiry reminder payload.</summary>
        internal static string CreateVoucherExpiryPayload(Guid notificationId, string voucherCode, string? productName, DateTime expiresAt, int daysRemaining, int? unreadCount = null)
        {
            string product = string.IsNullOrWhiteSpace(productName) ? "voucher" : productName;
            string body = daysRemaining <= 1
                ? $"Voucher {product} của bạn hết hạn hôm nay! Sử dụng ngay."
                : $"Voucher {product} của bạn sẽ hết hạn sau {daysRemaining} ngày. Đừng bỏ lỡ!";
            var notification = new
            {
                type = "voucher_expiry_reminder",
                title = "Vạn An",
                body = body,
                voucherCode = voucherCode,
                productName = product,
                expiresAt = expiresAt.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                daysRemaining = daysRemaining,
                timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                actionUrl = "/rewards",
                unreadCount = unreadCount,
                data = new { notificationId = notificationId, actionUrl = "/rewards", unreadCount = unreadCount }
            };
            return JsonSerializer.Serialize(notification);
        }

        /// <summary>
        /// Validate VAPID configuration.
        /// </summary>
        public bool IsConfigured()
        {
            return !string.IsNullOrEmpty(_vapidPrivateKey) && 
                   !string.IsNullOrEmpty(_vapidPublicKey) && 
                   !string.IsNullOrEmpty(_vapidSubject);
        }
    }
}