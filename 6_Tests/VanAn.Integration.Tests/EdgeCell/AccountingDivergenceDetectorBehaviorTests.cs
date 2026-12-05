using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests.EdgeCell;

/// <summary>
/// Edge-Cell S1/T5 behavioral coverage: the crash-window seed (order committed Paid, no
/// durable intent, zero central entries) must be re-derived by the detector purely from
/// committed state, healed through the single intent path, and rescan idempotently clean.
/// Uses the real SQLite business DB (no Docker dependency) — the WAN partition itself is
/// covered by the toxiproxy fixture tests.
/// </summary>
public sealed class AccountingDivergenceDetectorBehaviorTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("e1ce0005-0000-0000-0000-0000000000a5"));

    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public async Task CrashWindowSeed_DetectorRequeues_RescanIdempotent_ThenHealsClean()
    {
        await using EdgeCellBusinessDb businessDb = await EdgeCellAccountingWanFixture.CreateBusinessDbAsync(Tenant.Value);
        await SeedPaidOrderAsync(businessDb);

        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        AccountingDivergenceDetector detector = BuildDetector(businessDb, entries);

        // ── Scan 1: divergence confirmed → exactly one intent + one alert ──
        AccountingDivergenceReport first = await detector.DetectAndRequeueAsync();

        first.ScannedCount.Should().Be(1);
        first.RequeuedCount.Should().Be(1);
        first.Divergences.Should().ContainSingle();

        List<VanAn.CoreHub.Infrastructure.OutboxMessage> rows = [.. businessDb.Context.OutboxMessages.IgnoreQueryFilters()];
        VanAn.CoreHub.Infrastructure.OutboxMessage intent = rows.Should().ContainSingle(m =>
            m.EventType == AccountingPostingIntentWorker.EventType).Subject;
        rows.Should().ContainSingle(m => m.EventType == AccountingDivergenceDetector.AlertEventType);

        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        payload.RootElement.GetProperty("transactionId").GetString().Should().Be("TXN-CRASH-WINDOW");
        payload.RootElement.GetProperty("status").GetString().Should().Be("Pending");
        payload.RootElement.GetProperty("reason").GetString().Should().Be("AccountingDivergenceDetected");
        payload.RootElement.GetProperty("schemaVersion").GetInt32().Should().Be(1);

        // ── Scan 2: pending intent exists → no duplicates (idempotent rescan) ──
        AccountingDivergenceReport second = await detector.DetectAndRequeueAsync();

        second.RequeuedCount.Should().Be(0);
        second.AlreadyHealingCount.Should().Be(1);
        businessDb.Context.OutboxMessages.IgnoreQueryFilters().Count(m => m.EventType == AccountingPostingIntentWorker.EventType)
            .Should().Be(1, "the second scan must not duplicate the healing intent");

        // ── Scan 3: entries now exist (worker healed) → healthy, zero writes ──
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        AccountingDivergenceReport third = await detector.DetectAndRequeueAsync();

        third.HealthyCount.Should().Be(1);
        third.RequeuedCount.Should().Be(0);
    }

    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public async Task WanDown_AccountingUnreachable_DefersWithoutAnyWrites()
    {
        await using EdgeCellBusinessDb businessDb = await EdgeCellAccountingWanFixture.CreateBusinessDbAsync(Tenant.Value);
        await SeedPaidOrderAsync(businessDb);

        Mock<IAccountingEntryRepository> entries = new();
        entries.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated WAN partition — central accounting unreachable"));

        AccountingDivergenceDetector detector = BuildDetector(businessDb, entries);

        AccountingDivergenceReport report = await detector.DetectAndRequeueAsync();

        report.AccountingUnreachable.Should().BeTrue();
        report.RequeuedCount.Should().Be(0);
        businessDb.Context.OutboxMessages.IgnoreQueryFilters().Should().BeEmpty(
            "during WAN-down the detector cannot confirm divergence and must not spam the outbox");
    }

    private static AccountingDivergenceDetector BuildDetector(EdgeCellBusinessDb businessDb, Mock<IAccountingEntryRepository> entries)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AccountingDivergence:LookbackDays"] = "7",
                ["AccountingDivergence:BatchSize"] = "100"
            })
            .Build();

        return new AccountingDivergenceDetector(
            businessDb.Context,
            new OutboxRepository(businessDb.Context, NullLogger<OutboxRepository>.Instance),
            entries.Object,
            NullLogger<AccountingDivergenceDetector>.Instance,
            configuration);
    }

    private static async Task SeedPaidOrderAsync(EdgeCellBusinessDb businessDb)
    {
        businessDb.Context.Tenants.Add(TenantEntity.CreateCompany(Tenant, "edgecell-t5-behavior", TenantSettings.Empty()));
        await businessDb.Context.SaveChangesAsync();

        // Items intentionally empty: detection is order-header state only.
        Order order = Order.Create(Guid.NewGuid(), Tenant, customerId: null, []);
        order.ConfirmPayment("TXN-CRASH-WINDOW", "CASH");
        businessDb.Context.Orders.Add(order);
        await businessDb.Context.SaveChangesAsync();
    }
}
