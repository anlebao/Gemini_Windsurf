using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.DTOs;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Components.Pages.POS;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Combo;

/// <summary>
/// BREAKFAST COMBO BC2 (task_bc2 §5.2 T29): bUnit cho /pos/combos admin.
/// % giảm tính readonly đúng; template đã bán (SoldCount>0) không cho sửa — chỉ ẩn/ngừng.
/// </summary>
public class CombosAdminTests : ComponentTestBase
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Product1 = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private Mock<IComboService> RegisterCombos(List<ComboTemplate> templates)
    {
        var mock = new Mock<IComboService>();
        mock.Setup(s => s.ListTemplatesAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(templates);
        mock.Setup(s => s.ListCombosAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ComboCustomerInfo>());
        Services.AddSingleton(mock.Object);
        return mock;
    }

    private void RegisterProducts(params ProductDetailDto[] products)
    {
        var mock = new Mock<IProductService>();
        mock.Setup(p => p.GetAllForManagementAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>(),
                It.IsAny<bool>()))
            .ReturnsAsync(products.ToList());
        Services.AddSingleton(mock.Object);
        Services.AddSingleton(new Mock<IQrCodeService>().Object);
    }

    private static ComboTemplate MakeTemplate(string name, int soldCount)
    {
        var t = new ComboTemplate(new TenantId(TenantA), name, Product1, 10, 200_000m, 50, 30);
        typeof(ComboTemplate).GetProperty(nameof(ComboTemplate.SoldCount))!
            .SetValue(t, soldCount); // protected setter — seed for admin guard test
        return t;
    }

    [Fact(DisplayName = "T29: % giảm tính đúng readonly (25k×10=250k, giá 200k → -20%)")]
    public async Task T29_Discount_Percent_Computed_Readonly()
    {
        RegisterCombos(new List<ComboTemplate>());
        RegisterProducts(new ProductDetailDto { ProductId = Product1, Name = "Bánh mì pate", Price = 25_000m });

        var cut = RenderComponent<Combos>();
        cut.WaitForAssertion(() => cut.Find("[data-testid='combo-tpl-product']"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='combo-tpl-product']").Change(Product1.ToString());
        cut.Find("[data-testid='combo-tpl-units']").Change("10");
        cut.Find("[data-testid='combo-tpl-price']").Change("200000");

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='combo-discount-preview']").TextContent.Should().Contain("20%"),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "T29: SoldCount>0 → không có nút sửa (chỉ ẩn/ngừng); SoldCount=0 → sửa được")]
    public async Task T29_Sold_Template_No_Edit()
    {
        var fresh = MakeTemplate("Combo chưa bán", soldCount: 0);
        var sold = MakeTemplate("Combo đã bán", soldCount: 3);
        RegisterCombos(new List<ComboTemplate> { fresh, sold });
        RegisterProducts(new ProductDetailDto { ProductId = Product1, Name = "Bánh mì", Price = 25_000m });

        var cut = RenderComponent<Combos>();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid^='combo-template-row-']").Should().HaveCount(2),
            TimeSpan.FromSeconds(5));

        cut.FindAll($"[data-testid='combo-edit-{fresh.Id}']").Should().HaveCount(1,
            "template chưa bán → được sửa");
        cut.FindAll($"[data-testid='combo-edit-{sold.Id}']").Should().BeEmpty(
            "template đã bán → không sửa điều khoản (T8)");
        cut.FindAll($"[data-testid='combo-deactivate-{sold.Id}']").Should().HaveCount(1,
            "vẫn được ngừng bán");
    }
}
