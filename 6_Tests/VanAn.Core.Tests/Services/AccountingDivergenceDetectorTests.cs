using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using OutboxMessage = VanAn.CoreHub.Infrastructure.OutboxMessage;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// Edge-Cell S1/T5: detector scans committed order state, confirms zero-entry divergence
/// against central accounting, and requeues durable posting intents — crash-safe, idempotent.
/// </summary>
public class AccountingDivergenceDetectorTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("d3700001-0000-0000-0000-000000000001"));
    private static readonly TenantId Tenant2 = new(Guid.Parse("d3700002-0000-0000-0000-000000000002"));

    [Fact]
    public async Task Detect_NoPaidOrders_NoOp()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Mock<IAccountingEntryRepository> entries = new();
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.Equal(0, report.ScannedCount);
        Assert.Equal(0, report.RequeuedCount);
        Assert.Empty(GetOutboxRows(scope));
    }

    [Fact]
    public async Task Detect_PaidOrderWithZeroEntries_EnqueuesIntentAndAlert()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Order order = await SeedPaidOrderAsync(scope, Tenant, "TXN-ORIGINAL-1");
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.Equal(1, report.ScannedCount);
        Assert.Equal(1, report.RequeuedCount);
        Assert.Single(report.Divergences);
        Assert.Equal(order.Id, report.Divergences[0].OrderId);

        List<OutboxMessage> rows = GetOutboxRows(scope);
        OutboxMessage intent = Assert.Single(rows, r => r.EventType == AccountingPostingIntentWorker.EventType);
        Assert.Equal(order.Id, intent.CorrelationId);

        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        Assert.Equal(order.Id, payload.RootElement.GetProperty("orderId").GetGuid());
        Assert.Equal(Tenant.Value, payload.RootElement.GetProperty("tenantId").GetGuid());
        Assert.Equal("TXN-ORIGINAL-1", payload.RootElement.GetProperty("transactionId").GetString());
        Assert.Equal("Pending", payload.RootElement.GetProperty("status").GetString());
        Assert.Equal("AccountingDivergenceDetected", payload.RootElement.GetProperty("reason").GetString());
        Assert.Equal(1, payload.RootElement.GetProperty("schemaVersion").GetInt32());

        OutboxMessage alert = Assert.Single(rows, r => r.EventType == AccountingDivergenceDetector.AlertEventType);
        Assert.Equal(order.Id, alert.CorrelationId);
    }

    [Fact]
    public async Task Detect_PendingIntentAlreadyExists_DoesNotDuplicate()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Order order = await SeedPaidOrderAsync(scope, Tenant, "TXN-DUP");
        await EnqueueIntentAsync(scope, order, "TXN-DUP");
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.Equal(0, report.RequeuedCount);
        Assert.Equal(1, report.AlreadyHealingCount);
        Assert.Single(GetOutboxRows(scope, AccountingPostingIntentWorker.EventType));
        Assert.Empty(GetOutboxRows(scope, AccountingDivergenceDetector.AlertEventType));
    }

    [Fact]
    public async Task Detect_EntriesExist_Healthy()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedPaidOrderAsync(scope, Tenant, "TXN-HEALTHY");
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.Equal(1, report.HealthyCount);
        Assert.Equal(0, report.RequeuedCount);
        Assert.Empty(GetOutboxRows(scope));
    }

    [Fact]
    public async Task Detect_AccountingUnreachable_DefersWithoutWrites()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedPaidOrderAsync(scope, Tenant, "TXN-WANDOWN");
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated WAN partition"));
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.True(report.AccountingUnreachable);
        Assert.Equal(0, report.RequeuedCount);
        Assert.Equal(1, report.DeferredCount);
        Assert.Empty(GetOutboxRows(scope));
    }

    [Fact]
    public async Task Detect_RunTwice_Idempotent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedPaidOrderAsync(scope, Tenant, "TXN-IDEMPOTENT");
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport first = await detector.DetectAndRequeueAsync();
        AccountingDivergenceReport second = await detector.DetectAndRequeueAsync();

        Assert.Equal(1, first.RequeuedCount);
        Assert.Equal(0, second.RequeuedCount);
        Assert.Equal(1, second.AlreadyHealingCount);
        Assert.Single(GetOutboxRows(scope, AccountingPostingIntentWorker.EventType));
    }

    [Fact]
    public async Task Detect_LegacyOrderWithoutTransactionId_UsesRecoveryKey()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Order order = await SeedPaidOrderAsync(scope, Tenant, transactionId: null);
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        await detector.DetectAndRequeueAsync();

        OutboxMessage intent = Assert.Single(GetOutboxRows(scope, AccountingPostingIntentWorker.EventType));
        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        Assert.Equal($"recovery-{order.Id}", payload.RootElement.GetProperty("transactionId").GetString());
    }

    [Fact]
    public async Task Detect_LegacyOrderWithExistingPayment_ReusesPaymentSourceEventId()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider.SetTenant(Tenant.Value);
        Order order = await SeedPaidOrderAsync(scope, Tenant, transactionId: null);

        // C2-backfill shape: a synthetic payment row already exists centrally under its own key.
        // The detector must reuse THAT key so RecordOrderPaymentAsync stays idempotent
        // instead of duplicating the payment under "recovery-{orderId}".
        var payment = new OrderPaymentEntity(
            Tenant, order.Id, amount: 100_000m, method: "CASH",
            sourceEventId: $"backfill-{order.Id}");
        scope.AccountingContext.OrderPayments.Add(payment);
        await scope.AccountingContext.SaveChangesAsync();

        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        await detector.DetectAndRequeueAsync();

        OutboxMessage intent = Assert.Single(GetOutboxRows(scope, AccountingPostingIntentWorker.EventType));
        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        Assert.Equal($"backfill-{order.Id}", payload.RootElement.GetProperty("transactionId").GetString());
    }

    [Fact]
    public async Task Detect_CrossTenantOrders_AllScanned()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedPaidOrderAsync(scope, Tenant, "TXN-T1");
        await SeedPaidOrderAsync(scope, Tenant2, "TXN-T2");
        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.Equal(2, report.ScannedCount);
        Assert.Equal(2, report.RequeuedCount);
        Assert.Equal(2, GetOutboxRows(scope, AccountingPostingIntentWorker.EventType).Count);
    }

    [Fact]
    public async Task Detect_UnpaidOrder_Ignored()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, Tenant);
        Order order = CreateOrder(Tenant);
        scope.Context.Orders.Add(order);
        await scope.Context.SaveChangesAsync();
        Mock<IAccountingEntryRepository> entries = new();
        AccountingDivergenceDetector detector = BuildDetector(scope, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        Assert.Equal(0, report.ScannedCount);
        entries.Verify(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ── Helpers ─────────────────────────────────────────────────

    private static AccountingDivergenceDetector BuildDetector(TestContextScope scope, Mock<IAccountingEntryRepository> entries)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AccountingDivergence:LookbackDays"] = "7",
                ["AccountingDivergence:BatchSize"] = "100"
            })
            .Build();

        return new AccountingDivergenceDetector(
            scope.Context,
            new OutboxRepository(scope.Context, NullLogger<OutboxRepository>.Instance),
            entries.Object,
            NullLogger<AccountingDivergenceDetector>.Instance,
            configuration,
            scope.AccountingContext);
    }

    private static Order CreateOrder(TenantId tenant)
    {
        // Items intentionally empty: detector logic only depends on order header state,
        // and this avoids unrelated OrderItem → Product FK seeding in the SQLite fixture.
        return Order.Create(Guid.NewGuid(), tenant, customerId: null, []);
    }

    private static async Task SeedTenantAsync(TestContextScope scope, TenantId tenant)
    {
        // Each test owns a fresh SQLite database and seeds every tenant at most once,
        // so no existence check is needed here.
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(tenant, $"tenant-{tenant.Value:N}", TenantSettings.Empty()));
        await scope.Context.SaveChangesAsync();
    }

    private static async Task<Order> SeedPaidOrderAsync(TestContextScope scope, TenantId tenant, string? transactionId)
    {
        await SeedTenantAsync(scope, tenant);
        Order order = CreateOrder(tenant);
        if (transactionId != null)
        {
            order.ConfirmPayment(transactionId, "CASH");
        }
        else
        {
            // Legacy order: Paid without stored transaction key (pre-Sprint-B shape).
            typeof(Order).GetProperty(nameof(Order.PaymentStatus))!
                .SetValue(order, "Paid");
        }
        scope.Context.Orders.Add(order);
        await scope.Context.SaveChangesAsync();
        return order;
    }

    private static async Task EnqueueIntentAsync(TestContextScope scope, Order order, string transactionId)
    {
        var payload = new
        {
            orderId = order.Id,
            tenantId = order.TenantId.Value,
            transactionId,
            status = "Pending",
            reason = "AccountingDivergenceDetected",
            occurredAt = DateTime.UtcNow
        };
        var intent = new OutboxEvent(
            order.TenantId,
            new ElectronicInvoiceId(Guid.Empty),
            AccountingPostingIntentWorker.EventType,
            JsonSerializer.Serialize(payload),
            correlationId: order.Id);
        var outbox = new OutboxRepository(scope.Context, NullLogger<OutboxRepository>.Instance);
        await outbox.EnqueueAsync(intent);
        await scope.Context.SaveChangesAsync();
    }

    private static List<OutboxMessage> GetOutboxRows(TestContextScope scope, string? eventType = null)
    {
        // IgnoreQueryFilters: OutboxMessage is IMustHaveTenant and the test tenant provider
        // is empty — same precedent as OutboxRepository.GetPendingEventsAsync.
        IQueryable<OutboxMessage> query = scope.Context.OutboxMessages.IgnoreQueryFilters();
        if (eventType != null)
        {
            query = query.Where(m => m.EventType == eventType);
        }
        return [.. query];
    }
}
