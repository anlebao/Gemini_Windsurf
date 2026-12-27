using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Entities;

/// <summary>
/// KhachLink Full Flow W0: EF persistence entity for the ShopFeatureSettings table.
/// Stores 6 feature toggles per tenant (shop) — admin can enable/disable business modules.
///
/// Inherits <see cref="BaseEntity"/> → gets <c>Id</c>, <c>TenantId</c>, audit fields, and
/// <c>IMustHaveTenant</c> (multi-tenancy query filter applies automatically).
/// Precedent: <see cref="PeriodClosingStatusEntity"/> (tenant-scoped Infrastructure entity).
/// </summary>
public class ShopFeatureSettingsEntity : BaseEntity
{
    /// <summary>Toggle: include table number in QR Code payload. Default: OFF.</summary>
    public bool QR_TableNumber_Enabled { get; private set; }

    /// <summary>Toggle: kitchen workflow (Nhận đơn → Đang chế biến → Sẵn sàng giao). Default: ON.</summary>
    public bool Kitchen_Workflow_Enabled { get; private set; } = true;

    /// <summary>Toggle: voice note (STT on client + TTS in kitchen). Default: OFF.</summary>
    public bool Voice_Note_Enabled { get; private set; }

    /// <summary>VOICE SERVICE P4 (2026-11-11): Toggle: one-to-one voice call button inside chat
    /// (customer ↔ merchant). Default: OFF — owner opts in via /settings/shop-features.</summary>
    public bool Voice_Call_Enabled { get; private set; }

    /// <summary>CAFE TAKE-AWAY W1 (2026-11-29): Toggle: takeaway-first storefront layout on /store/{slug}
    /// (compact header + mode switcher Mang đi/Tại bàn + 1-tap-add + quick sheet + bottom order bar).
    /// Default: OFF — owner opts in via /settings/shop-features. SRS_Cafe_Takeaway_Layout_v1.0 D6.</summary>
    public bool Takeaway_Mode_Enabled { get; private set; }

    /// <summary>LIVESTREAM (2026-11-30): Toggle: livestream bán hàng — seller phát RTMP từ ShopERP /live,
    /// viewer xem trên KhachLink /live/{id} + chat + đặt món. Default: OFF — owner opts in.
    /// SRS_Livestream_HLS_BanHang_v1.0 §7.</summary>
    public bool Livestream_Enabled { get; private set; }

    /// <summary>PU2: Toggle: gửi push "đang live" cho khách đã opt-in khi session publish.
    /// Default: ON — owner tắt được trong /settings/shop-features. Rate-cap 6h riêng (SystemSettings).</summary>
    public bool Livestream_PushNotify { get; private set; } = true;

    /// <summary>Toggle: loyalty program (OTP + points + PWA prompt). Default: ON.</summary>
    public bool Loyalty_Program_Enabled { get; private set; } = true;

    /// <summary>Toggle: auto-sync order data to HKD accounting. Default: ON.</summary>
    public bool Accounting_Sync_Enabled { get; private set; } = true;

    /// <summary>Toggle: auto-export e-invoice when order completed. Default: OFF (chờ sandbox Viettel/MISA).</summary>
    public bool EInvoice_Auto_Export_Enabled { get; private set; }

    /// <summary>Toggle: show VAT breakdown (Tạm tính / VAT / Tổng) on customer-facing UI. Default: ON.
    /// Small HKDs not issuing VAT invoices turn this OFF. Backend always computes VAT separately
    /// for future HKD→Công Ty migration.</summary>
    public bool VAT_Display_Enabled { get; private set; } = true;
    /// <summary>F25: giá catalog/menu owner nhập đã gồm VAT (gross, chuẩn bán lẻ VN)
    /// hay là giá trước thuế (net). Stored OrderItem.UnitPrice luôn là net — conversion
    /// ở OrderService boundary. Default true = giá niêm yết là giá cuối khách trả.</summary>
    public bool Price_Includes_Vat { get; private set; } = true;

    /// <summary>Phase 5: Toggle: validate QR/cart price against current product price before checkout.
    /// Default OFF (trust QR snapshot). When ON, KhachLink calls /api/products/{id}/validate-price.</summary>
    public bool Price_Validation_Enabled { get; private set; }

    /// <summary>Tenant Profile Page (2026-07-21): Toggle: show Campaign section on /store/{slug}.
    /// Default ON. Owner can hide if no active campaigns.</summary>
    public bool Campaign_Section_Enabled { get; private set; } = true;

