namespace VanAn.Shared.Domain
{
    /// <summary>
    /// Shopping cart item entity
    /// Phase 2.5.2: KhachLink PWA - Customer-Facing Offline-First Interface
    /// </summary>
    public record CartItem
    {
        public required Guid Id { get; init; }
        public required Guid ProductId { get; init; }
        public required string ProductName { get; init; } = string.Empty;
        public required string Description { get; init; } = string.Empty;
        public required int Quantity { get; init; }
        public required decimal UnitPrice { get; init; }
        public decimal VatRate { get; init; } = 0.10m;  // RC-7: snapshot from Product

        // Phase 5: Tenant that owns this product. Required for multi-tenant cart → multi-order checkout.
        // Defaults to Guid.Empty so legacy/uninitialized CartItem objects remain valid (no `required` modifier).
        // Validation (TenantId != Guid.Empty) happens at checkout.
        public Guid TenantId { get; init; } = Guid.Empty;

        // Tenant display name — resolved from PG Tenants table at checkout/tracking time.
        // Stored in cart so Cart/Checkout pages can show "Cửa hàng: {name}" instead of raw GUID.
        // Empty string for legacy items (resolved lazily at checkout response).
        public string TenantName { get; init; } = string.Empty;

        /// <summary>Free/Charity flag — when true, UnitPrice=0 is valid and bypasses Tier 0 price guard.
        /// Set from FeaturedProduct.ProductType (Free/Charity) when adding featured product to cart.</summary>
        public bool IsFree { get; init; } = false;

        /// <summary>C3 (2026-09-14): Charity flag — true when the product's ProductType is Charity
        /// (quyên góp từ thiện). Distinct from IsFree (Free OR Charity): drives the "Quyên góp từ thiện"
        /// checkout step when the tenant's Charity_Donation_Enabled toggle is ON.
        /// Legacy carts (localStorage) default to false — charity items behave as plain free items until re-added.</summary>
        public bool IsCharity { get; init; } = false;

        /// <summary>CAFE TAKE-AWAY W1-4 (FR-B5): note tùy chỉnh per-item — Quick Sheet chips
        /// compose thành text (vd "Size L, ít đường, ít đá, Trân châu"). KHÔNG phải schema:
        /// snapshot text, nằm trong cart localStorage. Checkout gửi lên OrderItem.Notes
        /// (wiring W3-4). Default rỗng = legacy items an toàn.</summary>
        public string Notes { get; init; } = string.Empty;

        // Computed properties
        public decimal TotalPrice => Quantity * UnitPrice;
        // VAT-inclusive extraction: UnitPrice is gross, net = gross / (1 + rate)
        public decimal VatAmount => TotalPrice - (TotalPrice / (1 + VatRate));
        public decimal NetAmount => TotalPrice - VatAmount;
    }
}
