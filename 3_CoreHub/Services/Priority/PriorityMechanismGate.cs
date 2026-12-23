using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR6A: <see cref="IPriorityMechanismGate"/> implementation — scoped service (theo DbContext lifetime).
/// Global flags đọc từ SystemSettings của context hiện tại: ở Gateway là PG (platform truth),
/// ở ShopERP là bản synced/local — enforcement quyết định ở Gateway-facing surfaces (SRS v2.1 §6).
/// </summary>
public sealed class PriorityMechanismGate : IPriorityMechanismGate
{
    private readonly IVanAnDbContext _db;
    private readonly IShopFeatureSettingsService _tenantSettings;
    private readonly IMemoryCache _cache;

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    /// <summary>D-TGL3: default states khi chưa có SystemSetting row / tenant chưa set.</summary>
    private static readonly IReadOnlyDictionary<PriorityMechanism, bool> GlobalDefaults =
        new Dictionary<PriorityMechanism, bool>
        {
            [PriorityMechanism.Subscription] = false,
            [PriorityMechanism.VipTicket] = false,
            [PriorityMechanism.StaffAssistedOnboarding] = false,
            [PriorityMechanism.CheckinBooking] = true,
            [PriorityMechanism.CheckinNfc] = true,
            [PriorityMechanism.CheckinGeofencePrompt] = true,
            [PriorityMechanism.CheckinStaffInitiated] = false,
        };

    private static readonly IReadOnlyDictionary<PriorityMechanism, bool> TenantDefaults =
        new Dictionary<PriorityMechanism, bool>
        {
            [PriorityMechanism.StaffAssistedOnboarding] = false,
            [PriorityMechanism.CheckinBooking] = true,
            [PriorityMechanism.CheckinNfc] = true,
            [PriorityMechanism.CheckinGeofencePrompt] = false,
            [PriorityMechanism.CheckinStaffInitiated] = false,
        };

    /// <summary>Mechanisms platform-level — chỉ global gate, tenant toggle không tồn tại.</summary>
    private static readonly ISet<PriorityMechanism> PlatformLevel = new HashSet<PriorityMechanism>
    {
        PriorityMechanism.Subscription,
        PriorityMechanism.VipTicket,
    };

    public PriorityMechanismGate(
        IVanAnDbContext db,
        IShopFeatureSettingsService tenantSettings,
        IMemoryCache cache)
    {
        _db = db;
        _tenantSettings = tenantSettings;
        _cache = cache;
    }

    private static string SettingKey(PriorityMechanism mechanism) => $"Priority:Global:{mechanism}:Enabled";

    public async Task<bool> IsActiveAsync(PriorityMechanism mechanism, Guid? tenantId = null, CancellationToken ct = default)
    {
        bool isPlatform = PlatformLevel.Contains(mechanism);
        string cacheKey = isPlatform
            ? $"prmg:{mechanism}"
            : $"prmg:{mechanism}:{tenantId}";
        if (_cache.TryGetValue(cacheKey, out bool cached))
            return cached;

        var (globalEnabled, _, _) = await ReadGlobalAsync(mechanism, ct);
        bool active = globalEnabled;

        if (!isPlatform && globalEnabled)
        {
            if (tenantId is null || tenantId == Guid.Empty)
            {
                active = false; // tenant-scoped mechanism không có tenant context → fail-closed
            }
            else
            {
                var dto = await _tenantSettings.GetSettingsAsync(tenantId.Value, ct);
                bool? tenantFlag = mechanism switch
                {
                    PriorityMechanism.CheckinBooking => dto.Priority_CheckinBooking_Enabled,
                    PriorityMechanism.CheckinNfc => dto.Priority_CheckinNfc_Enabled,
                    PriorityMechanism.CheckinGeofencePrompt => dto.Priority_CheckinGeofencePrompt_Enabled,
                    PriorityMechanism.CheckinStaffInitiated => dto.Priority_CheckinStaffInitiated_Enabled,
                    PriorityMechanism.StaffAssistedOnboarding => dto.Priority_StaffAssistedOnboarding_Enabled,
                    _ => null,
                };
                active = tenantFlag ?? TenantDefaults.GetValueOrDefault(mechanism, false);
            }
        }

        _cache.Set(cacheKey, active, CacheTtl);
        return active;
    }

