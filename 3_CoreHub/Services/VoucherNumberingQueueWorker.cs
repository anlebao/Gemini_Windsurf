using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T3: hosted consumer for durable VoucherNumberingRequested intents.
/// Same ownership rule as AccountingPostingIntentWorker — NatsSyncWorker must not
/// publish/mark these events because durable reconnect processing lives here.
/// Intents stay pending until the central write actually commits.
/// </summary>
public sealed class VoucherNumberingQueueWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VoucherNumberingQueueWorker> _logger;
    private readonly TimeSpan _pollInterval;
    private readonly int _batchSize;

    public VoucherNumberingQueueWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<VoucherNumberingQueueWorker> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _pollInterval = TimeSpan.FromMilliseconds(configuration.GetValue<int>("VoucherNumbering:PollIntervalMs", 5000));
        _batchSize = configuration.GetValue<int>("VoucherNumbering:BatchSize", 25);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "VoucherNumberingQueueWorker: batch failed — will retry next cycle");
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

    private async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IOutboxRepository outbox = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();
        IVoucherNumberingQueueProcessor processor = scope.ServiceProvider.GetRequiredService<IVoucherNumberingQueueProcessor>();

        var events = await outbox.GetPendingEventsAsync(_batchSize, cancellationToken);
        foreach (OutboxEvent intent in events.Where(e => e.EventType == VoucherNumberingQueueProcessor.EventType).OrderBy(e => e.CreatedAt))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await processor.ProcessIntentAsync(intent, cancellationToken);
                await outbox.MarkAsProcessedAsync(intent.OutboxEventId, cancellationToken);
                _logger.LogInformation("VoucherNumberingQueueWorker: processed intent {OutboxEventId}", intent.OutboxEventId);
            }
            catch (Exception ex)
            {
                // Keep retryable — the numbering allocation is only complete when the central
                // entry write commits; premature failure marking would lose gap-free recovery.
                _logger.LogWarning(ex, "VoucherNumberingQueueWorker: intent {OutboxEventId} not complete — remains pending", intent.OutboxEventId);
            }
        }
    }
}
