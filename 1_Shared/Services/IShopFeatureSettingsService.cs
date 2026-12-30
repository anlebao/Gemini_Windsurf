namespace VanAn.Shared.Services;

/// <summary>
/// DTO for shop feature toggle settings (6 toggles).
/// Used by API controllers and KhachLink HTTP service.
/// </summary>
public record ShopFeatureSettingsDto
{
    public bool QR_TableNumber_Enabled { get; set; }
    public bool Kitchen_Workflow_Enabled { get; set; } = true;
    public bool Voice_Note_Enabled { get; set; }
    /// <summary>VOICE SERVICE P4 (2026-11-11): enable the one-to-one voice call button inside chat.</summary>
    public bool Voice_Call_Enabled { get; set; }
    /// <summary>CAFE TAKE-AWAY W1 (2026-11-29): takeaway-first storefront layout on /store/{slug}.
    /// Default OFF — owner opts in (SRS_Cafe_Takeaway_Layout_v1.0 D6).</summary>
    public bool Takeaway_Mode_Enabled { get; set; }
    /// <summary>LIVESTREAM (2026-11-30): livestream bán hàng — ShopERP /live cấp stream key,
    /// viewer xem trên KhachLink /live/{id}. Default OFF — owner opts in
    /// (SRS_Livestream_HLS_BanHang_v1.0 §7).</summary>
    public bool Livestream_Enabled { get; set; }
    /// <summary>PU2: push "đang live" cho khách đã opt-in khi session publish. Default ON.</summary>
    public bool Livestream_PushNotify { get; set; } = true;
    public bool Loyalty_Program_Enabled { get; set; } = true;
    public bool Accounting_Sync_Enabled { get; set; } = true;
    public bool EInvoice_Auto_Export_Enabled { get; set; }
    public bool VAT_Display_Enabled { get; set; } = true;
    /// <summary>F25: giá catalog/menu owner nhập đã gồm VAT (gross — chuẩn bán lẻ VN,
    /// giá niêm yết = giá khách trả) hay là giá trước thuế (net — VAT cộng thêm khi thanh toán).
    /// Default true. Dòng VAT luôn hiển thị riêng ở mọi bước đặt hàng → thanh toán → in bill.</summary>
    public bool Price_Includes_Vat { get; set; } = true;
    /// <summary>Phase 5: When ON, KhachLink validates QR/cart price against current product price
    /// before checkout. Prevents stale QR codes from charging wrong amount. Default OFF (trust QR).</summary>
    public bool Price_Validation_Enabled { get; set; }
    public int PollingIntervalSeconds { get; set; } = 15;

    // VALCN v2.0 Phase 1 — Per-tenant platform fee rate (default 5%, null = fallback to global 30%)
    public decimal? PlatformFeeRate { get; set; } = 0.05m;

    /// <summary>Tenant Profile Page (2026-07-21): show Campaign section on /store/{slug}.</summary>
    public bool Campaign_Section_Enabled { get; set; } = true;
    /// <summary>Tenant Profile Page (2026-07-21): show VibeShowcase (product showcase) section.</summary>
    public bool VibeShowcase_Section_Enabled { get; set; } = true;
    /// <summary>Tenant Profile Page (2026-07-21): show Google Maps embed section.</summary>
    public bool GoogleMap_Section_Enabled { get; set; } = true;
    /// <summary>Tenant Profile Page (2026-07-21): show Social Hub section (Facebook/TikTok embeds).</summary>
    public bool SocialHub_Section_Enabled { get; set; } = true;
    /// <summary>Tenant Profile Page (2026-07-21): enable AI Chatbox widget. Default OFF (owner opts in).</summary>
    public bool AIChat_Enabled { get; set; }

    // === #100: KhachLink Home page section toggles (SystemAdmin controls which sections appear on home) ===
    /// <summary>#100.2: Show "Khuyến Mãi Cửa Hàng" (Campaign) section on KhachLink home. Default ON.</summary>
    public bool Home_CampaignSection_Enabled { get; set; } = true;
    /// <summary>#100.2: Show "Cửa Hàng Của Bạn" (Store info) section on KhachLink home. Default ON.</summary>
    public bool Home_StoreSection_Enabled { get; set; } = true;
    /// <summary>#100.2: Show "Sản Phẩm Nổi Bật" (Featured products) section on KhachLink home. Default ON.</summary>
    public bool Home_FeaturedSection_Enabled { get; set; } = true;
    /// <summary>#100.2: Show Social Hub (Facebook/TikTok links) on KhachLink home. Default ON.</summary>
    public bool Home_SocialHub_Enabled { get; set; } = true;

