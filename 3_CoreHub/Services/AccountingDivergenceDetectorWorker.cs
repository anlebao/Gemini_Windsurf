using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T5: periodic host for the divergence detector. The worker owns only
/// scheduling/lifetime; all scan logic lives in the scoped IAccountingDivergenceDetector
/// so detection is unit-testable without reflection.
/// Stateless by design: a crash simply means the next cycle rescans.
/// </summary>
public sealed class AccountingDivergenceDetectorWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AccountingDivergenceDetectorWorker> _logger;
    private readonly TimeSpan _scanInterval;
    private readonly bool _enabled;

    public AccountingDivergenceDetectorWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<AccountingDivergenceDetectorWorker> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _scanInterval = TimeSpan.FromMinutes(configuration.GetValue<double>("AccountingDivergence:ScanIntervalMinutes", 15));
        _enabled = configuration.GetValue<bool>("AccountingDivergence:Enabled", true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            _logger.LogInformation("AccountingDivergenceDetectorWorker disabled via AccountingDivergence:Enabled=false");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using IServiceScope scope = _scopeFactory.CreateScope();
                IAccountingDivergenceDetector detector = scope.ServiceProvider.GetRequiredService<IAccountingDivergenceDetector>();
                AccountingDivergenceReport report = await detector.DetectAndRequeueAsync(stoppingToken);

                if (report.RequeuedCount > 0 || report.AccountingUnreachable)
                {
                    _logger.LogInformation(
                        "AccountingDivergenceDetector cycle: scanned={Scanned} healthy={Healthy} healing={Healing} requeued={Requeued} deferred={Deferred}",
                        report.ScannedCount, report.HealthyCount, report.AlreadyHealingCount, report.RequeuedCount, report.DeferredCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Stateless design: failure of one cycle is harmless — next cycle rescans.
                _logger.LogWarning(ex, "AccountingDivergenceDetectorWorker: scan cycle failed — will retry next cycle");
            }

            try
            {
                await Task.Delay(_scanInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
