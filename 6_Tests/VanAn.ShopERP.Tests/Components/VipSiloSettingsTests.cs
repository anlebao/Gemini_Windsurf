using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Components.Pages.Settings;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services.Priority;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR7F TDD (SRS v2.3 §7 + task card §1): owner page /settings/vip-silo —
/// toggle SetVipSilo persist versioned config, plan CRUD qua gateway client mock,
/// silo_not_enabled → banner hướng dẫn, validate cap giá/duration, report read-only.
/// </summary>
public class VipSiloSettingsTests : ComponentTestBase
{
    private static readonly Guid TenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private (ShopERPDbContext Ctx, SqliteConnection Conn, Mock<IPriorityPlansGatewayClient> Plans) RegisterServices(
        IReadOnlyList<SiloPlanInfo>? plans = null,
        SiloPlanResult? createResult = null,
        SiloReportInfo? report = null)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<ShopERPDbContext>()
            .UseSqlite(connection)
            .Options;
        var context = new ShopERPDbContext(options);
        context.Database.EnsureCreated();
        context.Tenants.Add(Tenant.CreateHouseholdBusiness(
            new TenantId(TenantGuid), "Cafe X", HKDGroup.Group1));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        Services.AddSingleton(context);
        Services.AddSingleton<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(
            sp => sp.GetRequiredService<ShopERPDbContext>());
        Services.AddSingleton<ITenantPriorityConfigService>(
            new TenantPriorityConfigService(context));

        var plansMock = new Mock<IPriorityPlansGatewayClient>();
        plansMock.Setup(p => p.ListPlansAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(plans ?? []);
        plansMock.Setup(p => p.CreatePlanAsync(It.IsAny<Guid>(), It.IsAny<SiloPlanUpsert>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(createResult ?? new SiloPlanResult(true, null, null));
        plansMock.Setup(p => p.DeactivatePlanAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SiloPlanResult(true, null, null));
        plansMock.Setup(p => p.GetReportAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report ?? new SiloReportInfo(0m, 0m, 0));
        Services.AddSingleton(plansMock.Object);

        return (context, connection, plansMock);
    }

    // ── Toggle / config ─────────────────────────────────────────────

    [Fact(DisplayName = "PR7F-1: trang render toggle silo + settlement % + section plans")]
    public void T1_Page_Renders()
    {
        var (_, conn, _) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<VipSiloSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='vip-silo-page']"));
        cut.Find("[data-testid='silo-enabled-toggle']").Should().NotBeNull();
        cut.Find("[data-testid='silo-settle-input']").Should().NotBeNull();
        cut.Find("[data-testid='silo-plans-card']").Should().NotBeNull();
        cut.Find("[data-testid='silo-report-card']").Should().NotBeNull();
    }

    [Fact(DisplayName = "PR7F-2: bật toggle + settle 70 → save → config persist VipSiloEnabled=true")]
    public void T2_EnableSilo_Persists()
    {
        var (ctx, conn, _) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<VipSiloSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='silo-enabled-toggle']"));

        cut.Find("[data-testid='silo-enabled-toggle']").Change(true);
        cut.Find("[data-testid='silo-settle-input']").Change("70");
        cut.Find("[data-testid='btn-save-silo-config']").Click();

        cut.WaitForAssertion(() =>
        {
            var row = ctx.TenantPriorityConfigs
                .FirstOrDefault(c => c.TenantId == new TenantId(TenantGuid));
            row.Should().NotBeNull("save phải tạo config row");
            row!.VipSiloEnabled.Should().BeTrue();
        }, TimeSpan.FromSeconds(5));
        var saved = ctx.TenantPriorityConfigs
            .First(c => c.TenantId == new TenantId(TenantGuid));
        saved.VipSiloSettlementPercent.Should().Be(70m);
    }

    // ── Plan CRUD ───────────────────────────────────────────────────

