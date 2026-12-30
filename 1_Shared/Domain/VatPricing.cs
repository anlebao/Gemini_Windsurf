namespace VanAn.Shared.Domain
{
    /// <summary>
    /// VAT pricing semantics — single source of truth for net/gross conversion.
    /// F25 fix: ShopFeatureSettings.Price_Includes_Vat declares whether the catalog/menu
    /// price the owner keys in already contains VAT (gross, VN B2C retail convention)
    /// or is pre-tax (net). Stored OrderItem.UnitPrice is ALWAYS net — the conversion
    /// happens once at the order-creation boundary (OrderService), so historical rows
    /// keep their meaning and OrderItem.VatAmount stays additive (SubTotal * rate).
    /// </summary>
    public static class VatPricing
    {
        /// <summary>
        /// Catalog price → net unit price to persist on OrderItem.
        /// Gross mode: divides by (1+rate), rounded to 2dp so net + net*rate ≈ catalog price.
        /// Net mode: catalog price IS the net — returned unchanged.
        /// </summary>
        public static decimal ToNetUnitPrice(decimal catalogUnitPrice, decimal vatRate, bool priceIncludesVat)
        {
            if (!priceIncludesVat || vatRate <= 0m)
            {
                return catalogUnitPrice;
            }
            return Math.Round(catalogUnitPrice / (1m + vatRate), 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Net (pre-VAT) amount inside a catalog-priced line total, for display.
        /// </summary>
        public static decimal NetAmount(decimal catalogLineTotal, decimal vatRate, bool priceIncludesVat)
        {
            if (!priceIncludesVat || vatRate <= 0m)
            {
                return catalogLineTotal;
            }
            return catalogLineTotal / (1m + vatRate);
        }

        /// <summary>
        /// VAT amount for a catalog-priced line total, for display.
        /// Gross: extracted (total − net). Net: added on top (total × rate).
        /// </summary>
        public static decimal VatAmount(decimal catalogLineTotal, decimal vatRate, bool priceIncludesVat)
        {
            if (priceIncludesVat)
            {
                return vatRate <= 0m ? 0m : catalogLineTotal - catalogLineTotal / (1m + vatRate);
            }
            return catalogLineTotal * vatRate;
        }
    }
}
