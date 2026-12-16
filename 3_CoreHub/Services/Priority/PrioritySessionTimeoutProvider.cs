using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR2A (A4/Q2): per-tenant Priority visit-session timeout. Default 240 phút;
/// override pilot qua SystemSetting key <c>Priority:{tenantId}:SessionTimeoutMinutes</c>,
/// clamp hợp lệ 30–720 phút; giá trị invalid → fallback 240 (không ném).
/// Reads .IgnoreQueryFilters() vì key là ops-config tenant-scoped (TenantId=Guid.Empty
/// sentinel trên row — không phải ambient tenant của request).
/// Cache ≤60s để không đọc SystemSettings mỗi check-in (A4).
/// </summary>
public interface IPrioritySessionTimeoutProvider
{
    Task<TimeSpan> GetTimeoutAsync(Guid tenantId, CancellationToken ct);
}

public sealed class PrioritySessionTimeoutProvider(
    IVanAnDbContext db,
    IMemoryCache cache,
    ILogger<PrioritySessionTimeoutProvider>? logger = null) : IPrioritySessionTimeoutProvider
{
    /// <summary>A4: default session timeout khi không có override hợp lệ.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(240);

    public const int MinMinutes = 30;
    public const int MaxMinutes = 720;

    /// <summary>A4: cache tối đa 60s — timeout đổi hiếm, đủ mềm cho pilot ops.</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    public static string SettingKey(Guid tenantId) => $"Priority:{tenantId}:SessionTimeoutMinutes";

    public async Task<TimeSpan> GetTimeoutAsync(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty)
            return DefaultTimeout;

        var cacheKey = $"priority-timeout:{tenantId:N}";
        if (cache.TryGetValue(cacheKey, out TimeSpan cached))
            return cached;

        var timeout = await ResolveAsync(tenantId, ct);
        cache.Set(cacheKey, timeout, CacheTtl);
        return timeout;
    }

    private async Task<TimeSpan> ResolveAsync(Guid tenantId, CancellationToken ct)
    {
        var key = SettingKey(tenantId);
        var setting = await db.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct);

        if (setting is null)
            return DefaultTimeout;

        if (!int.TryParse(setting.Value?.Trim(), out var minutes)
            || minutes < MinMinutes || minutes > MaxMinutes)
        {
            logger?.LogWarning(
                "PrioritySessionTimeoutProvider: invalid override {Key}={Value} — fallback {Default}m",
                key, setting.Value, (int)DefaultTimeout.TotalMinutes);
            return DefaultTimeout;
        }

        return TimeSpan.FromMinutes(minutes);
    }
}
