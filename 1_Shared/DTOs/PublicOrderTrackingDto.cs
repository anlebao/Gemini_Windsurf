namespace VanAn.Shared.DTOs
{
    /// <summary>
    /// W6/Bucket D: Limited DTO for public customer-facing order tracking.
    /// NO TenantId, NO CustomerId, NO CustomerPhone, NO address, NO internal notes.
    /// Customer already knows their own order id (they just placed it).
    /// </summary>
    public sealed class PublicOrderTrackingDto
    {
        public Guid OrderId { get; init; }
        public string Status { get; init; } = string.Empty;
        /// <summary>ISSUE #5 FIX: Expose PaymentStatus so customer can see payment confirmation on tracking page.</summary>
        public string PaymentStatus { get; init; } = string.Empty;
        public DateTime CreatedAt { get; init; }
        public decimal TotalPrice { get; init; }
        /// <summary>RC-7: Net subtotal (before VAT) for VAT breakdown display.</summary>
        public decimal SubTotal { get; init; }
        /// <summary>RC-7: Total VAT amount for VAT breakdown display.</summary>
        public decimal TotalVatAmount { get; init; }
        /// <summary>PR5C-review: Priority service fee (VAT-inclusive surcharge, already inside TotalPrice).
        /// Shown on tracking page so cash customers see the fee breakdown — previously only the online
        /// checkout confirmation rendered it. Null/zero = no priority fee on this order.</summary>
        public decimal? PriorityServiceFee { get; init; }
        public int ItemCount { get; init; }
        public List<PublicOrderItemDto> Items { get; init; } = new();
        /// <summary>W1-T9: Tenant GUID â€” needed by KhachLink to fetch shop feature toggles (kitchen workflow visibility).</summary>
        public Guid TenantId { get; init; }
        /// <summary>Tenant display name â€” resolved from PG Tenants table by Gateway. Shown to customer instead of raw GUID.</summary>
        public string TenantName { get; init; } = string.Empty;

        /// <summary>#99-3: Points awarded for this order (null = not yet awarded / order not completed; >0 = awarded).
        /// KhachLink uses this to display a "Bạn đã nhận được X điểm thưởng" banner on OrderTracking page.</summary>
        public int? PointsAwarded { get; set; }

        /// <summary>#99-3: Whether tenant has loyalty program enabled (for KhachLink to show/hide points banner).
        /// Default true (fail-open) — if Gateway cannot resolve tenant settings, banner still shows when points exist.</summary>
        public bool LoyaltyEnabled { get; set; } = true;

        /// <summary>CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ "A001" — chỉ có khi order là TAKEAWAY
        /// (mang đi). Khách hiển thị trên Pickup Ticket (font lớn đọc từ xa). Null = dine-in/delivery.</summary>
        public string? PickupCode { get; set; }

        /// <summary>CAFE TAKE-AWAY W3-1: loại đơn DINEIN/TAKEAWAY/DELIVERY — Pickup Ticket ẩn
        /// timeline giao hàng khi không phải DELIVERY.</summary>
        public string? OrderType { get; set; }

        /// <summary>CAFE TAKE-AWAY FR-S3: ETA phút bếp chọn trên board ([5/10/15]) — đồng bộ
        /// ShopERP → PG qua outbox OrderEtaSet → Pickup Ticket hiện "dự kiến ~N phút".
        /// Null = bếp chưa set.</summary>
        public int? EtaMinutes { get; set; }
    }

    /// <summary>
    /// W6/Bucket D: Limited order item DTO for public tracking.
    /// NO ProductId, NO Product name (could leak inventory), NO notes.
    /// </summary>
    public sealed class PublicOrderItemDto
    {
        public int Quantity { get; init; }
        public decimal UnitPrice { get; init; }
        public decimal TotalPrice { get; init; }
        /// <summary>RC-7: Per-item VAT rate for display.</summary>
        public decimal VatRate { get; init; }
        /// <summary>RC-7: Per-item VAT amount for display.</summary>
        public decimal VatAmount { get; init; }
    }
}