    // === Loyalty-C WS-A: Per-tenant loyalty points formula (overrides global IOptions<LoyaltyPointsConfig> default) ===
    /// <summary>Loyalty-C WS-A: Points rate (fraction of TotalAmount). 0 = use global default (appsettings.json). Default 0 = fallback.</summary>
    public decimal Loyalty_PointsRate { get; set; } = 0m;
    /// <summary>Loyalty-C WS-A: Min points awarded per order. 0 = use global default. Default 0 = fallback.</summary>
    public int Loyalty_MinPointsPerOrder { get; set; } = 0;
    /// <summary>Loyalty-C WS-A: Max points per order (null = no cap / use global default). Default null = fallback.</summary>
    public int? Loyalty_MaxPointsPerOrder { get; set; } = null;
    /// <summary>Loyalty-C WS-A: Award points on ALL orders (true) or only orders with TrackingCode (false). Default true.</summary>
    public bool Loyalty_AwardOnAllOrders { get; set; } = true;

    // === Loyalty-C WS-C: Per-tenant notification rules for loyalty events ===
    /// <summary>Loyalty-C WS-C: Push notification when customer completes a mission. Default ON.</summary>
    public bool Notify_MissionCompleted { get; set; } = true;
    /// <summary>Loyalty-C WS-C: Push notification on birthday bonus award. Default ON.</summary>
    public bool Notify_BirthdayBonus { get; set; } = true;
    /// <summary>Loyalty-C WS-C: Push notification when admin fulfills a redemption voucher. Default ON.</summary>
    public bool Notify_RedemptionFulfilled { get; set; } = true;
    /// <summary>Loyalty-C WS-C: Push notification when admin cancels a redemption + refunds points. Default ON.</summary>
    public bool Notify_RedemptionCancelled { get; set; } = true;
    /// <summary>Loyalty-C WS-C: Push notification when voucher is expiring soon. Default ON.</summary>
    public bool Notify_VoucherExpiringSoon { get; set; } = true;
    /// <summary>Loyalty-C WS-C: Hours before voucher expiry to send reminder push. Default 24. Range 1-168 (7 days).</summary>
    public int VoucherExpiryNotifyHours { get; set; } = 24;

    /// <summary>#121.1.2: Require phone verification (IdentityLevel >= Verified) to redeem points.
    /// Default true (backward compat). When false, Social OAuth customers can redeem without OTP.</summary>
    public bool Loyalty_RequirePhoneVerificationForRedeem { get; set; } = true;

    // === R2.1 (2026-09-04): Per-tenant community role eligibility thresholds ===
    // Owner (tenant owner) can configure these via /settings/shop-features.
    // CommunityAdminService reads these per-tenant values instead of hard-coded 1000/Verified.
    // Defaults preserve backward compat (1000 points + Verified = existing behavior).

    /// <summary>R2.1: Min LoyaltyPoints to activate Salesman role. Default 1000 (backward compat).</summary>
    public int Community_SalesmanMinPoints { get; set; } = 1000;

    /// <summary>R2.1: Min LoyaltyPoints to activate Shipper role. Default 1000 (backward compat).</summary>
    public int Community_ShipperMinPoints { get; set; } = 1000;

    /// <summary>R2.1: Min IdentityLevel for both roles. Default 2 (Verified). 0=Guest, 1=Social, 2=Verified, 3=Full.</summary>
    public int Community_RequiredIdentityLevel { get; set; } = 2;

    /// <summary>C3 (2026-09-14): Replace the checkout payment step with the "Quyên góp từ thiện"
    /// (charity donation) step when the cart contains Charity products. Default ON.
    /// When OFF, charity products check out as normal free products (no donation step).</summary>
    public bool Charity_Donation_Enabled { get; set; } = true;

    /// <summary>PR1D: Priority network pilot — cho phép khách opt-in Priority tại cửa hàng này.
    /// Entity column nullable (null = OFF); DTO non-null bool coalesce cho UI bind.
    /// Old payloads thiếu property → deserialize false → save tắt flag cho tenant (giống
    /// các toggle khác); ngăn reset nhờ UI round-trip DTO đầy đủ.</summary>
    public bool Priority_Enabled { get; set; }