    /// <summary>Tenant Profile Page (2026-07-21): Toggle: show VibeShowcase (product showcase) section.
    /// Default ON. Owner can hide if no products or wants minimal page.</summary>
    public bool VibeShowcase_Section_Enabled { get; private set; } = true;

    /// <summary>Tenant Profile Page (2026-07-21): Toggle: show Google Maps embed section.
    /// Default ON. Owner can hide if no physical store (online-only business).</summary>
    public bool GoogleMap_Section_Enabled { get; private set; } = true;

    /// <summary>Tenant Profile Page (2026-07-21): Toggle: show Social Hub section (Facebook/TikTok embeds).
    /// Default ON. Owner can hide if no social media presence.</summary>
    public bool SocialHub_Section_Enabled { get; private set; } = true;

    /// <summary>Tenant Profile Page (2026-07-21): Toggle: enable AI Chatbox widget on /store/{slug}.
    /// Default OFF. Owner opts in to AI-assisted customer service.</summary>
    public bool AIChat_Enabled { get; private set; }

    // === #100: KhachLink Home page section toggles ===
    public bool Home_CampaignSection_Enabled { get; private set; } = true;
    public bool Home_StoreSection_Enabled { get; private set; } = true;
    public bool Home_FeaturedSection_Enabled { get; private set; } = true;
    public bool Home_SocialHub_Enabled { get; private set; } = true;

    /// <summary>KhachLink OrderTracking polling interval in seconds. Default: 15. Range: 5-120.</summary>
    public int PollingIntervalSeconds { get; private set; } = 15;

    // === Loyalty-C WS-A: Per-tenant loyalty points formula ===
    /// <summary>Loyalty-C WS-A: Points rate (fraction of TotalAmount). 0 = fallback to global IOptions default.</summary>
    public decimal Loyalty_PointsRate { get; private set; } = 0m;
    /// <summary>Loyalty-C WS-A: Min points per order. 0 = fallback to global default.</summary>
    public int Loyalty_MinPointsPerOrder { get; private set; } = 0;
    /// <summary>Loyalty-C WS-A: Max points per order. null = no cap / fallback to global default.</summary>
    public int? Loyalty_MaxPointsPerOrder { get; private set; } = null;
    /// <summary>Loyalty-C WS-A: Award on all orders (true) or only orders with TrackingCode (false).</summary>
    public bool Loyalty_AwardOnAllOrders { get; private set; } = true;

    // === Loyalty-C WS-C: Per-tenant notification rules ===
    public bool Notify_MissionCompleted { get; private set; } = true;
    public bool Notify_BirthdayBonus { get; private set; } = true;
    public bool Notify_RedemptionFulfilled { get; private set; } = true;
    public bool Notify_RedemptionCancelled { get; private set; } = true;
    public bool Notify_VoucherExpiringSoon { get; private set; } = true;
    public int VoucherExpiryNotifyHours { get; private set; } = 24;

    // VALCN v2.0 Phase 1 — Platform fee rate per-tenant (additive, nullable = fallback to global)
    // Default: 0.05m (5%) per BOM v2.0 Section 8. Global fallback: SystemSetting "DefaultPlatformFeeRate" (30%).
    public decimal? PlatformFeeRate { get; private set; } = 0.05m;

    /// <summary>#121.1.2: Require phone verification (IdentityLevel >= Verified) to redeem points.
    /// Default true (backward compat). When false, Social OAuth customers can redeem without OTP.</summary>
    public bool Loyalty_RequirePhoneVerificationForRedeem { get; private set; } = true;

    // === R2.1 (2026-09-04): Per-tenant community role eligibility thresholds ===
    // Owner (tenant owner) can configure these via /settings/shop-features.
    // CommunityAdminService reads these per-tenant values instead of hard-coded 1000/Verified.
    // Defaults preserve backward compat (1000 points + Verified = existing behavior).

    /// <summary>R2.1: Min LoyaltyPoints required to activate Salesman role. Default 1000 (backward compat).
    /// Owner can lower (e.g., 500) to make it easier, or raise (e.g., 2000) to be more selective.</summary>
    public int Community_SalesmanMinPoints { get; private set; } = 1000;

    /// <summary>R2.1: Min LoyaltyPoints required to activate Shipper role. Default 1000 (backward compat).
    /// Owner can set different threshold than Salesman (e.g., Shipper requires fewer points).</summary>
    public int Community_ShipperMinPoints { get; private set; } = 1000;

