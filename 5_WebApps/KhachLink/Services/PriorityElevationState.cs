using System.Collections.Concurrent;
using Microsoft.JSInterop;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services.Http;

namespace VanAn.KhachLink.Services;

/// <summary>
/// PR2C §3.6: scoped elevation cache (30–60s) — tránh gọi experience API lặp mỗi
/// component. KHÔNG persist eligibility vào localStorage (truth = server; chỉ cache
/// in-memory tạm). Invalidate sau check-in/checkout/priority-mode change.
/// API fail transient → HttpStatus=0 → caller giữ neutral (không nhầm eligible).
/// API 401 → IsAuthenticated=false; KHÔNG logout ở đây — auth flow hiện có quyết định.
/// </summary>
public interface IPriorityElevationState
{
    Task<PriorityElevationInfo> GetStateAsync(
        Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default);
    void Invalidate();
}

public sealed class PriorityElevationState(
    PriorityExperienceHttpService http,
    IJSRuntime js,
    ILogger<PriorityElevationState> logger) : IPriorityElevationState
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(45);
    private readonly ConcurrentDictionary<string, (PriorityElevationInfo Info, DateTime ExpiresAtUtc)> _cache = new();

    public async Task<PriorityElevationInfo> GetStateAsync(
        Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
    {
        var key = tenantId?.ToString("N") ?? "_";
        var now = DateTime.UtcNow;
        if (!forceRefresh
            && _cache.TryGetValue(key, out var entry)
            && entry.ExpiresAtUtc > now)
        {
            return entry.Info;
        }

        var info = await ResolveAsync(tenantId, ct);
        // Chỉ cache kết quả có nghĩa; transport fail (status 0) cache ngắn hơn để retry nhanh.
        var ttl = info.HttpStatus == 0 ? TimeSpan.FromSeconds(10) : CacheTtl;
        _cache[key] = (info, now + ttl);
        return info;
    }

    public void Invalidate() => _cache.Clear();

    private async Task<PriorityElevationInfo> ResolveAsync(Guid? tenantId, CancellationToken ct)
    {
        string? token = null;
        try
        {
            token = await js.InvokeAsync<string?>("localStorage.getItem", ct, "customer_token");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // JS chưa sẵn sàng (SSR/prerender edge) → coi như chưa login.
            logger.LogDebug(ex, "Elevation state: localStorage read failed");
        }
        if (string.IsNullOrWhiteSpace(token))
            return new PriorityElevationInfo(false, 0, null);

        var resp = await http.GetExperienceAsync(token, tenantId, ct);
        // 401/403 → token vấn đề: authenticated=false nhưng không xóa session ở đây.
        var authenticated = resp.StatusCode is not 401 and not 403;
        return new PriorityElevationInfo(authenticated, resp.StatusCode, resp.Value);
    }
}
