using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Components.Pages.POS;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Combo;

/// <summary>
/// BREAKFAST COMBO BC2 (task_bc2 §5.2): bUnit cho /pos/combo-redeem.
/// T27: nút [Giao 1 suất] disable khi processing + số dư mới sau redeem.
/// T28: fallback nhập tay + tìm SĐT; đổi khách → reset; nút Hoàn chỉ sau redeem.
/// </summary>
public class ComboRedeemTests : ComponentTestBase
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private Mock<IComboService> RegisterComboService()
    {
        var mock = new Mock<IComboService>();
        Services.AddSingleton(mock.Object);
        return mock;
    }

    private static ComboCustomerInfo MakeInfo(string code, int units = 5,
        string customerName = "Nguyen Van A", string phone = "0901234567")
    {
        var template = new ComboTemplate(new TenantId(TenantA), "Combo sáng", Guid.NewGuid(),
            units, 100_000m);
        var combo = new CustomerCombo(new TenantId(TenantA), Guid.NewGuid(), template,
            Guid.NewGuid(), "Bánh mì pate", code);
        combo.Activate(); // Pending → Active
        return new ComboCustomerInfo(combo, customerName, phone);
    }

    private static void Lookup(IRenderedComponent<ComboRedeem> cut, string query)
    {
        cut.Find("[data-testid='combo-manual-input']").Input(query);
        cut.Find("[data-testid='combo-manual-lookup']").Click();
    }

    [Fact(DisplayName = "T27: [Giao 1 suất] disable khi processing; sau redeem hiển thị số dư mới")]
    public async Task T27_Serve_Disabled_While_Processing_Then_Shows_New_Balance()
    {
        var svc = RegisterComboService();
        var info = MakeInfo("abc123", units: 5);
        svc.Setup(s => s.SearchCombosAsync("abc123", It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ComboCustomerInfo> { info });

        var tcs = new TaskCompletionSource<ComboRedeemResult>();
        svc.Setup(s => s.RedeemAsync("abc123", 1, It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(tcs.Task);

        var cut = RenderComponent<ComboRedeem>();
        Lookup(cut, "abc123");

        // Card hiển thị khách + số dư 5
        cut.WaitForAssertion(() => cut.Find("[data-testid='combo-card']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='combo-customer-name']").TextContent.Should().Contain("Nguyen Van A");
        cut.Find("[data-testid='combo-balance']").TextContent.Trim().Should().Contain("5");

        // Click Giao → nút disable trong lúc chờ service
        var serveBtn = cut.Find("[data-testid='combo-serve']");
        serveBtn.Click();
        cut.WaitForAssertion(
            () => cut.Find("[data-testid='combo-serve']").HasAttribute("disabled").Should().BeTrue(),
            TimeSpan.FromSeconds(5));

        // Service trả về còn 4 → số dư mới hiển thị + nút enable lại
        tcs.SetResult(new ComboRedeemResult(Guid.NewGuid(), Guid.NewGuid(), 4));
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='combo-balance']").TextContent.Trim().Should().Contain("4");
            cut.Find("[data-testid='combo-serve']").HasAttribute("disabled").Should().BeFalse();
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T28: nhập tay + tìm SĐT; đổi khách → reset; nút Hoàn chỉ hiện sau redeem")]
    public async Task T28_Manual_Search_Reset_And_Reverse_Only_After_Redeem()
    {
        var svc = RegisterComboService();
        var a = MakeInfo("aaa", units: 5, customerName: "Anh A", phone: "0901111111");
        var b = MakeInfo("bbb", units: 3, customerName: "Chị B", phone: "0902222222");
        svc.Setup(s => s.SearchCombosAsync("09", It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ComboCustomerInfo> { a, b });
        svc.Setup(s => s.RedeemAsync("aaa", 1, It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ComboRedeemResult(Guid.NewGuid(), Guid.NewGuid(), 4));
        svc.Setup(s => s.ReverseLastRedemptionAsync(a.Combo.Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        // Sau hoàn, component re-fetch combo → entity mô phỏng giữ 5 suất (mock không
        // ApplyRedeemedUnits như service thật — phản ánh "số dư đã hoàn").
        svc.Setup(s => s.GetComboAsync(a.Combo.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(a.Combo);

        var cut = RenderComponent<ComboRedeem>();

        // Trước redeem: không có nút Hoàn
        cut.FindAll("[data-testid='combo-reverse']").Should().BeEmpty();

        // Tìm theo SĐT → 2 kết quả, chưa chọn → không có card
        Lookup(cut, "09");
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid^='combo-result-']").Should().HaveCount(2), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid='combo-card']").Should().BeEmpty();

        // Chọn Anh A → card hiện đúng khách
        cut.Find($"[data-testid='combo-result-{a.Combo.Id}']").Click();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='combo-customer-name']").TextContent.Should().Contain("Anh A"),
            TimeSpan.FromSeconds(5));

        // Redeem → nút Hoàn xuất hiện
        cut.Find("[data-testid='combo-serve']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='combo-reverse']").Should().HaveCount(1), TimeSpan.FromSeconds(5));

        // Hoàn → service được gọi, số dư quay lại 5
        cut.Find("[data-testid='combo-reverse']").Click();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='combo-balance']").TextContent.Trim().Should().Contain("5"),
            TimeSpan.FromSeconds(5));
        svc.Verify(s => s.ReverseLastRedemptionAsync(a.Combo.Id, It.IsAny<Guid>(),
            It.IsAny<CancellationToken>()), Times.Once);

        // Đổi khách → reset state (card + Hoàn biến mất)
        cut.Find("[data-testid='combo-reset']").Click();
        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='combo-card']").Should().BeEmpty();
            cut.FindAll("[data-testid='combo-reverse']").Should().BeEmpty();
        }, TimeSpan.FromSeconds(5));
    }
}
