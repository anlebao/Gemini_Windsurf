using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T4: hosted scheduler for the invoice-obligation reconnect processor.
/// Logic lives in the scoped <see cref="IInvoiceObligationQueueProcessor"/> so it is
/// unit-testable; this service only ticks. A failed cycle is retried next interval —
/// obligations are durable rows, nothing is lost.
/// </summary>
public sealed class InvoiceObligationQueueWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<InvoiceObligationQueueWorker> _logger;
    private readonly TimeSpan _pollInterval;

    public InvoiceObligationQueueWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<InvoiceObligationQueueWorker> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _pollInterval = TimeSpan.FromMinutes(configuration.GetValue<int>("InvoiceObligation:PollIntervalMinutes", 5));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using IServiceScope scope = _scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<IInvoiceObligationQueueProcessor>();
                int submitted = await processor.ProcessPendingAsync(stoppingToken);
                if (submitted > 0)
                {
                    _logger.LogInformation("InvoiceObligationQueueWorker: submitted {Count} obligations", submitted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "InvoiceObligationQueueWorker: cycle failed — retrying next interval");
            }

            try
            {
                await Task.Delay(_pollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