    /// <summary>R2.1: Min IdentityLevel required for both Salesman + Shipper. Default 2 (Verified).
    /// 0=Guest, 1=Social, 2=Verified (SMS OTP), 3=Full. Owner can lower to Social (1) if desired.</summary>
    public int Community_RequiredIdentityLevel { get; private set; } = (int)IdentityLevel.Verified;

    /// <summary>C3 (2026-09-14): Toggle: replace the checkout payment step with the
    /// "Quyên góp từ thiện" (charity donation) step when the cart contains Charity products.
    /// Default: ON. When OFF, charity products check out as normal free products (no donation step).</summary>
    public bool Charity_Donation_Enabled { get; private set; } = true;

    /// <summary>PR1D: Priority network pilot toggle — cho phép khách opt-in Priority tại cửa hàng này.
    /// Nullable; null = OFF for legacy rows (runtime coalesce false trong ToDto).</summary>
    public bool? Priority_Enabled { get; private set; }

    // ── PR6A (SRS v2.1 D-TGL2): per-tenant priority mechanism toggles — nullable,
    /// null = chưa từng set (gate coalesce theo D-TGL3 default). Write qua dedicated setter
    /// SetPriorityMechanismToggles — KHÔNG qua UpdateToggles positional chain (null-preserve).
    public bool? Priority_CheckinBooking_Enabled { get; private set; }
    public bool? Priority_CheckinNfc_Enabled { get; private set; }
    public bool? Priority_CheckinGeofencePrompt_Enabled { get; private set; }
    public bool? Priority_CheckinStaffInitiated_Enabled { get; private set; }
    public bool? Priority_StaffAssistedOnboarding_Enabled { get; private set; }

    /// <summary>VS1 (venue-slots, approved 2026-12-15): loại hình quán — tenant tự chọn ở
    /// /settings/shop-features. Stored as int (EF enum default). Default Generic = Bàn/Bếp —
    /// backward compatible với label hiện tại. Drives VenueTerminology labels.</summary>
    public VenueType VenueType { get; private set; } = VenueType.Generic;

    private ShopFeatureSettingsEntity() { } // EF Core materialization

    /// <summary>Factory: create with default toggle values for a tenant.</summary>
    public ShopFeatureSettingsEntity(TenantId tenantId) : base(tenantId)
    {
        QR_TableNumber_Enabled = false;
        Kitchen_Workflow_Enabled = true;
        Voice_Note_Enabled = false;
        Voice_Call_Enabled = false;
        Loyalty_Program_Enabled = true;
        Accounting_Sync_Enabled = true;
        EInvoice_Auto_Export_Enabled = false;
        VAT_Display_Enabled = true;
        Price_Includes_Vat = true;
        Price_Validation_Enabled = false;
        Campaign_Section_Enabled = true;
        VibeShowcase_Section_Enabled = true;
        GoogleMap_Section_Enabled = true;
        SocialHub_Section_Enabled = true;
        AIChat_Enabled = false;
        Home_CampaignSection_Enabled = true;
        Home_StoreSection_Enabled = true;
        Home_FeaturedSection_Enabled = true;
        Home_SocialHub_Enabled = true;
        PollingIntervalSeconds = 15;
        Loyalty_PointsRate = 0m;
        Loyalty_MinPointsPerOrder = 0;
        Loyalty_MaxPointsPerOrder = null;
        Loyalty_AwardOnAllOrders = true;
        Notify_MissionCompleted = true;
        Notify_BirthdayBonus = true;
        Notify_RedemptionFulfilled = true;
        Notify_RedemptionCancelled = true;
        Notify_VoucherExpiringSoon = true;
        VoucherExpiryNotifyHours = 24;
        Loyalty_RequirePhoneVerificationForRedeem = true;
        // R2.1: community role eligibility thresholds (defaults = backward compat)
        Community_SalesmanMinPoints = 1000;
        Community_ShipperMinPoints = 1000;
        Community_RequiredIdentityLevel = (int)IdentityLevel.Verified;
        // C3 (2026-09-14): charity donation checkout step — default ON
        Charity_Donation_Enabled = true;
    }

