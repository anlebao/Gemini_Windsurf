using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6C TDD (SRS v2.2): prepaid credit wallet — grant/burn FEFO/expiry/idempotency.
/// Real SQLite shared-cache in-memory. AC-2.2.1/2/4/5/7 coverage.
/// </summary>
public class PriorityCreditWalletTests
{
    private static readonly Guid CustomerA = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantX = Guid.Parse("20000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Payment1 = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly Guid Payment2 = Guid.Parse("30000000-0000-0000-0000-000000000002");
    private static readonly Guid Session1 = Guid.Parse("40000000-0000-0000-0000-000000000001");
    private static readonly Guid Session2 = Guid.Parse("40000000-0000-0000-0000-000000000002");

    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    private static (TestContextScope Scope, PriorityCreditWalletService Wallet) CreateWallet()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        return (scope, wallet);
    }

    // ── AC-2.2.1: grant on purchase ──────────────────────────────────

    [Fact(DisplayName = "PR6C-T1: grant purchase → account + lot + ledger entry, balance đúng")]
    public async Task Grant_CreatesAccountLotLedger()
    {
        var (scope, wallet) = CreateWallet();
        var result = await wallet.GrantPurchaseAsync(
            CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);

        result.Should().Be(CreditGrantResult.Applied);
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.HasAccount.Should().BeTrue();
        view.BalanceVnd.Should().Be(50_000m);
        view.Lots.Should().HaveCount(1);
        view.Lots[0].PlanCode.Should().Be("vip-ticket-week");
        view.Lots[0].ExpiresAt.Should().Be(T0.AddDays(7));

        var ledger = scope.Context.PriorityCreditLedgerEntries.IgnoreQueryFilters().ToList();
        ledger.Should().HaveCount(1);
        ledger[0].Kind.Should().Be(CreditLedgerKind.Purchase);
        ledger[0].AmountVnd.Should().Be(50_000m);
        ledger[0].BalanceAfterVnd.Should().Be(50_000m);
        ledger[0].ReferenceId.Should().Be(Payment1);
    }

    [Fact(DisplayName = "PR6C-T2: grant replay cùng paymentId → AlreadyProcessed, không double-grant")]
    public async Task Grant_Replay_Idempotent()
    {
        var (_, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);
        var replay = await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);

