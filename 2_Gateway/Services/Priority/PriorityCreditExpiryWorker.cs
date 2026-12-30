using VanAn.CoreHub.Services.Priority;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR6C2 (SRS v2.2 §F3): expiry worker — quét credit lots hết hạn mỗi giờ, forfeit
/// remainder qua ledger Expiry entry (idempotent per-lot). Chỉ lots ExpiresWithDuration
/// (vé pilot); membership credit không hết hạn không bao giờ bị đụng.
/// M1: cùng cycle quét lots sắp hết hạn trong T-2h tới → nhắc khách dùng nốt credit
/// (in-app + push, idempotent qua referenceType+referenceId của NotificationCenter).
/// Toggle: Priority:CreditExpiryWorkerEnabled=false → disabled.
/// </summary>
public class PriorityCreditExpiryWorker(
    IServiceProvider serviceProvider,
    IConfiguration configuration,
    ILogger<PriorityCreditExpiryWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(configuration["Priority:CreditExpiryWorkerEnabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("PriorityCreditExpiryWorker disabled by config");
            return;
        }

        // Startup delay nhỏ — tránh contention với migrations/warmup.
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceProvider.CreateScope();
                var wallet = scope.ServiceProvider.GetRequiredService<IPriorityCreditWalletService>();
                var expired = await wallet.ExpireDueLotsAsync(ct: stoppingToken);
                if (expired > 0)
                    logger.LogInformation("Credit expiry cycle: {Count} lots expired", expired);

                var notifier = scope.ServiceProvider.GetRequiredService<PriorityCreditExpiryNoticeService>();
                var notified = await notifier.NotifyExpiringLotsAsync(ct: stoppingToken);
                if (notified > 0)
                    logger.LogInformation("Credit expiry notice: {Count} customers notified (T-2h)", notified);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Credit expiry cycle failed — retry next interval");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
