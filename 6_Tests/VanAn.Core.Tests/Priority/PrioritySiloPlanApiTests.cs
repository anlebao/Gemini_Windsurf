using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Controllers;
using VanAn.Shared.Domain;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR7B TDD (SRS v2.3 §6): tenant silo plan CRUD (internal gateway controller) +
/// SetVipSiloAsync config service + sync payload shape.
/// </summary>
public class PrioritySiloPlanApiTests
{
    private static readonly Guid TenantX = Guid.Parse("22000000-0000-0000-0000-0000000000c2");
    private static readonly DateTime T0 = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    private static async Task SeedTenantAsync(TestContextScope scope)
    {
        scope.TenantProvider!.SetTenant(TenantX);
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(TenantX)))
        {
            scope.Context.Tenants.Add(Tenant.CreateCompany(new TenantId(TenantX), $"Tenant {TenantX:N}"));
            await scope.Context.SaveChangesAsync();
            scope.Context.ChangeTracker.Clear();
        }
    }

    private static async Task SeedSiloConfigAsync(TestContextScope scope, bool enabled)
    {
        await SeedTenantAsync(scope);
        var cfg = TenantPriorityConfig.Create(
            new TenantId(TenantX), ServiceFeeMode.None, null, null, T0.AddDays(-1), 1, "test", null);
        cfg.SetVipSilo(enabled, 70m);
        scope.Context.TenantPriorityConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static InternalPriorityPlansController CreateController(TestContextScope scope)
        => new(scope.Context, new PrioritySalesModeResolver(scope.Context),
               NullLogger<InternalPriorityPlansController>.Instance);

    private static InternalPriorityPlansController.UpsertSiloPlanRequest Req(
        string code, int days = 7, decimal price = 60_000m)
        => new(code, "VIP Test", days, price);

    // ── InternalPriorityPlansController ──────────────────────────

    [Fact(DisplayName = "PR7B-1: tenant silo-on → POST tạo plan 200 + TenantId stamped")]
    public async Task Create_SiloEnabled_Ok()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedSiloConfigAsync(scope, enabled: true);
        var sut = CreateController(scope);

        var result = await sut.CreatePlan(TenantX, Req("cafex-vip-week"), CancellationToken.None);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = ok.Value.Should().BeOfType<InternalPriorityPlansController.SiloPlanDto>().Subject;
        dto.Code.Should().Be("cafex-vip-week");
        dto.TenantId.Should().Be(TenantX);
        var inDb = await scope.Context.PriorityPlanCatalogs.IgnoreQueryFilters()
            .SingleAsync(p => p.Code == "cafex-vip-week");
        inDb.TenantId.Should().Be(new TenantId(TenantX));
    }

    [Fact(DisplayName = "PR7B-2: tenant silo-off → POST → 403 silo_not_enabled")]
    public async Task Create_SiloDisabled_Forbidden()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedSiloConfigAsync(scope, enabled: false);
        var sut = CreateController(scope);

        var result = await sut.CreatePlan(TenantX, Req("cafex-nope"), CancellationToken.None);

        result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(403);
    }

    [Fact(DisplayName = "PR7B-3: giá/duration quá cap → 400; code trùng → 409")]
    public async Task Create_Validation()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedSiloConfigAsync(scope, enabled: true);
        var sut = CreateController(scope);

        (await sut.CreatePlan(TenantX, Req("a", price: PriorityPlanCatalog.SiloMaxPriceVnd + 1), CancellationToken.None))
            .Should().BeOfType<BadRequestObjectResult>();
        (await sut.CreatePlan(TenantX, Req("b", days: PriorityPlanCatalog.SiloMaxDurationDays + 1), CancellationToken.None))
            .Should().BeOfType<BadRequestObjectResult>();

        await sut.CreatePlan(TenantX, Req("dup"), CancellationToken.None);
        (await sut.CreatePlan(TenantX, Req("dup"), CancellationToken.None))
            .Should().BeOfType<ConflictObjectResult>();
    }

    [Fact(DisplayName = "PR7B-4: update + deactivate trong scope tenant; plan tenant khác → 404")]
    public async Task Update_Deactivate_TenantScoped()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedSiloConfigAsync(scope, enabled: true);
        var sut = CreateController(scope);

        await sut.CreatePlan(TenantX, Req("week"), CancellationToken.None);

        var upd = await sut.UpdatePlan(TenantX, "week", Req(null!, days: 14, price: 80_000m), CancellationToken.None);
        upd.Should().BeOfType<OkObjectResult>();

        // Quá cap ở update → 400
        (await sut.UpdatePlan(TenantX, "week", Req(null!, price: PriorityPlanCatalog.SiloMaxPriceVnd + 1), CancellationToken.None))
            .Should().BeOfType<BadRequestObjectResult>();

        // Tenant khác không đụng được
        var otherTenant = Guid.NewGuid();
        (await sut.DeactivatePlan(otherTenant, "week", CancellationToken.None))
            .Should().BeOfType<NotFoundObjectResult>();

        var deact = await sut.DeactivatePlan(TenantX, "week", CancellationToken.None);
        deact.Should().BeOfType<OkObjectResult>();
        (await scope.Context.PriorityPlanCatalogs.IgnoreQueryFilters()
            .SingleAsync(p => p.Code == "week")).IsActive.Should().BeFalse();
    }

    // ── SetVipSiloAsync service ──────────────────────────────────

    [Fact(DisplayName = "PR7B-5: SetVipSiloAsync tenant chưa có config → tạo v1 + flag; outbox payload chứa vipSilo + snapshot fields")]
    public async Task SetVipSilo_CreatesAndPublishes()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope);
        var outbox = new Mock<IOutboxRepository>();
        var sut = new TenantPriorityConfigService(scope.Context,
            NullLogger<TenantPriorityConfigService>.Instance, outbox.Object);

        var row = await sut.SetVipSiloAsync(new TenantId(TenantX), true, 70m, null);

        row.VipSiloEnabled.Should().BeTrue();
        row.VipSiloSettlementPercent.Should().Be(70m);
        row.Version.Should().Be(1);

        outbox.Verify(o => o.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventData.Contains("\"vipSilo\"")
                && e.EventData.Contains("vipSiloEnabled")
                && e.EventData.Contains("vipSiloSettlementPercent")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "PR7B-6: SetVipSiloAsync trên config có sẵn → in-place, giữ version; percent >100 → throw")]
    public async Task SetVipSilo_InPlace()
    {
        var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope);
        var cfg = TenantPriorityConfig.Create(
            new TenantId(TenantX), ServiceFeeMode.None, null, null, T0.AddDays(-1), 3, "t", null);
        scope.Context.TenantPriorityConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();

        var sut = new TenantPriorityConfigService(scope.Context, NullLogger<TenantPriorityConfigService>.Instance);
        var row = await sut.SetVipSiloAsync(new TenantId(TenantX), false, null, null);

        row.Version.Should().Be(3);
        row.VipSiloEnabled.Should().BeFalse();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => sut.SetVipSiloAsync(new TenantId(TenantX), true, 150m, null));
    }
}
