using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;

namespace VanAn.CoreHub.Services;

/// <summary>
/// VALCN v2.0 feature flag service — copy pattern from BackgroundServiceToggleService.
/// CRITICAL DIFFERENCE: default = false (disabled), not true.
/// Uses IServiceScopeFactory (singleton-safe) + 30s memory cache.
/// </summary>
public class FeatureFlagService : IFeatureFlagService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMemoryCache _cache;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    // Known features — used by GetAllAsync to return full list even if no SystemSetting row exists
    // Sprint 3 EXPANDED: thêm Default field — audit flags default ON (true), VALCN flags default OFF (false)
    private static readonly (string Name, string Display, string Desc, string Phase, bool Default)[] KnownFeatures =
    [
        ("ValcnV2_PlatformFee", "Platform Fee (Marketplace)", "Tính PlatformFeeAmount trên Marketplace orders (Phase 2)", "Phase 2", false),
        // Batch 3: enforcement luôn chạy (D3) — flag chỉ là emergency OFF cho SystemAdmin, default ON.
        ("ValcnV2_LoyaltyBudget", "Loyalty Budget Cap", "Budget cap luôn enforce (default ON, Batch 3) — tắt khẩn cấp qua SystemAdmin", "Phase 3", true),
        // Loyalty Points Integrity (Batch 2): PG ledger single source of truth — default ON.
        // Emergency OFF switch: SystemAdmin tắt → mọi loyalty WRITE bị skip/reject (rollback nhanh).
        ("LoyaltyLedgerV2", "PG Ledger (Loyalty)", "PG ledger = single source of truth cho award/spend/refund (Batch 2, rollback switch)", "Phase 1", true),
        // D-Q1 rollout (2026-10): default ON — verified 4-step reversal is the safety net
        // for completed-order cancel edge cases (custom flows / manual refunds / backfill).
        ("ValcnV2_RefundReversal", "Refund Reversal (UC-06)", "4-step reversal on order cancel (Phase 4, default ON — emergency OFF via toggle)", "Phase 4", true),
        // Sprint 3 EXPANDED: audit toggles — default ON
        ("Audit_Enabled", "Audit Logging (Master)", "Bật/tắt TOÀN BỘ audit logging (mặc định: BẬT)", "Sprint 3", true),
        ("Audit_Accounting", "Audit — Kế toán", "Bút toán + đóng/mở kỳ + điều chỉnh/hoàn逆转 (ghi đồng bộ)", "Sprint 3", true),
        ("Audit_Security", "Audit — Bảo mật", "Đăng nhập thất bại + rate limit + đáng ngờ (ghi async)", "Sprint 3", true),
        ("Audit_KhachLink", "Audit — KhachLink", "Thay đổi profile KhachLink instance (ghi async)", "Sprint 3", true),
        // Livestream legal gate (2026-11-30): kill switch toàn nền tảng — default OFF.
        // Livestream bán hàng thuộc vùng điều tiết nội dung → chỉ mở khi sẵn sàng vận hành.
        ("Livestream_GlobalEnabled", "Livestream (Global)", "Kill switch toàn nền tảng — legal gate, default OFF. OFF = dập mọi create/publish/playback/chat", "Livestream", false),
    ];

    public FeatureFlagService(IServiceScopeFactory scopeFactory, IMemoryCache cache)
    {
        _scopeFactory = scopeFactory;
        _cache = cache;
    }

    public async Task<bool> IsEnabledAsync(string featureName, bool defaultWhenMissing = false, CancellationToken ct = default)
    {
        string cacheKey = $"feat_flag_{featureName}";
        if (_cache.TryGetValue(cacheKey, out bool cached))
            return cached;

        string settingKey = $"Features:Enable{featureName}";
        string? value = null;
        using (var scope = _scopeFactory.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
            var setting = await dbContext.SystemSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == settingKey, ct);
            value = setting?.Value;
        }

        // Sprint 3 EXPANDED: no setting row → dùng defaultWhenMissing (audit ON, VALCN OFF)
        bool enabled = value != null ? value == "true" : defaultWhenMissing;
        _cache.Set(cacheKey, enabled, CacheTtl);
        return enabled;
    }

    public async Task<IReadOnlyList<FeatureFlagDto>> GetAllAsync(CancellationToken ct = default)
    {
        Dictionary<string, string> settings;
        using (var scope = _scopeFactory.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
            settings = await dbContext.SystemSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => s.Key.StartsWith("Features:Enable"))
                .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        }

        return KnownFeatures.Select(f =>
        {
            var v = settings.GetValueOrDefault($"Features:Enable{f.Name}");
            return new FeatureFlagDto(f.Name, f.Display, f.Desc, f.Phase, v != null ? v == "true" : f.Default);
        }).ToList();
    }

    public async Task SetEnabledAsync(string featureName, bool enabled, Guid updatedBy, CancellationToken ct = default)
    {
        string settingKey = $"Features:Enable{featureName}";
        string value = enabled ? "true" : "false";

        using (var scope = _scopeFactory.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
            var setting = await dbContext.SystemSettings
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.Key == settingKey, ct);

            if (setting == null)
            {
                setting = new SystemSetting(new(Guid.Empty), settingKey, value, updatedBy);
                dbContext.SystemSettings.Add(setting);
            }
            else
            {
                setting.Update(value, updatedBy);
            }

            await dbContext.SaveChangesAsync(ct);
        }

        // Invalidate cache
        _cache.Remove($"feat_flag_{featureName}");
    }
}
