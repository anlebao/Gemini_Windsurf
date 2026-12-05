using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services;

public class AccountingPostingIntentWorkerTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("e1ce1001-0000-0000-0000-000000000001"));

    [Fact]
    public async Task ProcessBatch_ValidIntent_RecordsPaymentGeneratesEntriesAndMarksProcessed()
    {
        Order order = CreateOrder();
        string transactionId = $"txn-{Guid.NewGuid():N}";
        OutboxEvent intent = CreateIntent(order, transactionId);
        OrderPaymentEntity payment = new(Tenant, order.Id, order.TotalAmount, order.PaymentMethod, transactionId);

        Mock<IOutboxRepository> outbox = new();
        outbox.Setup(o => o.GetPendingEventsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([intent]);

        Mock<IOrderRepository> orderRepository = new();
        orderRepository.Setup(r => r.GetByIdWithIncludesIgnoreFiltersAsync(order.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);

        Mock<IOrderService> orderService = new();
        orderService.Setup(s => s.RecordOrderPaymentAsync(
                order,
                order.TotalAmount,
                order.PaymentMethod,
                transactionId,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(payment);
        orderService.Setup(s => s.GenerateForPaymentAsync(order, payment, Tenant))
            .Returns(Task.CompletedTask);

        AccountingPostingIntentWorker worker = BuildWorker(outbox, orderRepository, orderService);
        await InvokeProcessBatchAsync(worker);

        orderService.Verify(s => s.RecordOrderPaymentAsync(
            order,
            order.TotalAmount,
            order.PaymentMethod,
            transactionId,
            null,
            It.IsAny<CancellationToken>()), Times.Once);
        orderService.Verify(s => s.GenerateForPaymentAsync(order, payment, Tenant), Times.Once);
        outbox.Verify(o => o.MarkAsProcessedAsync(intent.OutboxEventId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessBatch_MultipleValidIntents_ProcessesOldestFirst()
    {
        Order olderOrder = CreateOrder();
        Order newerOrder = CreateOrder();
        string olderTransaction = $"txn-older-{Guid.NewGuid():N}";
        string newerTransaction = $"txn-newer-{Guid.NewGuid():N}";
        OutboxEvent newerIntent = CreateIntent(newerOrder, newerTransaction);
        OutboxEvent olderIntent = CreateIntent(olderOrder, olderTransaction);
        DateTime now = DateTime.UtcNow;
        SetCreatedAt(newerIntent, now.AddMinutes(-1));
        SetCreatedAt(olderIntent, now.AddMinutes(-5));

        Mock<IOutboxRepository> outbox = new();
        outbox.Setup(o => o.GetPendingEventsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([newerIntent, olderIntent]); // repository order intentionally wrong; worker must re-order

        Mock<IOrderRepository> orderRepository = new();
        orderRepository.Setup(r => r.GetByIdWithIncludesIgnoreFiltersAsync(olderOrder.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(olderOrder);
        orderRepository.Setup(r => r.GetByIdWithIncludesIgnoreFiltersAsync(newerOrder.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(newerOrder);

        List<string> processedTransactions = [];
        Mock<IOrderService> orderService = new();
        OrderPaymentEntity payment = new(Tenant, olderOrder.Id, olderOrder.TotalAmount, olderOrder.PaymentMethod, olderTransaction);
        orderService.Setup(s => s.RecordOrderPaymentAsync(
                It.IsAny<Order>(), It.IsAny<decimal>(), It.IsAny<string?>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .Callback<Order, decimal, string?, string, string?, CancellationToken>((_, _, _, sourceEventId, _, _) =>
                processedTransactions.Add(sourceEventId))
            .ReturnsAsync(payment);
        orderService.Setup(s => s.GenerateForPaymentAsync(It.IsAny<Order>(), It.IsAny<OrderPaymentEntity>(), Tenant))
            .Returns(Task.CompletedTask);

        AccountingPostingIntentWorker worker = BuildWorker(outbox, orderRepository, orderService);
        await InvokeProcessBatchAsync(worker);

        Assert.Equal(new[] { olderTransaction, newerTransaction }, processedTransactions);
        outbox.Verify(o => o.MarkAsProcessedAsync(olderIntent.OutboxEventId, It.IsAny<CancellationToken>()), Times.Once);
        outbox.Verify(o => o.MarkAsProcessedAsync(newerIntent.OutboxEventId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessBatch_AccountingStillFailing_LeavesIntentPendingForRetry()
    {
        Order order = CreateOrder();
        string transactionId = $"txn-{Guid.NewGuid():N}";
        OutboxEvent intent = CreateIntent(order, transactionId);
        OrderPaymentEntity payment = new(Tenant, order.Id, order.TotalAmount, order.PaymentMethod, transactionId);

        Mock<IOutboxRepository> outbox = new();
        outbox.Setup(o => o.GetPendingEventsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([intent]);

        Mock<IOrderRepository> orderRepository = new();
        orderRepository.Setup(r => r.GetByIdWithIncludesIgnoreFiltersAsync(order.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);

        Mock<IOrderService> orderService = new();
        orderService.Setup(s => s.RecordOrderPaymentAsync(
                It.IsAny<Order>(), It.IsAny<decimal>(), It.IsAny<string?>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(payment);
        orderService.Setup(s => s.GenerateForPaymentAsync(order, payment, Tenant))
            .ThrowsAsync(new InvalidOperationException("simulated accounting still unreachable"));

        AccountingPostingIntentWorker worker = BuildWorker(outbox, orderRepository, orderService);
        await InvokeProcessBatchAsync(worker);

        outbox.Verify(o => o.MarkAsProcessedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessBatch_AccountingHealsOnLaterRun_CompletesOriginallyFailedIntent()
    {
        Order order = CreateOrder();
        string transactionId = $"txn-{Guid.NewGuid():N}";
        OutboxEvent intent = CreateIntent(order, transactionId);
        OrderPaymentEntity payment = new(Tenant, order.Id, order.TotalAmount, order.PaymentMethod, transactionId);
        bool accountingAvailable = false;

        Mock<IOutboxRepository> outbox = new();
        outbox.Setup(o => o.GetPendingEventsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([intent]);

        Mock<IOrderRepository> orderRepository = new();
        orderRepository.Setup(r => r.GetByIdWithIncludesIgnoreFiltersAsync(order.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);

        Mock<IOrderService> orderService = new();
        orderService.Setup(s => s.RecordOrderPaymentAsync(
                It.IsAny<Order>(), It.IsAny<decimal>(), It.IsAny<string?>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(payment);
        orderService.Setup(s => s.GenerateForPaymentAsync(order, payment, Tenant))
            .Returns(() => accountingAvailable
                ? Task.CompletedTask
                : Task.FromException(new InvalidOperationException("simulated WAN/accounting outage")));

        AccountingPostingIntentWorker worker = BuildWorker(outbox, orderRepository, orderService);

        await InvokeProcessBatchAsync(worker);
        outbox.Verify(o => o.MarkAsProcessedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        accountingAvailable = true;
        await InvokeProcessBatchAsync(worker);

        outbox.Verify(o => o.MarkAsProcessedAsync(intent.OutboxEventId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessBatch_OtherOutboxEvents_AreIgnored()
    {
        OutboxEvent other = new(
            Tenant,
            new ElectronicInvoiceId(Guid.Empty),
            "OrderCreated",
            "{}");

        Mock<IOutboxRepository> outbox = new();
        outbox.Setup(o => o.GetPendingEventsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([other]);
        Mock<IOrderRepository> orderRepository = new();
        Mock<IOrderService> orderService = new();

        AccountingPostingIntentWorker worker = BuildWorker(outbox, orderRepository, orderService);
        await InvokeProcessBatchAsync(worker);

        orderRepository.Verify(r => r.GetByIdWithIncludesIgnoreFiltersAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        orderService.VerifyNoOtherCalls();
        outbox.Verify(o => o.MarkAsProcessedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static AccountingPostingIntentWorker BuildWorker(
        Mock<IOutboxRepository> outbox,
        Mock<IOrderRepository> orderRepository,
        Mock<IOrderService> orderService)
    {
        ServiceCollection services = new();
        services.AddScoped<IOutboxRepository>(_ => outbox.Object);
        services.AddScoped<IOrderRepository>(_ => orderRepository.Object);
        services.AddScoped<IOrderService>(_ => orderService.Object);
        ServiceProvider provider = services.BuildServiceProvider();

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AccountingPostingIntent:PollIntervalMs"] = "10",
                ["AccountingPostingIntent:BatchSize"] = "25"
            })
            .Build();

        return new AccountingPostingIntentWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AccountingPostingIntentWorker>.Instance,
            configuration);
    }

    private static async Task InvokeProcessBatchAsync(AccountingPostingIntentWorker worker)
    {
        MethodInfo method = typeof(AccountingPostingIntentWorker).GetMethod(
            "ProcessBatchAsync",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("ProcessBatchAsync not found");
        await ((Task)method.Invoke(worker, [CancellationToken.None])!).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static void SetCreatedAt(OutboxEvent outboxEvent, DateTime createdAt)
    {
        FieldInfo backingField = typeof(VanAn.Shared.Domain.Common.BaseEntity).GetField(
            "<CreatedAt>k__BackingField",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("BaseEntity.CreatedAt backing field not found");
        backingField.SetValue(outboxEvent, createdAt);
    }

    private static OutboxEvent CreateIntent(Order order, string transactionId)
    {
        var payload = new
        {
            orderId = order.Id,
            tenantId = Tenant.Value,
            transactionId,
            paymentMethod = order.PaymentMethod,
            totalAmount = order.TotalAmount,
            subTotal = order.SubTotal,
            discountAmount = order.DiscountAmount,
            totalVatAmount = order.TotalVatAmount,
            depositPaidAmount = order.DepositPaidAmount,
            orderDate = order.OrderDate,
            schemaVersion = 1,
            status = "Pending",
            reason = "CentralizedAccountingUnreachable",
            occurredAt = DateTime.UtcNow
        };

        return new OutboxEvent(
            Tenant,
            new ElectronicInvoiceId(Guid.Empty),
            AccountingPostingIntentWorker.EventType,
            JsonSerializer.Serialize(payload));
    }

    private static Order CreateOrder()
    {
        Guid orderId = Guid.NewGuid();
        OrderItem item = OrderItem.Create(
            Guid.NewGuid(),
            Tenant,
            orderId,
            Guid.NewGuid(),
            quantity: 1,
            unitPrice: 100_000m);
        return Order.Create(orderId, Tenant, customerId: null, [item]);
    }
}