    public async Task<IReadOnlyList<PriorityMechanismStateDto>> GetStatesAsync(Guid? tenantId = null, CancellationToken ct = default)
    {
        // đọc 1 query toàn bộ global rows
        var keys = Enum.GetValues<PriorityMechanism>().Select(SettingKey).ToList();
        var rows = await _db.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToListAsync(ct);
        var byKey = rows.ToDictionary(s => s.Key, s => s);

        ShopFeatureSettingsDto? tenantDto = null;
        if (tenantId is not null && tenantId != Guid.Empty)
            tenantDto = await _tenantSettings.GetSettingsAsync(tenantId.Value, ct);

        var result = new List<PriorityMechanismStateDto>();
        foreach (var mechanism in Enum.GetValues<PriorityMechanism>())
        {
            bool isPlatform = PlatformLevel.Contains(mechanism);
            bool globalDefault = GlobalDefaults[mechanism];
            bool tenantDefault = TenantDefaults.GetValueOrDefault(mechanism, false);

            bool globalEnabled = globalDefault;
            bool globalIsDefault = true;
            DateTime? updatedAt = null;
            Guid? updatedBy = null;
            if (byKey.TryGetValue(SettingKey(mechanism), out var row))
            {
                globalEnabled = row.Value == "true";
                globalIsDefault = false;
                updatedAt = row.UpdatedAt;
                updatedBy = row.UpdatedBy;
            }

            bool? tenantEnabled = null;
            if (!isPlatform && tenantDto is not null)
            {
                tenantEnabled = mechanism switch
                {
                    PriorityMechanism.CheckinBooking => tenantDto.Priority_CheckinBooking_Enabled,
                    PriorityMechanism.CheckinNfc => tenantDto.Priority_CheckinNfc_Enabled,
                    PriorityMechanism.CheckinGeofencePrompt => tenantDto.Priority_CheckinGeofencePrompt_Enabled,
                    PriorityMechanism.CheckinStaffInitiated => tenantDto.Priority_CheckinStaffInitiated_Enabled,
                    PriorityMechanism.StaffAssistedOnboarding => tenantDto.Priority_StaffAssistedOnboarding_Enabled,
                    _ => null,
                };
            }

            bool effective = globalEnabled && (isPlatform || (tenantEnabled ?? tenantDefault));

            result.Add(new PriorityMechanismStateDto(
                mechanism, isPlatform, globalEnabled, globalIsDefault,
                tenantEnabled, tenantDefault, effective, updatedAt, updatedBy));
        }
        return result;
    }

    public async Task SetGlobalAsync(PriorityMechanism mechanism, bool enabled, Guid updatedBy, CancellationToken ct = default)
    {
        string key = SettingKey(mechanism);
        string value = enabled ? "true" : "false";

        var setting = await _db.SystemSettings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Key == key, ct);

        if (setting is null)
        {
            // platform-global: TenantId.Empty theo precedent FeatureFlagService
            setting = new SystemSetting(new TenantId(Guid.Empty), key, value, updatedBy);
            _db.SystemSettings.Add(setting);
        }
        else
        {
            setting.Update(value, updatedBy);
        }
        await _db.SaveChangesAsync(ct);

        _cache.Remove($"prmg:{mechanism}");
        // tenant-scoped entries có dạng prmg:{mech}:{tenant} — không enumerate được với
        // IMemoryCache thuần; chấp nhận tối đa 30s propagation cho tenant entries (AC-2.1.8 cho phép).
    }

    private async Task<(bool Enabled, DateTime? UpdatedAt, Guid? UpdatedBy)> ReadGlobalAsync(PriorityMechanism mechanism, CancellationToken ct)
    {
        string key = SettingKey(mechanism);
        var row = await _db.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row is null)
            return (GlobalDefaults[mechanism], null, null);
        return (row.Value == "true", row.UpdatedAt, row.UpdatedBy);
    }
}
