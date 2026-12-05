using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Consumes durable AccountingPostingRequested intents created when centralized accounting
/// was unreachable during payment confirmation. The intent is complete only after payment
/// and accounting entries exist; publish/retry infrastructure must not mark it done earlier.
/// </summary>
public sealed class AccountingPostingIntentWorker : BackgroundService
{
    public const string EventType = "AccountingPostingRequested";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AccountingPostingIntentWorker> _logger;
    private readonly TimeSpan _pollInterval;
    private readonly int _batchSize;

    public AccountingPostingIntentWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<AccountingPostingIntentWorker> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _pollInterval = TimeSpan.FromMilliseconds(configuration.GetValue<int>("AccountingPostingIntent:PollIntervalMs", 5000));
        _batchSize = configuration.GetValue<int>("AccountingPostingIntent:BatchSize", 25);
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
                _logger.LogWarning(ex, "AccountingPostingIntentWorker: batch failed — will retry next cycle");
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
        IOrderRepository orderRepository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
        IOrderService orderService = scope.ServiceProvider.GetRequiredService<IOrderService>();

        List<OutboxEvent> events = await outbox.GetPendingEventsAsync(_batchSize, cancellationToken);
        foreach (OutboxEvent intent in events.Where(e => e.EventType == EventType).OrderBy(e => e.CreatedAt))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await ProcessIntentAsync(intent, orderRepository, orderService, cancellationToken);
                await outbox.MarkAsProcessedAsync(intent.OutboxEventId, cancellationToken);
                _logger.LogInformation("AccountingPostingIntentWorker: processed intent {OutboxEventId}", intent.OutboxEventId);
            }
            catch (Exception ex)
            {
                // Keep the intent retryable. Marking failed here would make the generic outbox
                // retry semantics own accounting recovery, which this worker intentionally owns.
                _logger.LogWarning(ex, "AccountingPostingIntentWorker: intent {OutboxEventId} not complete — remains pending", intent.OutboxEventId);
            }
        }
    }

    private static async Task ProcessIntentAsync(
        OutboxEvent intent,
        IOrderRepository orderRepository,
        IOrderService orderService,
        CancellationToken cancellationToken)
    {
        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        JsonElement root = payload.RootElement;

        Guid orderId = root.GetProperty("orderId").GetGuid();
        Guid tenantId = root.GetProperty("tenantId").GetGuid();
        string transactionId = root.GetProperty("transactionId").GetString()
            ?? throw new InvalidOperationException("AccountingPostingRequested missing transactionId");
        string? paymentMethod = root.TryGetProperty("paymentMethod", out JsonElement methodElement)
            ? methodElement.GetString()
            : null;

        Order? order = await orderRepository.GetByIdWithIncludesIgnoreFiltersAsync(orderId, cancellationToken);
        if (order == null)
        {
            throw new InvalidOperationException($"Order {orderId} for AccountingPostingRequested intent was not found locally");
        }

        decimal depositOffset = order.DepositPaidAmount > 0
            ? Math.Min(order.DepositPaidAmount, order.SubTotal - order.DiscountAmount)
            : 0m;
        decimal cashAmount = order.TotalAmount - depositOffset;

        var payment = await orderService.RecordOrderPaymentAsync(
            order,
            cashAmount,
            paymentMethod ?? order.PaymentMethod,
            transactionId,
            cancellationToken: cancellationToken);
        if (payment == null)
        {
            throw new InvalidOperationException($"OrderPayment could not be recorded for order {orderId}");
        }

        await orderService.GenerateForPaymentAsync(order, payment, new TenantId(tenantId));
    }
}
