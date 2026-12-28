using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR7D TDD (SRS v2.3 §5.2 + task card §4 matrix): burn ordering 2-tầng — silo lot
/// của tenant check-in trước → platform lots; lot tenant khác không eligible.
/// Check-in eligibility theo sub scope (staff path + annual discount).
/// </summary>
public class PrioritySiloBurnTests
{
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000e1");
    private static readonly Guid TenantA = Guid.Parse("22000000-0000-0000-0000-0000000000e2");
    private static readonly Guid TenantB = Guid.Parse("22000000-0000-0000-0000-0000000000e3");
    private static readonly Guid Staff1 = Guid.Parse("50000000-0000-0000-0000-0000000000e4");
    private static readonly DateTime T0 = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    private const string Phone = "0909999888";

    private static (TestContextScope Scope, PriorityCheckinBurnService Burn, PriorityCreditWalletService Wallet) CreateSut()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        var burn = new PriorityCheckinBurnService(scope.Context, wallet, NullLogger<PriorityCheckinBurnService>.Instance);
        return (scope, burn, wallet);
    }

    private static async Task SeedTenantConfigAsync(TestContextScope scope, Guid tenantId, decimal fee)
    {
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(tenantId)))
        {
            scope.Context.Tenants.Add(Tenant.CreateCompany(new TenantId(tenantId), $"Tenant {tenantId:N}"));
        }
        var cfg = TenantPriorityConfig.Create(
            new TenantId(tenantId), ServiceFeeMode.None, null, null, T0.AddDays(-1), 1, "test", null);
        cfg.SetVipCheckinPricing(fee, null);
        scope.Context.TenantPriorityConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static Task GrantAsync(PriorityCreditWalletService wallet, decimal amount,
        string plan, Guid? attributedTenantId)
        => wallet.GrantPurchaseAsync(CustomerA, plan, amount,
            CreditExpiryPolicy.ExpiresWithDuration, 30, Guid.NewGuid(), T0,
            attributedTenantId: attributedTenantId);

    private static async Task<Dictionary<Guid, decimal>> LotBalancesAsync(TestContextScope scope)
        => (await scope.Context.PriorityCreditLots.IgnoreQueryFilters().ToListAsync())
            .GroupBy(l => l.AttributedTenantId ?? Guid.Empty)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.RemainingVnd));

    // ── T1: silo lot của quán burn trước, platform nguyên ──────────

    [Fact(DisplayName = "PR7D-T1: silo lot A 10k + platform 50k, fee 10k tại A → chỉ lot A bị trừ")]
    public async Task Burn_SiloLotFirst()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantA, 10_000m);
        await GrantAsync(wallet, 10_000m, "cafea-vip", TenantA);
        await GrantAsync(wallet, 50_000m, "vip-week", null);

        var report = await burn.ProcessCheckinAsync(TenantA, CustomerA, Guid.NewGuid(), T0);

        report.Outcome.Should().Be(BurnOutcome.Burned);
        var bal = await LotBalancesAsync(scope);
        bal[TenantA].Should().Be(0m);
        bal[Guid.Empty].Should().Be(50_000m);
    }

    // ── T2: silo thiếu → FEFO qua ranh giới nhóm sang platform ─────

    [Fact(DisplayName = "PR7D-T2: silo lot A 5k + platform 50k, fee 10k tại A → 5k silo + 5k platform")]
    public async Task Burn_SiloThenPlatform()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantA, 10_000m);
        await GrantAsync(wallet, 5_000m, "cafea-vip", TenantA);
        await GrantAsync(wallet, 50_000m, "vip-week", null);

        var report = await burn.ProcessCheckinAsync(TenantA, CustomerA, Guid.NewGuid(), T0);

        report.Outcome.Should().Be(BurnOutcome.Burned);
        report.Partial.Should().BeFalse();
        var bal = await LotBalancesAsync(scope);
        bal[TenantA].Should().Be(0m);
        bal[Guid.Empty].Should().Be(45_000m);
    }

    // ── T3: lot tenant khác không eligible ─────────────────────────

    [Fact(DisplayName = "PR7D-T3: silo A + silo B, check-in A → chỉ A bị trừ, B nguyên")]
    public async Task Burn_OtherTenantLotUntouched()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantA, 10_000m);
        await GrantAsync(wallet, 10_000m, "cafea-vip", TenantA);
        await GrantAsync(wallet, 40_000m, "cafeb-vip", TenantB);
        await GrantAsync(wallet, 50_000m, "vip-week", null);

        await burn.ProcessCheckinAsync(TenantA, CustomerA, Guid.NewGuid(), T0);

        var bal = await LotBalancesAsync(scope);
        bal[TenantA].Should().Be(0m);
        bal[TenantB].Should().Be(40_000m);
        bal[Guid.Empty].Should().Be(50_000m);
    }

    // ── T4: chỉ silo lot A, check-in B → NoCredit ──────────────────

    [Fact(DisplayName = "PR7D-T4: chỉ silo lot A, check-in tenant B → NoCredit, lot nguyên")]
    public async Task Burn_OnlyForeignSilo_NoCredit()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantB, 10_000m);
        await GrantAsync(wallet, 10_000m, "cafea-vip", TenantA);

        var report = await burn.ProcessCheckinAsync(TenantB, CustomerA, Guid.NewGuid(), T0);

        report.Outcome.Should().Be(BurnOutcome.NoCredit);
        var bal = await LotBalancesAsync(scope);
        bal[TenantA].Should().Be(10_000m);
    }

    // ── T5: eligibility theo sub scope (staff check-in path) ───────

    private sealed class StaffFixture
    {
        public TestContextScope Scope;
        public PriorityStaffCheckinService Svc;
        public Guid CustomerId;

        public StaffFixture(Guid? scopedTenantId)
        {
            Scope = VanAnDbContextTestFactory.Create();
            var customer = new Customer(new TenantId(Guid.Empty), "Khách Test", Phone, null);
            Scope.Context.Customers.Add(customer);
            var m = PriorityMembership.Create(customer.Id, T0.AddDays(-1));
            m.SetLevel(PriorityMembershipLevel.Premium, T0.AddDays(-1));
            m.SetStatus(PriorityMembershipStatus.Active, T0.AddDays(-1));
            Scope.Context.PriorityMemberships.Add(m);
            var sub = PrioritySubscription.CreatePending(m.Id, customer.Id, SubscriptionPeriod.Ticket,
                60_000m, planCode: "silo-plan", durationDays: 30, autoRenew: false, scopedTenantId: scopedTenantId);
            sub.Activate(T0.AddDays(-1));
            Scope.Context.PrioritySubscriptions.Add(sub);
            Scope.Context.SaveChanges();
            CustomerId = customer.Id;

            var sessions = new Mock<IPrioritySessionGatewayService>();
            sessions.Setup(s => s.EvaluateEligibilityAsync(It.IsAny<Guid>(), CustomerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(PriorityEligibility.Allowed);
            sessions.Setup(s => s.ForwardCheckInAsync(It.IsAny<Guid>(), It.IsAny<InternalCheckInForward>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    var resp = new HttpResponseMessage(System.Net.HttpStatusCode.Created);
                    resp.Content = new StringContent(
                        $"{{\"sessionId\":\"{Guid.NewGuid()}\",\"existing\":false}}", null, "application/json");
                    return resp;
                });
            var gate = new Mock<IPriorityMechanismGate>();
            gate.Setup(g => g.IsActiveAsync(PriorityMechanism.CheckinStaffInitiated, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            Svc = new PriorityStaffCheckinService(Scope.Context, sessions.Object, gate.Object, new StaffCheckinRateLimiter());
        }
    }

    [Fact(DisplayName = "PR7D-T5: silo sub tenant A → check-in A eligible; check-in B → not_vip")]
    public async Task StaffCheckin_SubScope()
    {
        var atA = new StaffFixture(TenantA);
        var okA = await atA.Svc.CheckInAsync(TenantA, Staff1, Phone, T0);
        okA.Success.Should().BeTrue($"expected eligible at tenant A, got {okA.Error}");

        var atB = new StaffFixture(TenantA);
        var ngB = await atB.Svc.CheckInAsync(TenantB, Staff1, Phone, T0);
        ngB.Success.Should().BeFalse();
        ngB.Error.Should().Be("not_vip");
    }

    // ── T6: tenant tắt VipSilo sau khi bán → silo lot vẫn burn ─────

    [Fact(DisplayName = "PR7D-T6: VipSiloEnabled tắt sau khi bán → check-in vẫn burn silo lot")]
    public async Task Burn_AfterSiloDisabled()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantA, 10_000m);
        // Tenant đã từng bật silo bán gói rồi tắt — flag không ảnh hưởng burn path.
        var cfg = await scope.Context.TenantPriorityConfigs.IgnoreQueryFilters()
            .FirstAsync(c => c.TenantId == new TenantId(TenantA));
        cfg.SetVipSilo(false, null);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        await GrantAsync(wallet, 10_000m, "cafea-vip", TenantA);

        var report = await burn.ProcessCheckinAsync(TenantA, CustomerA, Guid.NewGuid(), T0);

        report.Outcome.Should().Be(BurnOutcome.Burned);
        var bal = await LotBalancesAsync(scope);
        bal[TenantA].Should().Be(0m);
    }

    // ── T7: regression — chỉ platform lots → giữ nguyên ────────────

    [Fact(DisplayName = "PR7D-T7: platform lots only → FEFO y hệt trước (regression)")]
    public async Task Burn_PlatformOnly_Regression()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantA, 10_000m);
        await GrantAsync(wallet, 5_000m, "vip-week", null);
        await GrantAsync(wallet, 50_000m, "vip-week2", null);

        var report = await burn.ProcessCheckinAsync(TenantA, CustomerA, Guid.NewGuid(), T0);

        report.Outcome.Should().Be(BurnOutcome.Burned);
        var bal = await LotBalancesAsync(scope);
        bal[Guid.Empty].Should().Be(45_000m);
    }

    // ── T8: annual discount chỉ áp trong scope tenant ──────────────

    [Fact(DisplayName = "PR7D-T8: silo annual plan discount → áp ở tenant A, không áp ở tenant B")]
    public async Task AnnualDiscount_Scoped()
    {
        var (scope, burn, wallet) = CreateSut();
        await SeedTenantConfigAsync(scope, TenantA, 10_000m);
        await SeedTenantConfigAsync(scope, TenantB, 10_000m);
        // Discount config cho cả 2 tenant.
        foreach (var tid in new[] { TenantA, TenantB })
        {
            var cfg = await scope.Context.TenantPriorityConfigs.IgnoreQueryFilters()
                .FirstAsync(c => c.TenantId == new TenantId(tid));
            cfg.SetVipCheckinPricing(10_000m, 15);
        }
        // Plan annual discount của tenant A + sub scoped A.
        scope.Context.PriorityPlanCatalogs.Add(PriorityPlanCatalog.CreateSiloPlan(
            new TenantId(TenantA), "cafea-annual", "CafeA annual", 90, 400_000m,
            grantsAnnualDiscount: true));
        var membership = PriorityMembership.Create(CustomerA, T0.AddDays(-1));
        membership.SetLevel(PriorityMembershipLevel.Premium, T0.AddDays(-1));
        membership.SetStatus(PriorityMembershipStatus.Active, T0.AddDays(-1));
        scope.Context.PriorityMemberships.Add(membership);
        var sub = PrioritySubscription.CreatePending(membership.Id, CustomerA, SubscriptionPeriod.Ticket,
            400_000m, planCode: "cafea-annual", durationDays: 90, scopedTenantId: TenantA);
        sub.Activate(T0.AddDays(-1));
        scope.Context.PrioritySubscriptions.Add(sub);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        await GrantAsync(wallet, 100_000m, "cafea-vip", TenantA);
        await GrantAsync(wallet, 100_000m, "vip-week", null);

        var atA = await burn.ProcessCheckinAsync(TenantA, CustomerA, Guid.NewGuid(), T0);
        atA.DiscountPercentApplied.Should().Be(15);
        atA.FeeChargedVnd.Should().Be(8_500m);

        var atB = await burn.ProcessCheckinAsync(TenantB, CustomerA, Guid.NewGuid(), T0);
        atB.DiscountPercentApplied.Should().BeNull();
        atB.FeeChargedVnd.Should().Be(10_000m);
    }
}
