using FluentAssertions;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Domain
{
    /// <summary>
    /// F25: VatPricing — single source of truth cho net/gross conversion.
    /// Stored OrderItem.UnitPrice luôn = net; flag Price_Includes_Vat chỉ định nghĩa
    /// ý nghĩa của giá catalog/menu.
    /// </summary>
    public class VatPricingTests
    {
        [Fact]
        public void ToNetUnitPrice_GrossMode_ExtractsNetFromCatalogPrice()
        {
            // 25.000đ menu (đã gồm VAT 8%) → net 23.148,15
            decimal net = VatPricing.ToNetUnitPrice(25_000m, 0.08m, priceIncludesVat: true);

            _ = net.Should().Be(23_148.15m);
            // net + net*rate ≈ giá catalog (sai số làm tròn < 0.01đ)
            _ = (net + net * 0.08m).Should().BeApproximately(25_000m, 0.01m);
        }

        [Fact]
        public void ToNetUnitPrice_NetMode_ReturnsCatalogPriceUnchanged()
        {
            _ = VatPricing.ToNetUnitPrice(25_000m, 0.08m, priceIncludesVat: false)
                .Should().Be(25_000m);
        }

        [Fact]
        public void ToNetUnitPrice_ZeroVatRate_ReturnsPriceUnchanged()
        {
            _ = VatPricing.ToNetUnitPrice(25_000m, 0m, priceIncludesVat: true)
                .Should().Be(25_000m);
        }

        [Fact]
        public void VatAmount_GrossMode_ExtractsVatFromPrice()
        {
            _ = VatPricing.VatAmount(25_000m, 0.08m, priceIncludesVat: true)
                .Should().BeApproximately(1_851.85m, 0.01m);
        }

        [Fact]
        public void VatAmount_NetMode_AddsVatOnTop()
        {
            _ = VatPricing.VatAmount(25_000m, 0.08m, priceIncludesVat: false)
                .Should().Be(2_000m);
        }

        [Fact]
        public void NetAmount_GrossMode_ExtractsNet()
        {
            _ = VatPricing.NetAmount(25_000m, 0.08m, priceIncludesVat: true)
                .Should().BeApproximately(23_148.15m, 0.01m);
        }

        [Fact]
        public void NetAmount_NetMode_IsFullPrice()
        {
            _ = VatPricing.NetAmount(25_000m, 0.08m, priceIncludesVat: false)
                .Should().Be(25_000m);
        }
    }
}