    /// <summary>Update all toggles + polling interval + loyalty formula + notification rules at once.</summary>
    public void UpdateToggles(
        bool qrTableNumber,
        bool kitchenWorkflow,
        bool voiceNote,
        bool loyaltyProgram,
        bool accountingSync,
        bool einvoiceAutoExport,
        int pollingIntervalSeconds = 15,
        bool vatDisplay = true,
        bool priceValidation = false,
        bool campaignSection = true,
        bool vibeShowcaseSection = true,
        bool googleMapSection = true,
        bool socialHubSection = true,
        bool aiChat = false,
        // #100: KhachLink Home section toggles
        bool homeCampaignSection = true,
        bool homeStoreSection = true,
        bool homeFeaturedSection = true,
        bool homeSocialHub = true,
        // Loyalty-C WS-A: loyalty formula (defaults preserve backward compat — callers can omit)
        decimal loyaltyPointsRate = 0m,
        int loyaltyMinPointsPerOrder = 0,
        int? loyaltyMaxPointsPerOrder = null,
        bool loyaltyAwardOnAllOrders = true,
        // Loyalty-C WS-C: notification rules
        bool notifyMissionCompleted = true,
        bool notifyBirthdayBonus = true,
        bool notifyRedemptionFulfilled = true,
        bool notifyRedemptionCancelled = true,
        bool notifyVoucherExpiringSoon = true,
        int voucherExpiryNotifyHours = 24,
        // VALCN v2.0 Phase 1: per-tenant platform fee rate (null = unchanged, use dedicated setter for explicit set)
        decimal? platformFeeRate = null,
        // #121.1.2: Require phone verification for redemption (default true = backward compat)
        bool loyaltyRequirePhoneVerificationForRedeem = true,
        // R2.1 (2026-09-04): community role eligibility thresholds (defaults = backward compat)
        int? communitySalesmanMinPoints = null,
        int? communityShipperMinPoints = null,
        int? communityRequiredIdentityLevel = null,
        // C3 (2026-09-14): charity donation checkout step (default true = show donation step for Charity carts)
        bool charityDonationEnabled = true,
        // VOICE SERVICE P4: voice call toggle inside chat (default false = opt-in)
        bool voiceCallEnabled = false,
        // CAFE TAKE-AWAY W1: takeaway-first storefront layout (default false = opt-in)
        bool takeawayModeEnabled = false,
        // LIVESTREAM: livestream bán hàng (default false = opt-in)
        bool livestreamEnabled = false,
        // PU2: push "đang live" cho subscriber (default true)
        bool livestreamPushNotify = true,
        // PR1D: Priority network pilot — OPTIONAL param cuối: null = PRESERVE giá trị hiện có
        // (call sites cũ không truyền → không reset flag khi update toggle khác).
        // Service/DTO mới luôn truyền bool explicit.
        bool? priorityEnabled = null,
        // VS1: loại hình quán — null = PRESERVE (sync payload cũ không có field → giữ nguyên,
        // không reset về Generic của tenant đang chọn).
        VenueType? venueType = null,
        // F25: giá catalog đã gồm VAT hay chưa — null = PRESERVE (call sites cũ không truyền).
        bool? priceIncludesVat = null)
    {
        QR_TableNumber_Enabled = qrTableNumber;
        Kitchen_Workflow_Enabled = kitchenWorkflow;
        Voice_Note_Enabled = voiceNote;
        Voice_Call_Enabled = voiceCallEnabled;
        Takeaway_Mode_Enabled = takeawayModeEnabled;
        Livestream_Enabled = livestreamEnabled;
        Livestream_PushNotify = livestreamPushNotify;
        Loyalty_Program_Enabled = loyaltyProgram;
        Accounting_Sync_Enabled = accountingSync;
        EInvoice_Auto_Export_Enabled = einvoiceAutoExport;
        VAT_Display_Enabled = vatDisplay;
        Price_Validation_Enabled = priceValidation;
        Campaign_Section_Enabled = campaignSection;
        VibeShowcase_Section_Enabled = vibeShowcaseSection;
        GoogleMap_Section_Enabled = googleMapSection;
        SocialHub_Section_Enabled = socialHubSection;
        AIChat_Enabled = aiChat;
        Home_CampaignSection_Enabled = homeCampaignSection;
        Home_StoreSection_Enabled = homeStoreSection;
        Home_FeaturedSection_Enabled = homeFeaturedSection;
        Home_SocialHub_Enabled = homeSocialHub;
        PollingIntervalSeconds = Math.Clamp(pollingIntervalSeconds, 5, 120);
        // Loyalty-C WS-A
        Loyalty_PointsRate = Math.Clamp(loyaltyPointsRate, 0m, 1m); // 0-100% (1.0 = 100% of order total)
        Loyalty_MinPointsPerOrder = Math.Max(0, loyaltyMinPointsPerOrder);
        Loyalty_MaxPointsPerOrder = loyaltyMaxPointsPerOrder;
        Loyalty_AwardOnAllOrders = loyaltyAwardOnAllOrders;
        // Loyalty-C WS-C
        Notify_MissionCompleted = notifyMissionCompleted;
        Notify_BirthdayBonus = notifyBirthdayBonus;
        Notify_RedemptionFulfilled = notifyRedemptionFulfilled;
        Notify_RedemptionCancelled = notifyRedemptionCancelled;
        Notify_VoucherExpiringSoon = notifyVoucherExpiringSoon;
        VoucherExpiryNotifyHours = Math.Clamp(voucherExpiryNotifyHours, 1, 168); // 1h - 7 days
        // VALCN v2.0 Phase 1
        if (platformFeeRate.HasValue)
            PlatformFeeRate = Math.Clamp(platformFeeRate.Value, 0m, 1m);
        // #121.1.2
        Loyalty_RequirePhoneVerificationForRedeem = loyaltyRequirePhoneVerificationForRedeem;
        // R2.1: community role eligibility (only update if provided — null = keep existing)
        if (communitySalesmanMinPoints.HasValue)
            Community_SalesmanMinPoints = Math.Max(0, communitySalesmanMinPoints.Value);
        if (communityShipperMinPoints.HasValue)
            Community_ShipperMinPoints = Math.Max(0, communityShipperMinPoints.Value);
        if (communityRequiredIdentityLevel.HasValue)
            Community_RequiredIdentityLevel = Math.Clamp(communityRequiredIdentityLevel.Value, 0, 3);
        // C3 (2026-09-14)
        Charity_Donation_Enabled = charityDonationEnabled;
        // PR1D: null = preserve — tuyệt đối không reset flag khi caller cũ chỉ update toggle khác
        if (priorityEnabled.HasValue)
            Priority_Enabled = priorityEnabled.Value;
        // VS1: null = preserve (cùng semantics priorityEnabled)
        if (venueType.HasValue)
            VenueType = venueType.Value;
        if (priceIncludesVat.HasValue)
            Price_Includes_Vat = priceIncludesVat.Value;
        UpdateAudit();
    }

