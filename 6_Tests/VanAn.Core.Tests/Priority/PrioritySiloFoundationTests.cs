using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR7A TDD (SRS v2.3): domain foundation cho VIP Silo mode —
/// PrioritySalesModeResolver resolution, silo plan caps, TenantPriorityConfig.SetVipSilo,
/// lot/subscription scope stamps.
/// </summary>
public class PrioritySiloFoundationTests
{
    private static readonly Guid TenantX = Guid.Parse("20000000-0000-0000-0000-0000000000c2");
    private static readonly Guid TenantY = Guid.Parse("20000000-0000-0000-0000-0000000000c3");
    private static readonly DateTime T0 = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    private static async Task SeedTenantAsync(TestContextScope scope, Guid tenantId)
    {
        scope.TenantProvider!.SetTenant(tenantId);
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(tenantId)))
        {
            scope.Context.Tenants.Add(Tenant.CreateCompany(new TenantId(tenantId), $"Tenant {tenantId:N}"));
            await scope.Context.SaveChangesAsync();
            scope.Context.ChangeTracker.Clear();
        }
    }

    private static async Task SeedConfigAsync(TestContextScope scope, Guid tenantId, int version, bool siloEnabled)
    {
        await SeedTenantAsync(scope, tenantId);
        var cfg = TenantPriorityConfig.Create(
            new TenantId(tenantId), ServiceFeeMode.None, null, null, T0.AddDays(-1), version, "test", null);
        cfg.SetVipSilo(siloEnabled, null);
        scope.Context.TenantPriorityConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    // ── Resolver ──────────────────────────────────────────────────

    [Fact(DisplayName = "PR7A-1: tenant không có config → Platform (default-safe)")]
    public async Task Resolver_NoConfig_Platform()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var sut = new PrioritySalesModeResolver(scope.Context);

        var mode = await sut.GetEffectiveModeAsync(TenantX);

        mode.Should().Be(PrioritySalesMode.Platform);
    }

    [Fact(DisplayName = "PR7A-2: tenant VipSiloEnabled=true → Silo")]
    public async Task Resolver_Enabled_Silo()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedConfigAsync(scope, TenantX, 1, siloEnabled: true);
        var sut = new PrioritySalesModeResolver(scope.Context);

        var mode = await sut.GetEffectiveModeAsync(TenantX);

        mode.Should().Be(PrioritySalesMode.Silo);
    }

    [Fact(DisplayName = "PR7A-3: config có nhưng flag off → Platform")]
    public async Task Resolver_Disabled_Platform()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedConfigAsync(scope, TenantX, 1, siloEnabled: false);
        var sut = new PrioritySalesModeResolver(scope.Context);

        var mode = await sut.GetEffectiveModeAsync(TenantX);

        mode.Should().Be(PrioritySalesMode.Platform);
    }

    [Fact(DisplayName = "PR7A-4: version mới nhất effective wins — tenant khác không ảnh hưởng")]
    public async Task Resolver_PerTenantIsolation()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedConfigAsync(scope, TenantX, 1, siloEnabled: true);
        await SeedConfigAsync(scope, TenantY, 1, siloEnabled: false);
        var sut = new PrioritySalesModeResolver(scope.Context);

        (await sut.GetEffectiveModeAsync(TenantX)).Should().Be(PrioritySalesMode.Silo);
        (await sut.GetEffectiveModeAsync(TenantY)).Should().Be(PrioritySalesMode.Platform);
    }

    // ── TenantPriorityConfig.SetVipSilo ───────────────────────────

    [Fact(DisplayName = "PR7A-5: SetVipSilo set flag + percent; percent ngoài [0,100] → throw")]
    public void SetVipSilo_Validation()
    {
        var cfg = TenantPriorityConfig.Create(
            new TenantId(TenantX), ServiceFeeMode.None, null, null, T0, 1, "t", null);

        cfg.SetVipSilo(true, 70m);
        cfg.VipSiloEnabled.Should().BeTrue();
        cfg.VipSiloSettlementPercent.Should().Be(70m);

        cfg.SetVipSilo(false, null);
        cfg.VipSiloEnabled.Should().BeFalse();
        cfg.VipSiloSettlementPercent.Should().BeNull();

        var act = () => cfg.SetVipSilo(true, 101m);
        act.Should().Throw<ArgumentOutOfRangeException>();
        var act2 = () => cfg.SetVipSilo(true, -1m);
        act2.Should().Throw<ArgumentOutOfRangeException>();
    }

    // ── PriorityPlanCatalog silo ──────────────────────────────────

    [Fact(DisplayName = "PR7A-6: CreateSiloPlan trong cap → TenantId stamped; quá cap → throw")]
    public void SiloPlan_Caps()
    {
        var plan = PriorityPlanCatalog.CreateSiloPlan(
            new TenantId(TenantX), "cafex-vip-week", "VIP Tuần Cafe X", 7, 60_000m);

        plan.TenantId.Should().Be(new TenantId(TenantX));
        plan.Code.Should().Be("cafex-vip-week");
        plan.IsActive.Should().BeTrue();

        var tooPricey = () => PriorityPlanCatalog.CreateSiloPlan(
            new TenantId(TenantX), "cafex-vip-max", "Max", 7, PriorityPlanCatalog.SiloMaxPriceVnd + 1m);
        tooPricey.Should().Throw<ArgumentOutOfRangeException>();

        var tooLong = () => PriorityPlanCatalog.CreateSiloPlan(
            new TenantId(TenantX), "cafex-vip-year", "Year", PriorityPlanCatalog.SiloMaxDurationDays + 1, 100_000m);
        tooLong.Should().Throw<ArgumentOutOfRangeException>();

        var emptyTenant = () => PriorityPlanCatalog.CreateSiloPlan(
            TenantId.Empty, "bad", "Bad", 7, 10_000m);
        emptyTenant.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "PR7A-7: platform ctor giữ nguyên TenantId.Empty (regression)")]
    public void PlatformPlan_Unchanged()
    {
        var plan = new PriorityPlanCatalog("vip-week", "Vé tuần", 7, 50_000m, autoRenew: false);
        plan.TenantId.Should().Be(TenantId.Empty);
    }

    // ── Stamps ────────────────────────────────────────────────────

    [Fact(DisplayName = "PR7A-8: lot Create với attributedTenantId → stamp; default null = platform")]
    public void Lot_AttributionStamp()
    {
        var platform = PriorityCreditLot.Create(Guid.NewGuid(), "vip-week", 50_000m, T0, null);
        platform.AttributedTenantId.Should().BeNull();

        var silo = PriorityCreditLot.Create(Guid.NewGuid(), "cafex-vip-week", 60_000m, T0, null, TenantX);
        silo.AttributedTenantId.Should().Be(TenantX);
    }

    [Fact(DisplayName = "PR7A-9: CreatePending với scopedTenantId → stamp; default null = platform")]
    public void Sub_ScopeStamp()
    {
        var platform = PrioritySubscription.CreatePending(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionPeriod.Monthly, 100_000m);
        platform.ScopedTenantId.Should().BeNull();

        var silo = PrioritySubscription.CreatePending(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionPeriod.Ticket, 60_000m, scopedTenantId: TenantX);
        silo.ScopedTenantId.Should().Be(TenantX);
    }
}
