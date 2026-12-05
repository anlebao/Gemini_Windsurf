using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Orchestration;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// Edge-Cell S1/T4: invoice obligations preserve IssuedAt (legal obligation time) while offline;
/// reconnect submission happens in original obligation order with per-tenant head-of-line blocking;
/// SubmittedAt is set only when the provider posting actually completes.
/// </summary>
public class InvoiceObligationQueueProcessorTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("d4700004-0000-0000-0000-000000000004"));
    private static readonly TenantId OtherTenant = new(Guid.Parse("d4700004-0000-0000-0000-0000000000ff"));

    [Fact]
    public async Task ProcessPending_OldestFirst_VerifiedByKeyOrder()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        DateTime baseTime = DateTime.UtcNow.AddHours(-3);
        PendingInvoiceQueue newer = SeedObligation(scope, Tenant, baseTime.AddHours(1), 20_000m);
        PendingInvoiceQueue older = SeedObligation(scope, Tenant, baseTime, 10_000m);
        await scope.AccountingContext.SaveChangesAsync();

        var keys = new List<string>();
        Mock<IEInvoiceOrchestrator> orchestrator = new();
        orchestrator.Setup(o => o.CreateInvoiceAsync(
                It.IsAny<TenantId>(), It.IsAny<OrderId>(), It.IsAny<InvoiceIdempotencyKey>(), It.IsAny<InvoiceType>(),
                It.IsAny<decimal>(), It.IsAny<decimal>(), It.IsAny<decimal>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<TenantId, OrderId, InvoiceIdempotencyKey, InvoiceType, decimal, decimal, decimal, string, string, string, CancellationToken>(
                (_, _, key, _, _, _, _, _, _, _, _) => keys.Add(key.Value))
            .ReturnsAsync(() => new ElectronicInvoiceId(Guid.NewGuid()));

        var processor = new InvoiceObligationQueueProcessor(scope.AccountingContext, orchestrator.Object, NullLogger<InvoiceObligationQueueProcessor>.Instance);
        await processor.ProcessPendingAsync();

        Assert.Equal(2, keys.Count);
        Assert.Equal($"PIQ-{older.QueueId:N}", keys[0]);
        Assert.Equal($"PIQ-{newer.QueueId:N}", keys[1]);
    }

    [Fact]
    public async Task ProcessPending_SuccessSetsSubmittedAt_IssuedAtImmutablyPreserved()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        DateTime issuedAt = DateTime.UtcNow.AddHours(-5);
        PendingInvoiceQueue obligation = SeedObligation(scope, Tenant, issuedAt, 42_000m);
        await scope.AccountingContext.SaveChangesAsync();

        Mock<IEInvoiceOrchestrator> orchestrator = BuildOrchestrator();
        var processor = new InvoiceObligationQueueProcessor(scope.AccountingContext, orchestrator.Object, NullLogger<InvoiceObligationQueueProcessor>.Instance);
        await processor.ProcessPendingAsync();

        scope.AccountingContext.ChangeTracker.Clear();
        PendingInvoiceQueue reloaded = await ReloadAsync(scope, obligation.QueueId);
        Assert.Equal(PendingInvoiceStatus.Invoiced, reloaded!.Status);
        Assert.NotNull(reloaded.SubmittedAt);
        Assert.True(Math.Abs((reloaded.IssuedAt - issuedAt).TotalSeconds) < 2, "IssuedAt must survive the roundtrip immutably");
        Assert.True(reloaded.SubmittedAt > reloaded.IssuedAt);
        Assert.NotNull(reloaded.InvoiceId);
    }

    [Fact]
    public async Task ProcessPending_FailureBlocksLaterObligationsOfSameTenantOnly()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        DateTime baseTime = DateTime.UtcNow.AddHours(-3);
        PendingInvoiceQueue failing = SeedObligation(scope, Tenant, baseTime, 10_000m);
        PendingInvoiceQueue sameTenantLater = SeedObligation(scope, Tenant, baseTime.AddHours(1), 20_000m);
        PendingInvoiceQueue otherTenantLater = SeedObligation(scope, OtherTenant, baseTime.AddHours(2), 30_000m);
        await scope.AccountingContext.SaveChangesAsync();

        Mock<IEInvoiceOrchestrator> orchestrator = new();
        orchestrator.Setup(o => o.CreateInvoiceAsync(
                It.IsAny<TenantId>(), It.IsAny<OrderId>(), It.IsAny<InvoiceIdempotencyKey>(), It.IsAny<InvoiceType>(),
                It.IsAny<decimal>(), It.IsAny<decimal>(), It.IsAny<decimal>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TenantId t, OrderId _, InvoiceIdempotencyKey _, InvoiceType _, decimal _2, decimal _3, decimal _4, string _5, string _6, string _7, CancellationToken _8) =>
                t == Tenant
                    ? throw new InvalidOperationException("provider unreachable")
                    : new ElectronicInvoiceId(Guid.NewGuid()));

        var processor = new InvoiceObligationQueueProcessor(scope.AccountingContext, orchestrator.Object, NullLogger<InvoiceObligationQueueProcessor>.Instance);
        int submitted = await processor.ProcessPendingAsync();

        Assert.Equal(1, submitted);
        scope.AccountingContext.ChangeTracker.Clear();
        Assert.Equal(PendingInvoiceStatus.PendingInvoice, (await ReloadAsync(scope, failing.QueueId)).Status);
        Assert.Equal(PendingInvoiceStatus.PendingInvoice, (await ReloadAsync(scope, sameTenantLater.QueueId)).Status);
        Assert.Equal(PendingInvoiceStatus.Invoiced, (await ReloadAsync(scope, otherTenantLater.QueueId)).Status);
    }

    [Fact]
    public async Task ProcessPending_LinkedInvoiceResumesWithoutRecreate()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        PendingInvoiceQueue obligation = SeedObligation(scope, Tenant, DateTime.UtcNow.AddHours(-2), 42_000m);
        Guid preLinked = Guid.NewGuid();
        obligation.LinkInvoice(preLinked);
        await scope.AccountingContext.SaveChangesAsync();

        Mock<IEInvoiceOrchestrator> orchestrator = BuildOrchestrator();
        var processor = new InvoiceObligationQueueProcessor(scope.AccountingContext, orchestrator.Object, NullLogger<InvoiceObligationQueueProcessor>.Instance);
        await processor.ProcessPendingAsync();

        orchestrator.Verify(o => o.CreateInvoiceAsync(
            It.IsAny<TenantId>(), It.IsAny<OrderId>(), It.IsAny<InvoiceIdempotencyKey>(), It.IsAny<InvoiceType>(),
            It.IsAny<decimal>(), It.IsAny<decimal>(), It.IsAny<decimal>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        orchestrator.Verify(o => o.SubmitInvoiceAsync(It.Is<ElectronicInvoiceId>(id => id.Value == preLinked), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Domain_NewObligation_HasIssuedAtButNeverSubmittedAt()
    {
        var obligation = new PendingInvoiceQueue(Tenant, new OrderId(Guid.NewGuid()), 42_000m, 2_000m);
        Assert.True(obligation.IssuedAt > DateTime.MinValue);
        Assert.Null(obligation.SubmittedAt);

        obligation.MarkAsSubmitted();
        Assert.NotNull(obligation.SubmittedAt);
        Assert.Equal(PendingInvoiceStatus.Invoiced, obligation.Status);
    }


    private static async Task<PendingInvoiceQueue> ReloadAsync(TestContextScope scope, Guid queueId)
    {
        return await scope.AccountingContext.PendingInvoiceQueues
            .IgnoreQueryFilters()
            .FirstAsync(q => q.QueueId == queueId);
    }

    // ── Helpers ─────────────────────────────────────────────────

    private static PendingInvoiceQueue SeedObligation(TestContextScope scope, TenantId tenant, DateTime issuedAt, decimal total)
    {
        var obligation = new PendingInvoiceQueue(tenant, new OrderId(Guid.NewGuid()), total, total / 10m, issuedAt);
        scope.AccountingContext.PendingInvoiceQueues.Add(obligation);
        return obligation;
    }

    private static Mock<IEInvoiceOrchestrator> BuildOrchestrator(List<Guid>? capture = null)
    {
        Mock<IEInvoiceOrchestrator> orchestrator = new();
        orchestrator.Setup(o => o.CreateInvoiceAsync(
                It.IsAny<TenantId>(), It.IsAny<OrderId>(), It.IsAny<InvoiceIdempotencyKey>(), It.IsAny<InvoiceType>(),
                It.IsAny<decimal>(), It.IsAny<decimal>(), It.IsAny<decimal>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new ElectronicInvoiceId(Guid.NewGuid()));
        return orchestrator;
    }
}
