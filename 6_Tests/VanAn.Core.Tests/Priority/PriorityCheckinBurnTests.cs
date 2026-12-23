using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6C3 TDD (SRS v2.2 §F2 + AC-2.2.2/3/5): burn-down phí check-in — tenant fee resolve,
/// annual discount, partial burn, idempotency, no-fee/no-credit no-op.
/// </summary>
public class PriorityCheckinBurnTests
{
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000c1");
    private static readonly Guid TenantX = Guid.Parse("20000000-0000-0000-0000-0000000000c2");
    private static readonly Guid SessionA = Guid.Parse("40000000-0000-0000-0000-0000000000aa");
    private static readonly Guid PaymentA = Guid.Parse("30000000-0000-0000-0000-0000000000aa");
    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    private static (TestContextScope Scope, PriorityCheckinBurnService Burn, PriorityCreditWalletService Wallet) CreateSut()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        var burn = new PriorityCheckinBurnService(scope.Context, wallet, NullLogger<PriorityCheckinBurnService>.Instance);
        return (scope, burn, wallet);
    }

    private static async Task SeedConfigAsync(TestContextScope scope, decimal? checkinFee, int? discountPct)
    {
        // FK: config thuộc tenant — seed tenant trước (pattern PriorityServiceFeeTests).
        scope.TenantProvider!.SetTenant(TenantX);
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(TenantX)))
        {
            scope.Context.Tenants.Add(VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(
                new TenantId(TenantX), $"Tenant {TenantX:N}"));
            await scope.Context.SaveChangesAsync();
            scope.Context.ChangeTracker.Clear();
        }
        var cfg = TenantPriorityConfig.Create(
            new TenantId(TenantX), ServiceFeeMode.None, null, null, T0.AddDays(-1), 1, "test", null);
        if (checkinFee.HasValue || discountPct.HasValue)
            cfg.SetVipCheckinPricing(checkinFee ?? 0m, discountPct);
        scope.Context.TenantPriorityConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task GrantAsync(PriorityCreditWalletService wallet, decimal amount,
        string plan = "vip-member-annual", CreditExpiryPolicy expiry = CreditExpiryPolicy.NeverExpires)
        => await wallet.GrantPurchaseAsync(CustomerA, plan, amount, expiry, 365, PaymentA, T0);

    // ── AC-2.2.2: burn đúng fee tenant ───────────────────────────────

    [Fact(DisplayName = "PR6C3-T1: tenant fee 20k + khách có credit → burn đúng 20k")]
    public async Task Burn_TenantFeeApplied()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedConfigAsync(scope, 20_000m, null);
        await GrantAsync(wallet, 100_000m);

        var report = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));

        report.Outcome.Should().Be(BurnOutcome.Burned);
        report.FeeChargedVnd.Should().Be(20_000m);
        report.DiscountPercentApplied.Should().BeNull();
        (await wallet.GetMyWalletAsync(CustomerA)).BalanceVnd.Should().Be(80_000m);
    }

    [Fact(DisplayName = "PR6C3-T2: tenant fee 0/null → NoFee, ví không đổi")]
    public async Task NoFee_NoOp()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedConfigAsync(scope, 0m, null);
        await GrantAsync(wallet, 100_000m);

        var report = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));

        report.Outcome.Should().Be(BurnOutcome.NoFee);
        (await wallet.GetMyWalletAsync(CustomerA)).BalanceVnd.Should().Be(100_000m);
    }

    // ── AC-2.2.3: annual discount ────────────────────────────────────

    [Fact(DisplayName = "PR6C3-T3: annual passholder + tenant discount 15% → thu 85% giá gốc")]
    public async Task AnnualDiscount_Applied()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedConfigAsync(scope, 20_000m, 15);
        await GrantAsync(wallet, 1_900_000m);

        // Annual subscription active thuộc plan discount — seed membership+sub+plan.
        var plan = new PriorityPlanCatalog("vip-member-annual", "Annual", 365, 1_900_000m, true,
            expiryPolicy: CreditExpiryPolicy.NeverExpires, grantsAnnualDiscount: true);
        scope.Context.PriorityPlanCatalogs.Add(plan);
        var membership = PriorityMembership.Create(CustomerA, T0);
        scope.Context.PriorityMemberships.Add(membership);
        var sub = PrioritySubscription.CreatePending(membership.Id, CustomerA, SubscriptionPeriod.Annual,
            1_900_000m, planCode: "vip-member-annual", durationDays: 365, creditExpiryPolicy: CreditExpiryPolicy.NeverExpires);
        scope.Context.PrioritySubscriptions.Add(sub);
        await scope.Context.SaveChangesAsync();
        sub.Activate(T0);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        var report = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));

        report.Outcome.Should().Be(BurnOutcome.Burned);
        report.FeeChargedVnd.Should().Be(17_000m, "20k − 15% annual discount");
        report.DiscountPercentApplied.Should().Be(15);
        var entry = scope.Context.PriorityCreditLedgerEntries.IgnoreQueryFilters()
            .Single(e => e.Kind == CreditLedgerKind.Burn);
        entry.Note.Should().Contain("15%");
    }

    [Fact(DisplayName = "PR6C3-T4: KHÔNG phải annual holder → full price dù tenant có discount")]
    public async Task NoDiscountForNonAnnual()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedConfigAsync(scope, 20_000m, 15);
        await GrantAsync(wallet, 100_000m, plan: "vip-ticket-week", expiry: CreditExpiryPolicy.ExpiresWithDuration);

        var report = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));

        report.FeeChargedVnd.Should().Be(20_000m);
        report.DiscountPercentApplied.Should().BeNull();
    }

    // ── AC-2.2.5: partial — check-in không bị chặn ───────────────────

    [Fact(DisplayName = "PR6C3-T5: credit 5k < fee 20k → burn partial 5k, outcome vẫn Burned")]
    public async Task PartialBurn_NotBlocked()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedConfigAsync(scope, 20_000m, null);
        await GrantAsync(wallet, 5_000m);

        var report = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));

        report.Outcome.Should().Be(BurnOutcome.Burned);
        report.Partial.Should().BeTrue();
        report.FeeChargedVnd.Should().Be(5_000m);
    }

    [Fact(DisplayName = "PR6C3-T6: khách không có ví → NoCredit no-op")]
    public async Task NoWallet_NoOp()
    {
        var (scope, burn, _) = CreateSut();
        await SeedConfigAsync(scope, 20_000m, null);

        var report = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));

        report.Outcome.Should().Be(BurnOutcome.NoCredit);
    }

    // ── idempotency ──────────────────────────────────────────────────

    [Fact(DisplayName = "PR6C3-T7: cùng session xử lý 2 lần → lần 2 AlreadyProcessed, không trừ lại")]
    public async Task Replay_Idempotent()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedConfigAsync(scope, 20_000m, null);
        await GrantAsync(wallet, 100_000m);

        await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(1));
        var replay = await burn.ProcessCheckinAsync(TenantX, CustomerA, SessionA, T0.AddHours(2));

        replay.Outcome.Should().Be(BurnOutcome.AlreadyProcessed);
        (await wallet.GetMyWalletAsync(CustomerA)).BalanceVnd.Should().Be(80_000m);
    }

    [Fact(DisplayName = "PR6C3-T8: discount validation — ngoài 10–15% bị reject ở entity")]
    public void DiscountRange_Validated()
    {
        var cfg = TenantPriorityConfig.Create(
            new TenantId(TenantX), ServiceFeeMode.None, null, null, T0, 1, "test", null);
        var act = () => cfg.SetVipCheckinPricing(20_000m, 20);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
