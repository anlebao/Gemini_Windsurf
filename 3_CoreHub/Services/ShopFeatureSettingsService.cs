using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Services;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Implementation of <see cref="IShopFeatureSettingsService"/>.
/// Reads/writes <see cref="ShopFeatureSettingsEntity"/> per tenant via <see cref="IVanAnDbContext"/>.
/// </summary>
public class ShopFeatureSettingsService : IShopFeatureSettingsService
{
    private readonly IVanAnDbContext _context;
    private readonly ILogger<ShopFeatureSettingsService> _logger;
    private readonly IOutboxRepository? _outboxRepository;

    private static readonly JsonSerializerOptions SyncJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public ShopFeatureSettingsService(
        IVanAnDbContext context,
        ILogger<ShopFeatureSettingsService> logger,
        IOutboxRepository? outboxRepository = null)
    {
        _context = context;
        _logger = logger;
        _outboxRepository = outboxRepository;
    }

    public async Task<ShopFeatureSettingsDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default)
    {
        ShopFeatureSettingsEntity? entity = await GetEntityAsync(tenantId, ct);
        if (entity == null)
        {
            // Return defaults without creating — creation happens on first Update
            return new ShopFeatureSettingsDto();
        }
        return ToDto(entity);
    }

    public async Task<ShopFeatureSettingsDto> UpdateSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
    {
        ShopFeatureSettingsEntity entity = await UpsertCoreAsync(tenantId, settings, ct);

        // #185-3: enqueue SQLite→PG sync event in the SAME transaction — NatsSyncWorker
        // publishes "vanan.shoperp.shop.feature.settings.changed" → Gateway DataSyncSubscriber
        // upserts the PG row. On Gateway the same call enqueues into the PG outbox and is
        // published as "vanan.cloud.*" (no subscriber — harmless).
        await EnqueueSyncEventAsync(tenantId, settings, ct);

        await _context.SaveChangesAsync(ct);
        _logger.LogInformation("Updated shop feature settings for tenant {TenantId}", tenantId);
        return ToDto(entity);
    }

    /// <inheritdoc />
    public async Task<ShopFeatureSettingsDto> UpsertSyncedSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
    {
        // #185-3: apply a settings payload received via the sync event — no re-publish
        // (the event already came from the authoritative ShopERP copy).
        ShopFeatureSettingsEntity entity = await UpsertCoreAsync(tenantId, settings, ct);
        await _context.SaveChangesAsync(ct);
        _logger.LogInformation("Upserted synced shop feature settings for tenant {TenantId}", tenantId);
        return ToDto(entity);
    }

    private async Task<ShopFeatureSettingsEntity> UpsertCoreAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct)
    {
        ShopFeatureSettingsEntity? entity = await GetEntityAsync(tenantId, ct);
        if (entity == null)
        {
            // Create new — TenantId set via BaseEntity constructor
            entity = new ShopFeatureSettingsEntity(new TenantId(tenantId));
            _context.ShopFeatureSettings.Add(entity);
        }

        entity.UpdateToggles(
            settings.QR_TableNumber_Enabled,
            settings.Kitchen_Workflow_Enabled,
            settings.Voice_Note_Enabled,
            settings.Loyalty_Program_Enabled,
            settings.Accounting_Sync_Enabled,
            settings.EInvoice_Auto_Export_Enabled,
            settings.PollingIntervalSeconds,
            settings.VAT_Display_Enabled,
            settings.Price_Validation_Enabled,
            settings.Campaign_Section_Enabled,
            settings.VibeShowcase_Section_Enabled,
            settings.GoogleMap_Section_Enabled,
            settings.SocialHub_Section_Enabled,
            settings.AIChat_Enabled,
            // #100: KhachLink Home section toggles
            settings.Home_CampaignSection_Enabled,
            settings.Home_StoreSection_Enabled,
            settings.Home_FeaturedSection_Enabled,
            settings.Home_SocialHub_Enabled,
            // Loyalty-C WS-A: loyalty formula
            settings.Loyalty_PointsRate,
            settings.Loyalty_MinPointsPerOrder,
            settings.Loyalty_MaxPointsPerOrder,
            settings.Loyalty_AwardOnAllOrders,
            // Loyalty-C WS-C: notification rules
            settings.Notify_MissionCompleted,
            settings.Notify_BirthdayBonus,
            settings.Notify_RedemptionFulfilled,
            settings.Notify_RedemptionCancelled,
            settings.Notify_VoucherExpiringSoon,
            settings.VoucherExpiryNotifyHours,
            // VALCN v2.0 Phase 1
            settings.PlatformFeeRate,
            // #121.1.2
            settings.Loyalty_RequirePhoneVerificationForRedeem,
            // R2.1 (2026-09-04): community role eligibility thresholds
            settings.Community_SalesmanMinPoints,
            settings.Community_ShipperMinPoints,
            settings.Community_RequiredIdentityLevel,
            // C3 (2026-09-14): charity donation checkout step
            settings.Charity_Donation_Enabled,
            // VOICE SERVICE P4: voice call toggle inside chat
            settings.Voice_Call_Enabled,
            // CAFE TAKE-AWAY W1: takeaway-first storefront layout
            settings.Takeaway_Mode_Enabled,
            // LIVESTREAM: livestream bán hàng
            settings.Livestream_Enabled,
            // PU2: push "đang live" cho subscriber
            settings.Livestream_PushNotify,
            // PR1D: Priority network pilot — DTO non-null bool → luôn truyền explicit
            priorityEnabled: settings.Priority_Enabled,
            // VS1: loại hình quán — DTO non-null enum → luôn truyền explicit
            venueType: settings.VenueType,
            // F25: giá catalog gross/net — DTO non-null bool → luôn truyền explicit
            priceIncludesVat: settings.Price_Includes_Vat);

        // PR6A: priority mechanism toggles — dedicated setter, null-preserve per flag.
        // Chạy cả sync path (UpsertSyncedSettingsAsync) lẫn UI update path: DTO nullable,
        // payload cũ thiếu field → null → preserve giá trị hiện có thay vì reset.
        entity.SetPriorityMechanismToggles(
            settings.Priority_CheckinBooking_Enabled,
            settings.Priority_CheckinNfc_Enabled,
            settings.Priority_CheckinGeofencePrompt_Enabled,
            settings.Priority_CheckinStaffInitiated_Enabled,
            settings.Priority_StaffAssistedOnboarding_Enabled);

        return entity;
    }

    private async Task EnqueueSyncEventAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct)
    {
        if (_outboxRepository == null) return;
        // TenantId travels inside the payload (same convention as order.* sync events) —
        // NatsSyncWorker publishes EventData verbatim; the subscriber extracts tenantId
        // to set tenant context before upserting.
        string payload = JsonSerializer.Serialize(
            new { tenantId, settings }, SyncJsonOptions);
        await _outboxRepository.EnqueueAsync(
            new OutboxEvent(new TenantId(tenantId), new ElectronicInvoiceId(Guid.Empty),
                EventTypes.ShopFeatureSettingsChanged, payload), ct);
    }

    public async Task<bool> IsEnabledAsync(Guid tenantId, string toggleName, CancellationToken ct = default)
    {
        ShopFeatureSettingsDto settings = await GetSettingsAsync(tenantId, ct);
        bool? known = toggleName switch
        {
            nameof(ShopFeatureSettingsDto.QR_TableNumber_Enabled) => settings.QR_TableNumber_Enabled,
            nameof(ShopFeatureSettingsDto.Kitchen_Workflow_Enabled) => settings.Kitchen_Workflow_Enabled,
            nameof(ShopFeatureSettingsDto.Voice_Note_Enabled) => settings.Voice_Note_Enabled,
            nameof(ShopFeatureSettingsDto.Voice_Call_Enabled) => settings.Voice_Call_Enabled,
            nameof(ShopFeatureSettingsDto.Takeaway_Mode_Enabled) => settings.Takeaway_Mode_Enabled,
            nameof(ShopFeatureSettingsDto.Livestream_Enabled) => settings.Livestream_Enabled,
            nameof(ShopFeatureSettingsDto.Livestream_PushNotify) => settings.Livestream_PushNotify,
            nameof(ShopFeatureSettingsDto.Loyalty_Program_Enabled) => settings.Loyalty_Program_Enabled,
            nameof(ShopFeatureSettingsDto.Accounting_Sync_Enabled) => settings.Accounting_Sync_Enabled,
            nameof(ShopFeatureSettingsDto.EInvoice_Auto_Export_Enabled) => settings.EInvoice_Auto_Export_Enabled,
            nameof(ShopFeatureSettingsDto.VAT_Display_Enabled) => settings.VAT_Display_Enabled,
            nameof(ShopFeatureSettingsDto.Price_Includes_Vat) => settings.Price_Includes_Vat,
            nameof(ShopFeatureSettingsDto.Price_Validation_Enabled) => settings.Price_Validation_Enabled,
            nameof(ShopFeatureSettingsDto.Campaign_Section_Enabled) => settings.Campaign_Section_Enabled,
            nameof(ShopFeatureSettingsDto.VibeShowcase_Section_Enabled) => settings.VibeShowcase_Section_Enabled,
            nameof(ShopFeatureSettingsDto.GoogleMap_Section_Enabled) => settings.GoogleMap_Section_Enabled,
            nameof(ShopFeatureSettingsDto.SocialHub_Section_Enabled) => settings.SocialHub_Section_Enabled,
            nameof(ShopFeatureSettingsDto.AIChat_Enabled) => settings.AIChat_Enabled,
            nameof(ShopFeatureSettingsDto.Home_CampaignSection_Enabled) => settings.Home_CampaignSection_Enabled,
            nameof(ShopFeatureSettingsDto.Home_StoreSection_Enabled) => settings.Home_StoreSection_Enabled,
            nameof(ShopFeatureSettingsDto.Home_FeaturedSection_Enabled) => settings.Home_FeaturedSection_Enabled,
            nameof(ShopFeatureSettingsDto.Home_SocialHub_Enabled) => settings.Home_SocialHub_Enabled,
            nameof(ShopFeatureSettingsDto.Loyalty_AwardOnAllOrders) => settings.Loyalty_AwardOnAllOrders,
            nameof(ShopFeatureSettingsDto.Notify_MissionCompleted) => settings.Notify_MissionCompleted,
            nameof(ShopFeatureSettingsDto.Notify_BirthdayBonus) => settings.Notify_BirthdayBonus,
            nameof(ShopFeatureSettingsDto.Notify_RedemptionFulfilled) => settings.Notify_RedemptionFulfilled,
            nameof(ShopFeatureSettingsDto.Notify_RedemptionCancelled) => settings.Notify_RedemptionCancelled,
            nameof(ShopFeatureSettingsDto.Notify_VoucherExpiringSoon) => settings.Notify_VoucherExpiringSoon,
            nameof(ShopFeatureSettingsDto.Charity_Donation_Enabled) => settings.Charity_Donation_Enabled,
            nameof(ShopFeatureSettingsDto.Priority_Enabled) => settings.Priority_Enabled,
            _ => (bool?)null
        };
        if (known.HasValue)
        {
            return known.Value;
        }

        // Ops-managed per-tenant flags (W2 accounting engine: AccrualReceivableJE,
        // AccountMappingEnabled — không lộ trong settings DTO/UI). Đọc từ SystemSetting
        // key "ShopFeature:{tenantId}:{toggleName}", Value "true" = ON; thiếu row = OFF.
        // Precedent: BackgroundServiceToggleService (runtime toggle, no restart/migration).
        string settingKey = $"ShopFeature:{tenantId}:{toggleName}";
        string? value = await _context.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Key == settingKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return value == "true";
    }

    /// <inheritdoc />
    public async Task SetToggleAsync(Guid tenantId, string toggleName, bool enabled, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toggleName))
            throw new ArgumentException("toggleName cannot be empty", nameof(toggleName));

        string settingKey = $"ShopFeature:{tenantId}:{toggleName}";
        string value = enabled ? "true" : "false";

        // UPDATE theo Key — KHÔNG qua entity/Id: các flag rows được insert bằng SQL trước đây
        // có Id/TenantId GUID lowercase trong khi EF bind Guid UPPERCASE → UPDATE-by-Id
        // match 0 rows → DbUpdateConcurrencyException (fail trên tenant An Tâm 2026-11-03).
        int updated = await _context.SystemSettings
            .IgnoreQueryFilters()
            .Where(s => s.Key == settingKey)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Value, value)
                .SetProperty(e => e.UpdatedAt, _ => (DateTime?)DateTime.UtcNow), ct);

        if (updated == 0)
        {
            try
            {
                // Convention Sprint 7: ops flag là global setting → TenantId = Guid.Empty sentinel.
                _context.SystemSettings.Add(
                    new VanAn.Shared.Domain.Aggregates.SystemSettingAggregate.SystemSetting(
                        new TenantId(Guid.Empty), settingKey, value));
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Race insert song song → retry update theo Key.
                foreach (var e in ((Microsoft.EntityFrameworkCore.DbContext)_context).ChangeTracker
                    .Entries<VanAn.Shared.Domain.Aggregates.SystemSettingAggregate.SystemSetting>())
                    e.State = EntityState.Detached;
                await _context.SystemSettings
                    .IgnoreQueryFilters()
                    .Where(s => s.Key == settingKey)
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.Value, value), ct);
            }
        }
        _logger.LogInformation("Set feature toggle {Key} = {Value}", settingKey, value);
    }

    private async Task<ShopFeatureSettingsEntity?> GetEntityAsync(Guid tenantId, CancellationToken ct)
    {
        // Use IgnoreQueryFilters to find by raw TenantId (since the entity is tenant-scoped)
        // Pattern #1: use direct TenantId comparison, NOT .Value accessor (EF Core applies TenantIdConverter)
        var tid = new TenantId(tenantId);
        return await _context.ShopFeatureSettings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == tid, ct);
    }

    private static ShopFeatureSettingsDto ToDto(ShopFeatureSettingsEntity entity) => new()
    {
        QR_TableNumber_Enabled = entity.QR_TableNumber_Enabled,
        Kitchen_Workflow_Enabled = entity.Kitchen_Workflow_Enabled,
        Voice_Note_Enabled = entity.Voice_Note_Enabled,
        Voice_Call_Enabled = entity.Voice_Call_Enabled,
        Takeaway_Mode_Enabled = entity.Takeaway_Mode_Enabled,
        Livestream_Enabled = entity.Livestream_Enabled,
        Livestream_PushNotify = entity.Livestream_PushNotify,
        Loyalty_Program_Enabled = entity.Loyalty_Program_Enabled,
        Accounting_Sync_Enabled = entity.Accounting_Sync_Enabled,
        EInvoice_Auto_Export_Enabled = entity.EInvoice_Auto_Export_Enabled,
        VAT_Display_Enabled = entity.VAT_Display_Enabled,
        Price_Includes_Vat = entity.Price_Includes_Vat,
        Price_Validation_Enabled = entity.Price_Validation_Enabled,
        PollingIntervalSeconds = entity.PollingIntervalSeconds,
        // VALCN v2.0 Phase 1
        PlatformFeeRate = entity.PlatformFeeRate,
        Campaign_Section_Enabled = entity.Campaign_Section_Enabled,
        VibeShowcase_Section_Enabled = entity.VibeShowcase_Section_Enabled,
        GoogleMap_Section_Enabled = entity.GoogleMap_Section_Enabled,
        SocialHub_Section_Enabled = entity.SocialHub_Section_Enabled,
        AIChat_Enabled = entity.AIChat_Enabled,
        // #100: KhachLink Home section toggles
        Home_CampaignSection_Enabled = entity.Home_CampaignSection_Enabled,
        Home_StoreSection_Enabled = entity.Home_StoreSection_Enabled,
        Home_FeaturedSection_Enabled = entity.Home_FeaturedSection_Enabled,
        Home_SocialHub_Enabled = entity.Home_SocialHub_Enabled,
        // Loyalty-C WS-A
        Loyalty_PointsRate = entity.Loyalty_PointsRate,
        Loyalty_MinPointsPerOrder = entity.Loyalty_MinPointsPerOrder,
        Loyalty_MaxPointsPerOrder = entity.Loyalty_MaxPointsPerOrder,
        Loyalty_AwardOnAllOrders = entity.Loyalty_AwardOnAllOrders,
        // Loyalty-C WS-C
        Notify_MissionCompleted = entity.Notify_MissionCompleted,
        Notify_BirthdayBonus = entity.Notify_BirthdayBonus,
        Notify_RedemptionFulfilled = entity.Notify_RedemptionFulfilled,
        Notify_RedemptionCancelled = entity.Notify_RedemptionCancelled,
        Notify_VoucherExpiringSoon = entity.Notify_VoucherExpiringSoon,
        VoucherExpiryNotifyHours = entity.VoucherExpiryNotifyHours,
        // #121.1.2
        Loyalty_RequirePhoneVerificationForRedeem = entity.Loyalty_RequirePhoneVerificationForRedeem,
        // R2.1 (2026-09-04): community role eligibility thresholds
        Community_SalesmanMinPoints = entity.Community_SalesmanMinPoints,
        Community_ShipperMinPoints = entity.Community_ShipperMinPoints,
        Community_RequiredIdentityLevel = entity.Community_RequiredIdentityLevel,
        // C3 (2026-09-14): charity donation checkout step
        Charity_Donation_Enabled = entity.Charity_Donation_Enabled,
        // PR1D: null coalesce → false (null = OFF for legacy rows)
        Priority_Enabled = entity.Priority_Enabled == true,
        // VS1: non-nullable entity column, default Generic
        VenueType = entity.VenueType,
        // PR6A: nullable pass-through — null = chưa set (gate coalesce D-TGL3 default)
        Priority_CheckinBooking_Enabled = entity.Priority_CheckinBooking_Enabled,
        Priority_CheckinNfc_Enabled = entity.Priority_CheckinNfc_Enabled,
        Priority_CheckinGeofencePrompt_Enabled = entity.Priority_CheckinGeofencePrompt_Enabled,
        Priority_CheckinStaffInitiated_Enabled = entity.Priority_CheckinStaffInitiated_Enabled,
        Priority_StaffAssistedOnboarding_Enabled = entity.Priority_StaffAssistedOnboarding_Enabled
    };
}
