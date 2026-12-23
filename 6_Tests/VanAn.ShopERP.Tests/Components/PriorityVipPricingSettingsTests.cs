using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Components.Pages.Settings;
using VanAn.ShopERP.Infrastructure;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR6C3 UI (SRS v2.2) — tenant owner thiết lập phí check-in VIP + discount annual trên
/// /settings/priority. Real SQLite + real TenantPriorityConfigService (không outbox) để
/// verify end-to-end: render → input → save → row persist đúng giá trị.
/// </summary>
public class PriorityVipPricingSettingsTests : ComponentTestBase
{
    private static readonly Guid TenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private (ShopERPDbContext Ctx, SqliteConnection Conn) RegisterServices()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<ShopERPDbContext>()
            .UseSqlite(connection)
            .Options;
        var context = new ShopERPDbContext(options);
        context.Database.EnsureCreated();
        // FK TenantPriorityConfigs → Tenants: tenant row phải tồn tại (production luôn có).
        context.Tenants.Add(Tenant.CreateHouseholdBusiness(
            new TenantId(TenantGuid), "Test Shop", HKDGroup.Group1));
        context.SaveChanges();
        context.ChangeTracker.Clear();

        Services.AddSingleton(context);
        Services.AddSingleton<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(
            sp => sp.GetRequiredService<ShopERPDbContext>());
        // Real service — validation/persist logic là thứ cần verify; outbox null (không test sync ở đây).
        Services.AddSingleton<ITenantPriorityConfigService>(
            new TenantPriorityConfigService(context));
        return (context, connection);
    }

    [Fact(DisplayName = "T-PR6C-UI1: trang render card phí check-in VIP với inputs fee + discount")]
    public void T1_Page_Renders_Vip_Pricing_Card()
    {
        var (ctx, conn) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<PrioritySettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='vip-checkin-pricing-card']"));
        cut.Find("[data-testid='vip-fee-input']").Should().NotBeNull();
        cut.Find("[data-testid='vip-discount-input']").Should().NotBeNull();
        cut.Find("[data-testid='btn-save-vip-pricing']").Should().NotBeNull();
    }

    [Fact(DisplayName = "T-PR6C-UI2: nhập fee 20k + discount 12% → save → config row persist đúng")]
    public void T2_Save_Persists_Vip_Pricing()
    {
        var (ctx, conn) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<PrioritySettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='vip-fee-input']"));

        cut.Find("[data-testid='vip-fee-input']").Change("20000");
        cut.Find("[data-testid='vip-discount-input']").Change("12");
        cut.Find("[data-testid='btn-save-vip-pricing']").Click();

        // Positive-data assert (T4): row phải persist — đây mới là behavior quan trọng.
        cut.WaitForAssertion(() =>
        {
            var row = ctx.TenantPriorityConfigs
                .FirstOrDefault(c => c.TenantId == new TenantId(TenantGuid));
            row.Should().NotBeNull("save phải tạo config row cho tenant chưa từng config");
        }, TimeSpan.FromSeconds(5));

        var saved = ctx.TenantPriorityConfigs
            .First(c => c.TenantId == new TenantId(TenantGuid));
        saved.VipCheckinFeeVnd.Should().Be(20_000m);
        saved.AnnualDiscountPercent.Should().Be(12);
    }

    [Fact(DisplayName = "T-PR6C-UI3: discount ngoài 10–15 → nút save disabled (validation client-side)")]
    public void T3_Invalid_Discount_Disables_Save()
    {
        var (ctx, conn) = RegisterServices();
        using var _ = conn;

        var cut = RenderComponent<PrioritySettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='vip-discount-input']"));

        cut.Find("[data-testid='vip-discount-input']").Change("25");

        var btn = cut.Find("[data-testid='btn-save-vip-pricing']");
        btn.HasAttribute("disabled").Should().BeTrue(
            "discount 25% vi phạm range 10–15 (SRS v2.2) — save phải bị disable");
    }
}