    /// <summary>VS1 (venue-slots, approved 2026-12-15): loại hình quán — tenant tự chọn ở
    /// /settings/shop-features. Default Generic (Bàn/Bếp). Old payloads thiếu field →
    /// deserialize 0 = Generic — an toàn (không đổi label so với hiện tại).</summary>
    public VanAn.Shared.Domain.VenueType VenueType { get; set; } = VanAn.Shared.Domain.VenueType.Generic;

    // ── PR6A (SRS v2.1 D-TGL2): per-tenant priority mechanism toggles ──
    // Nullable + null-preserve semantics end-to-end: old payloads thiếu field → null →
    // KHÔNG clobber giá trị đang có (khác với bool non-null bị reset false — xem note Priority_Enabled).
    // Default khi chưa từng set: theo D-TGL3 (gate tự coalesce, không phải DTO).

    /// <summary>CI-A: booking auto check-in. Tenant default ON (D-TGL3).</summary>
    public bool? Priority_CheckinBooking_Enabled { get; set; }
    /// <summary>CI-B: NFC tap entry point. Tenant default ON (D-TGL3).</summary>
    public bool? Priority_CheckinNfc_Enabled { get; set; }
    /// <summary>CI-C: geofence 1-tap prompt. Tenant default OFF (D-TGL3 — tránh phiền trong mall).</summary>
    public bool? Priority_CheckinGeofencePrompt_Enabled { get; set; }
    /// <summary>CI-D: staff-initiated check-in. Tenant default OFF (D-TGL3 — consent-sensitive).</summary>
    public bool? Priority_CheckinStaffInitiated_Enabled { get; set; }
    /// <summary>ONB-3: staff-assisted onboarding (sale/grant). Tenant default OFF (D-TGL3).</summary>
    public bool? Priority_StaffAssistedOnboarding_Enabled { get; set; }
}

/// <summary>
/// Phase 5: Result of price validation check (GET /api/products/{id}/validate-price).
/// </summary>
public class PriceValidationResult
{
    public Guid ProductId { get; set; }
    public bool Match { get; set; }
    public string Reason { get; set; } = string.Empty;
    public decimal CurrentUnitPrice { get; set; }
    public decimal CurrentVatRate { get; set; }
}

/// <summary>
/// Read/write shop feature toggles per tenant.
/// Used by ShopERP Settings UI (direct inject) and API controller (for KhachLink HTTP).
/// </summary>
public interface IShopFeatureSettingsService
{
    /// <summary>Get feature settings for a tenant. Creates default if not exists.</summary>
    Task<ShopFeatureSettingsDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default);

    /// <summary>Update feature settings for a tenant. Creates if not exists.</summary>
    Task<ShopFeatureSettingsDto> UpdateSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default);

    /// <summary>
    /// #185-3: Upsert settings delivered by the ShopERP→PG sync event
    /// ("vanan.shoperp.shop.feature.settings.changed"). Same write as
    /// <see cref="UpdateSettingsAsync"/> but MUST NOT re-publish the sync event
    /// (prevents an echo loop on the Gateway side). Default = normal update
    /// (safe fallback for stubs/HTTP clients that never receive sync events).
    /// </summary>
    Task<ShopFeatureSettingsDto> UpsertSyncedSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
        => UpdateSettingsAsync(tenantId, settings, ct);

    /// <summary>Check if a specific toggle is enabled for a tenant. Returns default if not configured.</summary>
    Task<bool> IsEnabledAsync(Guid tenantId, string toggleName, CancellationToken ct = default);

    /// <summary>
    /// Write an ops-managed feature flag — SystemSetting row "ShopFeature:{tenantId}:{toggleName}"
    /// (Value "true"/"false"). Dùng cho flags KHÔNG nằm trong DTO (SmartEntryEnabled,
    /// SmartEntryLlmEnabled, AccountMappingEnabled...). Toggles thuộc DTO vẫn lưu qua
    /// <see cref="UpdateSettingsAsync"/>. Default no-op cho stubs/HTTP client không có store.
    /// </summary>
    Task SetToggleAsync(Guid tenantId, string toggleName, bool enabled, CancellationToken ct = default)
        => Task.CompletedTask;
}
