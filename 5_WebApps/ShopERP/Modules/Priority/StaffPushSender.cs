using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using WebPush;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Outcome của một send — caller quyết lifecycle (410/404 → deactivate).</summary>
public enum StaffPushSendOutcome
{
    Sent = 1,
    /// <summary>410 Gone / 404 Not Found — subscription chết, deactivate.</summary>
    SubscriptionGone = 2,
    /// <summary>Lỗi khác (network/5xx) — giữ subscription, retry sau.</summary>
    Error = 3
}

/// <summary>
/// PR2B (task card §4.3 step 5): low-level Web Push sender cho STAFF subscriptions.
/// Reuse WebPushClient + VAPID config keys giống PushNotificationService
/// (PushNotifications:VapidPrivateKey/VapidPublicKey/VapidSubject, env VAPID_PRIVATE_KEY).
/// Không repository, không state — chỉ parse JSON + send.
/// </summary>
public interface IStaffPushSender
{
    Task<StaffPushSendOutcome> SendAsync(string subscriptionJson, string payloadJson, CancellationToken ct);
}

public sealed class StaffPushSender : IStaffPushSender
{
    private readonly ILogger<StaffPushSender>? _logger;
    private readonly VapidDetails? _vapid;

    public StaffPushSender(IConfiguration configuration, ILogger<StaffPushSender>? logger = null)
    {
        _logger = logger;
        var privateKey = Environment.GetEnvironmentVariable("VAPID_PRIVATE_KEY")
            ?? configuration["PushNotifications:VapidPrivateKey"];
        var publicKey = configuration["PushNotifications:VapidPublicKey"];
        var subject = configuration["PushNotifications:VapidSubject"] ?? "mailto:admin@vanan.com";

        if (string.IsNullOrEmpty(privateKey) || string.IsNullOrEmpty(publicKey))
        {
            _vapid = null; // push chưa cấu hình — sender no-op Error, fan-out vẫn fail-open
            _logger?.LogWarning("StaffPushSender: VAPID keys not configured — staff push disabled");
        }
        else
        {
            _vapid = new VapidDetails(subject, publicKey, privateKey);
        }
    }

    public async Task<StaffPushSendOutcome> SendAsync(
        string subscriptionJson, string payloadJson, CancellationToken ct)
    {
        if (_vapid is null)
            return StaffPushSendOutcome.Error;

        var subscription = ParseSubscription(subscriptionJson);
        if (subscription is null)
            return StaffPushSendOutcome.Error;

        try
        {
            await new WebPushClient().SendNotificationAsync(subscription, payloadJson, _vapid, ct);
            return StaffPushSendOutcome.Sent;
        }
        catch (WebPushException ex) when (
            ex.StatusCode == System.Net.HttpStatusCode.Gone
            || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return StaffPushSendOutcome.SubscriptionGone;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "StaffPushSender: send failed");
            return StaffPushSendOutcome.Error;
        }
    }

    /// <summary>Parse {endpoint,keys:{p256dh,auth}} (toJSON của PushSubscription browser).</summary>
    private static WebPush.PushSubscription? ParseSubscription(string subscriptionJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(subscriptionJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string? endpoint = root.TryGetProperty("endpoint", out var ep) && ep.ValueKind == JsonValueKind.String
                ? ep.GetString() : null;
            string? p256dh = null, auth = null;
            if (root.TryGetProperty("keys", out var keys) && keys.ValueKind == JsonValueKind.Object)
            {
                if (keys.TryGetProperty("p256dh", out var p) && p.ValueKind == JsonValueKind.String)
                    p256dh = p.GetString();
                if (keys.TryGetProperty("auth", out var a) && a.ValueKind == JsonValueKind.String)
                    auth = a.GetString();
            }
            if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(p256dh) || string.IsNullOrEmpty(auth))
                return null;
            return new WebPush.PushSubscription(endpoint, p256dh, auth);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
