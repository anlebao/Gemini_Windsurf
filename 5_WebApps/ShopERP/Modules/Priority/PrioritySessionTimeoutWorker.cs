using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>
/// PR2A §4.6 (A9): background timeout cho priority visit session — SQLite canonical.
/// - Poll `Priority:TimeoutWorkerIntervalSeconds` (default 60s, clamp 15–300).
/// - Honor `BackgroundServices:EnablePrioritySessionTimeoutWorker` (KnownServices
///   entry, default ON) qua <see cref="IBackgroundServiceToggleService"/>.
/// - Mỗi cycle: batch ≤100 session `ExpiresAt &lt;= now` còn open → Expire +
///   `PrioritySessionEnded` outbox, per-session transaction (service chịu trách nhiệm).
/// - Lỗi một cycle không kill vòng đời service (log + chờ interval kế).
/// </summary>
public class PrioritySessionTimeoutWorker(
    IServiceProvider serviceProvider,
    IConfiguration configuration,
    ILogger<PrioritySessionTimeoutWorker> logger) : BackgroundService
{
    /// <summary>Toggle key — phải khớp KnownServices entry `EnablePrioritySessionTimeoutWorker`.</summary>
    public const string ServiceName = "PrioritySessionTimeoutWorker";

    private const string IntervalKey = "Priority:TimeoutWorkerIntervalSeconds";
    private const int DefaultIntervalSeconds = 60;
    private const int MinIntervalSeconds = 15;
    private const int MaxIntervalSeconds = 300;
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = Interval();
        logger.LogInformation(
            "PrioritySessionTimeoutWorker started — poll {Seconds}s, batch {Batch}",
            interval.TotalSeconds, BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Toggle check mỗi cycle — honor ops kill-switch không cần restart.
                if (await IsEnabledAsync(stoppingToken))
                {
                    await ProcessDueSessionsAsync(DateTime.UtcNow, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PrioritySessionTimeoutWorker cycle failed — continuing");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Một cycle timeout — scope riêng mỗi batch (virtual để test drive trực tiếp).</summary>
    protected virtual async Task<int> ProcessDueSessionsAsync(DateTime now, CancellationToken ct)
    {
        using var scope = serviceProvider.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityVisitSessionService>();
        var expired = await svc.ExpireDueSessionsAsync(now, BatchSize, ct);
        if (expired > 0)
            logger.LogInformation("PrioritySessionTimeoutWorker expired {Count} sessions", expired);
        return expired;
    }

    private async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();
            var toggle = scope.ServiceProvider.GetService<IBackgroundServiceToggleService>();
            // Default ON khi service không cấu hình (card §4.6).
            return toggle is null || await toggle.IsEnabledAsync(ServiceName, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "PrioritySessionTimeoutWorker toggle check failed — default ON");
            return true;
        }
    }

    private TimeSpan Interval()
    {
        var seconds = configuration.GetValue(IntervalKey, DefaultIntervalSeconds);
        seconds = Math.Clamp(seconds, MinIntervalSeconds, MaxIntervalSeconds);
        return TimeSpan.FromSeconds(seconds);
    }
}
