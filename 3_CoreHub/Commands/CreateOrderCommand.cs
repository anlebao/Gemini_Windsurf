namespace VanAn.CoreHub.Commands
{
    /// <summary>
    /// Command for creating new orders - Application Layer
    /// Phase 2.5.4: Unified API Integration - Single Backend Service
    /// Clean Architecture: Application Commands belong in CoreHub layer
    /// </summary>
    public class CreateOrderCommand
    {
        public Guid CustomerDeviceId { get; set; }
        public List<OrderItemRequest> Items { get; set; } = [];

        // Bucket A feature (approved 2026-07-07): Guest checkout customer info.
        // Nullable — anonymous checkout (no form) still supported for backward compat.
        public string? CustomerName { get; set; }
        public string? CustomerPhone { get; set; }
        public string? CustomerAddress { get; set; }

        // Logged-in customer: when set, Order.CustomerId is linked so the order
        // appears in the customer's order history (/api/customerorders).
        // Null for anonymous/guest checkout.
        public Guid? CustomerId { get; set; }

        /// <summary>Issue 4: Customer note for the order (e.g. "ít đá", "giao trước 12h"). Saved to Order.CustomerNotes.</summary>
        public string? CustomerNotes { get; set; }

        /// <summary>Campaign conversion tracking: social campaign tracking code (from /c/{trackingCode}).</summary>
        public string? TrackingCode { get; set; }

        /// <summary>R2.2: KhachLink source domain — used to look up KhachLinkInstance.OwnerTenantId (Reseller tenant).
        /// Set by KhachLink WASM checkout (window.location.hostname). Null for POS/legacy callers.</summary>
        public string? SourceDomain { get; set; }

        /// <summary>CC-S1: Order type — DINEIN, TAKEAWAY, or DELIVERY. When null/empty, Order defaults to DINEIN.
        /// DELIVERY enables shipper delivery flow (CommunityOrderService filters by OrderType=DELIVERY).</summary>
        public string? OrderType { get; set; }

        /// <summary>CC-S1: Delivery address for DELIVERY orders. Stored in Order.DeliveryAddress.</summary>
        public string? DeliveryAddress { get; set; }

        /// <summary>CC-S1: Delivery latitude for DELIVERY orders. Stored in Order.DeliveryLat.</summary>
        public double? DeliveryLat { get; set; }

        /// <summary>CC-S1: Delivery longitude for DELIVERY orders. Stored in Order.DeliveryLng.</summary>
        public double? DeliveryLng { get; set; }

        /// <summary>CC-S1: Shipping fee for DELIVERY orders. Stored in Order.ShippingFee.</summary>
        public decimal ShippingFee { get; set; }

        /// <summary>CC-S4: Salesman referral — resolved from the composite code "{salesmanCode}|{productShortCode}"
        /// by the Gateway (ISalesmanService.ResolveCompositeReferralCodeAsync) before order creation.
        /// When set, Order.SalesmanId/ReferralProductId/ReferralCode are populated and a SalesReferral
        /// commission is created when the order completes.</summary>
        public Guid? SalesmanId { get; set; }

        /// <summary>CC-S4: Product the salesman referred (Order.ReferralProductId).</summary>
        public Guid? ReferralProductId { get; set; }

        /// <summary>CC-S4: Raw composite referral code as scanned ("{salesmanCode}|{productShortCode}").</summary>
        public string? ReferralCode { get; set; }

        /// <summary>Issue #195: nguồn tạo đơn — "pos" | "checkout" | "booking". Null = legacy/unknown.
        /// Set bởi caller: POS page → "pos", checkout controllers → "checkout", BookingService → "booking".</summary>
        public string? SourceType { get; set; }

        /// <summary>Issue #195 follow-up (2026-10-29): cọc booking đã thu (snapshot). Đơn booking:
        /// khi "Thanh toán" cuối, số còn lại = Total − DepositPaidAmount. Additive — mặc định 0.</summary>
        public decimal DepositPaidAmount { get; set; }

        /// <summary>TRACK A T2 (2026-12-02 — spec §16.10): điểm bán phát sinh đơn — nullable pass-through,
        /// snapshot vào Order.OutletId tại creation. Null ≡ single-outlet tenant (backward compatible).
        /// Không validate tồn tại ở đây — Outlet management UI deferred, giá trị do caller chịu trách nhiệm.</summary>
        public Guid? OutletId { get; set; }

        /// <summary>VS1 (venue-slots, approved 2026-12-15): mã chỗ ngồi free-form ("B1", "P2", "5") —
        /// nullable pass-through vào Order.SlotCode. Null = đơn không gắn chỗ ngồi (takeaway/online).
        /// Normalize (trim/uppercase/max-32) nằm trong Order.SetSlotCode.</summary>
        public string? SlotCode { get; set; }

        /// <summary>PR2D (VanAn Priority): session ưu tiên đang mở của khách — snapshot lên Order.PrioritySessionId.
        /// Client KHÔNG gửi số tiền fee — Gateway resolve server-side từ TenantPriorityConfig replica.</summary>
        public Guid? PrioritySessionId { get; set; }

        /// <summary>PR2D: khách opt-in phụ thu ưu tiên tại checkout (checkbox/signal).
        /// Server vẫn cross-check Customer.PriorityEnabled (PR1D) — không tin client hoàn toàn.</summary>
        public bool CustomerPriorityOptIn { get; set; }
    }

    public class OrderItemRequest
    {
        public Guid ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }

        // Phase 3 (Multi-VPS Checkout): Client snapshot — Gateway creates order WITHOUT querying Products table.
        // TenantId: for multi-tenant grouping + routing key (ShopInstanceId lookup).
        // ProductName + VatRate: snapshot from QR code / catalog at scan time.
        // Backward compat: if ProductName is empty, OrderService falls back to LoadProductsForSnapshotAsync.
        public Guid TenantId { get; set; }
        public string ProductName { get; set; } = "";
        public decimal VatRate { get; set; } = 0.10m;

        /// <summary>Free/Charity flag — when true, UnitPrice=0 is valid (charity/giveaway product).
        /// Propagated from CheckoutOrderItem.IsFree (KhachLink sets from FeaturedProduct.ProductType).</summary>
        public bool IsFree { get; set; }

        /// <summary>CAFE TAKE-AWAY W1-4 (FR-B5): note per-item từ QuickSheet chips
        /// ("Size L, ít đường, ít đá...") — lưu vào OrderItem.Notes (domain đã có field).</summary>
        public string? Notes { get; set; }
    }
}