    /// <summary>PR6A: dedicated setter cho priority mechanism toggles — null = preserve từng flag
    /// độc lập (partial update an toàn: UI/SystemAdmin đổi 1 flag không clobber 4 flag còn lại).</summary>
    public void SetPriorityMechanismToggles(
        bool? checkinBooking,
        bool? checkinNfc,
        bool? checkinGeofencePrompt,
        bool? checkinStaffInitiated,
        bool? staffAssistedOnboarding)
    {
        if (checkinBooking.HasValue) Priority_CheckinBooking_Enabled = checkinBooking.Value;
        if (checkinNfc.HasValue) Priority_CheckinNfc_Enabled = checkinNfc.Value;
        if (checkinGeofencePrompt.HasValue) Priority_CheckinGeofencePrompt_Enabled = checkinGeofencePrompt.Value;
        if (checkinStaffInitiated.HasValue) Priority_CheckinStaffInitiated_Enabled = checkinStaffInitiated.Value;
        if (staffAssistedOnboarding.HasValue) Priority_StaffAssistedOnboarding_Enabled = staffAssistedOnboarding.Value;
        UpdateAudit();
    }

    /// <summary>R2.1: Set community role eligibility thresholds independently (dedicated setter).
    /// Allows Owner to update thresholds without touching other toggles.</summary>
    public void SetCommunityEligibilityThresholds(int salesmanMinPoints, int shipperMinPoints, int requiredIdentityLevel)
    {
        Community_SalesmanMinPoints = Math.Max(0, salesmanMinPoints);
        Community_ShipperMinPoints = Math.Max(0, shipperMinPoints);
        Community_RequiredIdentityLevel = Math.Clamp(requiredIdentityLevel, 0, 3);
        UpdateAudit();
    }

    /// <summary>VALCN v2.0 Phase 1: Set per-tenant PlatformFeeRate (0-1). Null = fallback to global.</summary>
    public void SetPlatformFeeRate(decimal? rate)
    {
        PlatformFeeRate = rate.HasValue ? Math.Clamp(rate.Value, 0m, 1m) : null;
        UpdateAudit();
    }
}
