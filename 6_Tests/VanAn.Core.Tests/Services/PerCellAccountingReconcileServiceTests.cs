using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// Edge-Cell S1/T6: per-cell daily reconciliation compares paid-order count/sum against
/// accounting entries keyed by order reference and reports mismatches as data.
/// </summary>
public class PerCellAccountingReconcileServiceTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("d6700006-0000-0000-0000-000000000006"));

    [Fact]
    public async Task Reconcile_NoOrders_BalancedEmptyReport()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var service = new PerCellAccountingReconcileService(scope.Context, new Mock<IAccountingEntryRepository>().Object, NullLogger<PerCellAccountingReconcileService>.Instance);

        CellAccountingReconcileReport report = await service.ReconcileCellAsync("cell-test", DateOnly.FromDateTime(DateTime.UtcNow));

        Assert.True(report.Balanced);
        Assert.Equal(0, report.OrderCount);
        Assert.Equal(0m, report.OrderSum);
        Assert.Empty(report.DivergentOrderIds);
        Assert.Equal("cell-test", report.CellId);
    }

    [Fact]
    public async Task Reconcile_OrderWithMatchingEntries_Balanced()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Order order = await SeedPaidOrderAsync(scope, 42_000m);
        Mock<IAccountingEntryRepository> entries = EntriesReturning(
            RevenueEntry(order, 42_000m));

        var service = new PerCellAccountingReconcileService(scope.Context, entries.Object, NullLogger<PerCellAccountingReconcileService>.Instance);
        CellAccountingReconcileReport report = await service.ReconcileCellAsync("cell-test", DateOnly.FromDateTime(DateTime.UtcNow));

        Assert.True(report.Balanced);
        Assert.Equal(1, report.OrderCount);
        Assert.Equal(42_000m, report.OrderSum);
        Assert.Equal(1, report.MatchedEntryOrderCount);
        Assert.Equal(42_000m, report.RevenueEntrySum);
        Assert.Empty(report.DivergentOrderIds);
    }

    [Fact]
    public async Task Reconcile_OrderWithoutEntries_ReportsDivergence()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Order order = await SeedPaidOrderAsync(scope, 42_000m);
        Mock<IAccountingEntryRepository> entries = EntriesReturning();

        var service = new PerCellAccountingReconcileService(scope.Context, entries.Object, NullLogger<PerCellAccountingReconcileService>.Instance);
        CellAccountingReconcileReport report = await service.ReconcileCellAsync("cell-test", DateOnly.FromDateTime(DateTime.UtcNow));

        Assert.False(report.Balanced);
        Assert.Equal(1, report.OrderCount);
        Assert.Equal(0, report.MatchedEntryOrderCount);
        Assert.Single(report.DivergentOrderIds);
        Assert.Equal(order.Id, report.DivergentOrderIds[0]);
    }

    [Fact]
    public async Task Reconcile_SumMismatch_ReportedUnbalanced()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        Order order = await SeedPaidOrderAsync(scope, 42_000m);
        Mock<IAccountingEntryRepository> entries = EntriesReturning(
            RevenueEntry(order, 40_000m)); // 2k missing — entries exist but sum diverges

        var service = new PerCellAccountingReconcileService(scope.Context, entries.Object, NullLogger<PerCellAccountingReconcileService>.Instance);
        CellAccountingReconcileReport report = await service.ReconcileCellAsync("cell-test", DateOnly.FromDateTime(DateTime.UtcNow));

        Assert.False(report.Balanced);
        Assert.Empty(report.DivergentOrderIds); // count matches — the SUM diverges
        Assert.Equal(42_000m, report.OrderSum);
        Assert.Equal(40_000m, report.RevenueEntrySum);
    }

    // ── Helpers ─────────────────────────────────────────────────

    private static AccountingEntry RevenueEntry(Order order, decimal amount)
    {
        return AccountingEntry.CreateRevenue(
            order.TenantId,
            AccountingPeriod.Create(DateTime.UtcNow.Year, DateTime.UtcNow.Month),
            new Money(amount),
            "reconcile fixture",
            accountCode: "511",
            reference: $"{order.Id}-PMT-{Guid.NewGuid()}",
            paymentMethod: "cash");
    }

    private static Mock<IAccountingEntryRepository> EntriesReturning(params AccountingEntry[] entries)
    {
        Mock<IAccountingEntryRepository> repo = new();
        repo.Setup(r => r.GetByTenantAndTransactionDateRangeAsync(
                It.IsAny<TenantId>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(entries);
        return repo;
    }

    private static async Task<Order> SeedPaidOrderAsync(TestContextScope scope, decimal totalAmount)
    {
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(Tenant, $"tenant-{Tenant.Value:N}", TenantSettings.Empty()));
        Order order = Order.Create(Guid.NewGuid(), Tenant, customerId: null, []);
        order.ConfirmPayment($"txn-{order.Id:N}", "CASH");
        // Empty-item orders total zero; reconciliation tests pin the sum via reflection,
        // same pattern the T5 detector tests use for legacy PaymentStatus.
        typeof(Order).GetProperty(nameof(Order.TotalAmount))!.SetValue(order, totalAmount);
        scope.Context.Orders.Add(order);
        await scope.Context.SaveChangesAsync();
        return order;
    }
}
