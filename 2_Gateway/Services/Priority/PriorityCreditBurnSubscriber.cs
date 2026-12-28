using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NATS.Client;
using VanAn.CoreHub.Services.Priority;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR6C3 (SRS v2.2 §F2): burn-down credit khi check-in VIP hoàn tất.
/// Consume "vanan.shoperp.priority.check.in.>" — cùng subject family với notification
/// subscriber nhưng KHÔNG dùng ProcessedSyncEvent (eventId dedup table đã được notify
/// subscriber consume): burn tự idempotent theo sessionId trong wallet — redelivery
/// là no-op an toàn. Degraded khi NATS down; burn fail không ảnh hưởng chain khác
/// (subscriber độc lập). Check-in KHÔNG BAO GIỜ bị chặn vì burn — spec §F2.
/// </summary>
public class PriorityCreditBurnSubscriber : BackgroundService
{
    private const string Subscription = "vanan.shoperp.priority.check.in.>";

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PriorityCreditBurnSubscriber> _logger;
    private IConnection? _subscriptionConnection;

    public PriorityCreditBurnSubscriber(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<PriorityCreditBurnSubscriber> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(_configuration["Priority:CreditBurnEnabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("PriorityCreditBurnSubscriber disabled by config (Priority:CreditBurnEnabled=false)");
            return Task.CompletedTask;
        }

        var url = _configuration.GetConnectionString("NATS")
            ?? _configuration.GetValue<string>("NATS:Url")
            ?? _configuration.GetValue<string>("NATS__Url")
            ?? "nats://localhost:4222";

        try
        {
            var opts = ConnectionFactory.GetDefaultOptions();
            opts.Url = url;
            opts.MaxReconnect = 5;
            opts.ReconnectWait = 2000;
            opts.Name = "vanan-gateway-priority-credit-burn";

            _subscriptionConnection = new ConnectionFactory().CreateConnection(opts);
            _ = _subscriptionConnection.SubscribeAsync(Subscription, async (_, args) =>
            {
                await HandleMessageAsync(args.Message.Data, args.Message.Subject, stoppingToken);
            });

            _logger.LogInformation(
                "PriorityCreditBurnSubscriber connected to NATS {Url}, subscribed {Subject}", url, Subscription);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "PriorityCreditBurnSubscriber: NATS unavailable at {Url}. Running degraded.", url);
        }

        return Task.CompletedTask;
    }

    /// <summary>Internal cho tests — parse payload + dispatch burn.</summary>
    internal async Task<bool> HandleMessageAsync(byte[] data, string subject, CancellationToken cancellationToken)
    {
        try
        {
            string json = Encoding.UTF8.GetString(data);
            using JsonDocument doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!TryGetGuid(root, "tenantId", out var tenantId)
                || !TryGetGuid(root, "sessionId", out var sessionId)
                || !TryGetGuid(root, "customerId", out var customerId)
                || tenantId == Guid.Empty || sessionId == Guid.Empty || customerId == Guid.Empty)
            {
                _logger.LogWarning(
                    "PriorityCreditBurnSubscriber: invalid payload missing ids (subject={Subject}) — dropping", subject);
                return false;
            }

            DateTime occurredAtUtc = DateTime.UtcNow;
            if (root.TryGetProperty("occurredAtUtc", out var occ)
                && occ.ValueKind == JsonValueKind.String
                && DateTime.TryParse(occ.GetString(), out var parsed))
                occurredAtUtc = parsed.ToUniversalTime();

            using var scope = _serviceProvider.CreateScope();
            var burn = scope.ServiceProvider.GetRequiredService<PriorityCheckinBurnService>();
            var report = await burn.ProcessCheckinAsync(tenantId, customerId, sessionId, occurredAtUtc, cancellationToken);

            if (report.Outcome == BurnOutcome.Burned)
                _logger.LogInformation(
                    "VIP burn: session {SessionId} charged {Charged}đ (discount {Discount}, partial {Partial})",
                    sessionId, report.FeeChargedVnd, report.DiscountPercentApplied, report.Partial);
            return true;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex,
                "PriorityCreditBurnSubscriber: malformed JSON (subject={Subject}) — dropping", subject);
            return false;
        }
        catch (Exception ex)
        {
            // Burn fail KHÔNG được crash loop — log + drop (credit mismatch được audit qua ledger gap,
            // settlement phase sau sẽ reconcile). Check-in trải nghiệm khách không bao giờ bị ảnh hưởng.
            _logger.LogError(ex,
                "PriorityCreditBurnSubscriber: burn failed (subject={Subject}) — dropping, needs reconcile", subject);
            return false;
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