    [Fact(DisplayName = "PR7F-3: list render silo plan items từ gateway client")]
    public void T3_Plans_List_Renders()
    {
        var (_, conn, _) = RegisterServices(plans:
        [
            new SiloPlanInfo(Guid.NewGuid(), "cafex-vip-tuan", "VIP tuần Cafe X", 7, 60_000m,
                false, true, CreditExpiryPolicy.ExpiresWithDuration, false, 0, null, TenantGuid)
        ]);

        var cut = RenderComponent<VipSiloSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='silo-plan-cafex-vip-tuan']"));
        cut.Find("[data-testid='silo-plan-cafex-vip-tuan']").TextContent.Should().Contain("VIP tuần Cafe X");
    }

    [Fact(DisplayName = "PR7F-4: tạo plan → gateway client nhận đúng payload")]
    public async Task T4_CreatePlan_CallsGateway()
    {
        var (_, conn, plans) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<VipSiloSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='plan-code-input']"));

        cut.Find("[data-testid='plan-code-input']").Change("cafex-vip-30d");
        cut.Find("[data-testid='plan-name-input']").Change("VIP 30 ngày");
        cut.Find("[data-testid='plan-price-input']").Change("150000");
        cut.Find("[data-testid='plan-duration-input']").Change("30");
        cut.Find("[data-testid='btn-create-plan']").Click();

        cut.WaitForAssertion(() =>
            plans.Verify(p => p.CreatePlanAsync(TenantGuid,
                It.Is<SiloPlanUpsert>(u => u.Code == "cafex-vip-30d" && u.PriceVnd == 150_000m && u.DurationDays == 30),
                It.IsAny<CancellationToken>()), Times.Once));
    }

    [Fact(DisplayName = "PR7F-5: giá > 500k cap → nút tạo disabled (client validation)")]
    public void T5_PriceCap_DisablesCreate()
    {
        var (_, conn, _) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<VipSiloSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='plan-price-input']"));

        cut.Find("[data-testid='plan-code-input']").Change("x");
        cut.Find("[data-testid='plan-name-input']").Change("x");
        cut.Find("[data-testid='plan-price-input']").Change("600000");
        cut.Find("[data-testid='plan-duration-input']").Change("30");

        var btn = cut.Find("[data-testid='btn-create-plan']");
        btn.HasAttribute("disabled").Should().BeTrue("giá vượt cap 500k phải chặn client-side");
    }

    [Fact(DisplayName = "PR7F-6: server trả silo_not_enabled → banner hướng dẫn bật cấu hình")]
    public void T6_SiloNotEnabled_Banner()
    {
        var (_, conn, _) = RegisterServices(
            createResult: new SiloPlanResult(false, "silo_not_enabled", null));

        var cut = RenderComponent<VipSiloSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='plan-code-input']"));

        cut.Find("[data-testid='plan-code-input']").Change("x");
        cut.Find("[data-testid='plan-name-input']").Change("x");
        cut.Find("[data-testid='plan-price-input']").Change("60000");
        cut.Find("[data-testid='plan-duration-input']").Change("30");
        cut.Find("[data-testid='btn-create-plan']").Click();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='silo-not-enabled-banner']").TextContent
                .Should().Contain("Bật bán gói riêng"));
    }

    // ── Report ──────────────────────────────────────────────────────

    [Fact(DisplayName = "PR7F-7: report hiện soldVnd + burnedVnd từ client")]
    public void T7_Report_Renders()
    {
        var (_, conn, _) = RegisterServices(
            report: new SiloReportInfo(240_000m, 30_000m, 2));

        var cut = RenderComponent<VipSiloSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='silo-report-sold']"));
        cut.Find("[data-testid='silo-report-sold']").TextContent.Should().Contain("240");
        cut.Find("[data-testid='silo-report-burned']").TextContent.Should().Contain("30");
    }

    // ── Contract (F18): SiloPlanInfo deserialize enum string ────────

    [Fact(DisplayName = "PR7F-8: contract — SiloPlanInfo JSON string-enum deserialize đúng")]
    public void T8_Contract_SiloPlanInfo_Json()
    {
        var json = $$"""
            {"id":"{{Guid.NewGuid()}}","code":"cafex-vip-tuan","nameVi":"VIP tuần",
             "durationDays":7,"priceVnd":60000,"autoRenew":false,"isActive":true,
             "expiryPolicy":"ExpiresWithDuration","grantsAnnualDiscount":false,
             "sortOrder":0,"mechanism":null,"tenantId":"{{TenantGuid}}"}
            """;
        var opts = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };

        var plan = System.Text.Json.JsonSerializer.Deserialize<SiloPlanInfo>(json, opts);

        plan.Should().NotBeNull();
        plan!.ExpiryPolicy.Should().Be(CreditExpiryPolicy.ExpiresWithDuration);
        plan.TenantId.Should().Be(TenantGuid);
    }
}
