using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.Credentials;

/// <summary>
/// PR5A §6: Periodic background reconciliation for HTX member credentials and vault evidence credentials.
/// Failure in one batch never kills the host; real-time verification remains authoritative.
/// </summary>
public class CredentialReconciliationWorker : BackgroundService
{
    private const int DefaultIntervalMinutes = 5;
    private const int MinIntervalMinutes = 1;
    private const int MaxIntervalMinutes = 60;
    private const int DefaultBatchSize = 100;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CredentialReconciliationWorker> _logger;

    public CredentialReconciliationWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<CredentialReconciliationWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = ResolveInterval();
        _logger.LogInformation("CredentialReconciliationWorker started (interval={Minutes}m)", interval.TotalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CredentialReconciliationWorker batch failed; continuing on next tick.");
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

    internal async Task<(int HtxChanges, int EvidenceChanges)> RunBatchAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICustomerCredentialService>();

        var htxChanges = await service.ReconcileHtxMemberCredentialsAsync(DefaultBatchSize, ct);
        var evidenceChanges = await service.ReconcileEvidenceCredentialsAsync(DefaultBatchSize, ct);

        if (htxChanges > 0 || evidenceChanges > 0)
        {
            _logger.LogInformation(
                "CredentialReconciliationWorker batch complete: htxChanges={HtxChanges} evidenceChanges={EvidenceChanges}",
                htxChanges, evidenceChanges);
        }

        return (htxChanges, evidenceChanges);
    }

    private TimeSpan ResolveInterval()
    {
        var raw = _configuration["Priority:CredentialReconcileIntervalMinutes"];
        var minutes = int.TryParse(raw, out var configured)
            ? Math.Clamp(configured, MinIntervalMinutes, MaxIntervalMinutes)
            : DefaultIntervalMinutes;
        return TimeSpan.FromMinutes(minutes);
    }
}