        replay.Should().Be(CreditGrantResult.AlreadyProcessed);
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(50_000m); // không double
    }

    [Fact(DisplayName = "PR6C-T3: membership plan NeverExpires → lot không có ExpiresAt")]
    public async Task Grant_Membership_NoExpiry()
    {
        var (_, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-member-annual", 1_900_000m, CreditExpiryPolicy.NeverExpires, 365, Payment1, T0);
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.Lots[0].ExpiresAt.Should().BeNull();
    }

    // ── AC-2.2.2: burn FEFO ──────────────────────────────────────────

    [Fact(DisplayName = "PR6C-T4: burn trừ đúng fee, ledger có tenant attribution + session ref")]
    public async Task Burn_DeductsWithAttribution()
    {
        var (scope, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);

        var result = await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddHours(1));

        result.Applied.Should().BeTrue();
        result.BurnedVnd.Should().Be(20_000m);
        result.Partial.Should().BeFalse();
        result.BalanceAfterVnd.Should().Be(30_000m);

        var burn = scope.Context.PriorityCreditLedgerEntries.IgnoreQueryFilters()
            .Single(e => e.Kind == CreditLedgerKind.Burn);
        burn.AttributedTenantId.Should().Be(TenantX);
        burn.ReferenceId.Should().Be(Session1);
        burn.AmountVnd.Should().Be(-20_000m);
    }

    [Fact(DisplayName = "PR6C-T5: FEFO — burn trừ lot sắp hết hạn trước")]
    public async Task Burn_Fefo_ExpiringLotFirst()
    {
        var (scope, wallet) = CreateWallet();
        // Lot 1: vé 50k hết hạn 7 ngày; Lot 2: membership 300k không hết hạn.
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);
        await wallet.GrantPurchaseAsync(CustomerA, "vip-member-monthly", 300_000m, CreditExpiryPolicy.NeverExpires, 30, Payment2, T0);

        await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddHours(1));

        var lots = scope.Context.PriorityCreditLots.IgnoreQueryFilters().OrderBy(l => l.PurchasedAt).ThenBy(l => l.PlanCode).ToList();
        var ticket = lots.Single(l => l.PlanCode == "vip-ticket-week");
        var member = lots.Single(l => l.PlanCode == "vip-member-monthly");
        ticket.RemainingVnd.Should().Be(30_000m, "vé hết hạn trước → trừ vé trước");
        member.RemainingVnd.Should().Be(300_000m, "membership không bị đụng");
    }

    [Fact(DisplayName = "PR6C-T6: burn vượt lot đầu → spill sang lot sau (multi-lot burn)")]
    public async Task Burn_MultiLot_Spillover()
    {
        var (scope, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);
        await wallet.GrantPurchaseAsync(CustomerA, "vip-member-monthly", 300_000m, CreditExpiryPolicy.NeverExpires, 30, Payment2, T0);

        var result = await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 80_000m, null, T0.AddHours(1));

        result.BurnedVnd.Should().Be(80_000m);
        var ticket = scope.Context.PriorityCreditLots.IgnoreQueryFilters().Single(l => l.PlanCode == "vip-ticket-week");
        var member = scope.Context.PriorityCreditLots.IgnoreQueryFilters().Single(l => l.PlanCode == "vip-member-monthly");
        ticket.RemainingVnd.Should().Be(0m);
        ticket.Status.Should().Be(CreditLotStatus.Exhausted);
        member.RemainingVnd.Should().Be(270_000m);
        scope.Context.PriorityCreditLedgerEntries.IgnoreQueryFilters().Count(e => e.Kind == CreditLedgerKind.Burn)
            .Should().Be(2, "mỗi lot một entry — trace FEFO");
    }

    // ── AC-2.2.5: partial burn, không chặn check-in ──────────────────

    [Fact(DisplayName = "PR6C-T7: balance 5k fee 20k → burn partial 5k về 0, không âm")]
    public async Task Burn_InsufficientClamped_Partial()
    {
        var (scope, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 5_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);

        var result = await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddHours(1));

        result.BurnedVnd.Should().Be(5_000m);
        result.Partial.Should().BeTrue();
        result.BalanceAfterVnd.Should().Be(0m);
    }

    [Fact(DisplayName = "PR6C-T8: burn replay cùng session → skip, không trừ lần 2")]
    public async Task Burn_Replay_Idempotent()
    {
        var (_, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);
        await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddHours(1));

        var replay = await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddHours(2));

        replay.Applied.Should().BeFalse();
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(30_000m);
    }

    [Fact(DisplayName = "PR6C-T9: lot quá hạn (chưa worker xử lý) không được burn")]
    public async Task Burn_ExpiredLotNotBurnable()
    {
        var (_, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);

        // Sau 8 ngày — vé đã hết hạn dù worker chưa chạy.
        var result = await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddDays(8));

        result.Applied.Should().BeFalse();
    }

    // ── AC-2.2.4: expiry worker ──────────────────────────────────────

    [Fact(DisplayName = "PR6C-T10: expiry worker trừ remainder vé hết hạn, không đụng membership")]
    public async Task Expiry_ForfeitsTicketOnly()
    {
        var (scope, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);
        await wallet.GrantPurchaseAsync(CustomerA, "vip-member-monthly", 300_000m, CreditExpiryPolicy.NeverExpires, 30, Payment2, T0);
        await wallet.BurnForCheckinAsync(CustomerA, TenantX, Session1, 20_000m, null, T0.AddHours(1)); // vé còn 30k

        var expired = await wallet.ExpireDueLotsAsync(T0.AddDays(8));

        expired.Should().Be(1);
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(300_000m, "vé 30k bị forfeit, membership 300k nguyên");
        var ticket = scope.Context.PriorityCreditLots.IgnoreQueryFilters().Single(l => l.PlanCode == "vip-ticket-week");
        ticket.Status.Should().Be(CreditLotStatus.Expired);
        scope.Context.PriorityCreditLedgerEntries.IgnoreQueryFilters().Single(e => e.Kind == CreditLedgerKind.Expiry)
            .AmountVnd.Should().Be(-30_000m);
    }

    [Fact(DisplayName = "PR6C-T11: expiry worker chạy 2 lần → lần 2 không trừ lại (idempotent)")]
    public async Task Expiry_Idempotent()
    {
        var (_, wallet) = CreateWallet();
        await wallet.GrantPurchaseAsync(CustomerA, "vip-ticket-week", 50_000m, CreditExpiryPolicy.ExpiresWithDuration, 7, Payment1, T0);

        await wallet.ExpireDueLotsAsync(T0.AddDays(8));
        var second = await wallet.ExpireDueLotsAsync(T0.AddDays(9));

        second.Should().Be(0);
        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(0m);
    }

    // ── AC-2.2.7: ledger append-only — Adjustment bắt buộc note ──────

    [Fact(DisplayName = "PR6C-T12: Adjustment không có lý do → entity reject")]
    public void Adjustment_RequiresNote()
    {
        var act = () => PriorityCreditLedger.Create(
            Guid.NewGuid(), Guid.Empty, CreditLedgerKind.Adjustment, 1000m, 1000m,
            "adjustment", null, null, "adj-key-1", null);
        act.Should().Throw<ArgumentException>();
    }
}
