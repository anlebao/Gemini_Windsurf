using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.DTOs;
using VanAn.Shared.Services;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Livestream governance API — SystemAdmin only (legal-compliance gate).
/// GET  /api/admin/livestreams/live           — tất cả phiên đang Live (mọi tenant)
/// GET  /api/admin/livestreams/grants         — grant Livestream_Enabled per-tenant
/// PUT  /api/admin/livestreams/grants/{tenantId} — cấp/thu grant (tenant KHÔNG tự bật)
/// POST /api/admin/livestreams/{id}/force-end — cắt stream: Ended + revoke key + chốt phí
///                                              + kick mediamtx path (ngắt publisher + readers)
/// Effective enable = FeatureFlag Livestream_GlobalEnabled (kill switch, /api/admin/feature-flags)
/// AND grant per-tenant ở đây.
/// </summary>
[ApiController]
[Route("api/admin/livestreams")]
[Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class LivestreamAdminController(
    ILivestreamService livestreams,
    ITenantManagementService tenants,
    IShopFeatureSettingsService featureSettings,
    IVanAnDbContext db,
    ILogger<LivestreamAdminController> logger) : ControllerBase
{
    private readonly ILivestreamService _livestreams = livestreams;
    private readonly ITenantManagementService _tenants = tenants;
    private readonly IShopFeatureSettingsService _featureSettings = featureSettings;
    private readonly IVanAnDbContext _db = db;
    private readonly ILogger<LivestreamAdminController> _logger = logger;

    /// <summary>Danh sách mọi phiên đang Live toàn hệ thống — bảng giám sát nội dung.</summary>
    [HttpGet("live")]
    public async Task<ActionResult<IReadOnlyList<LivestreamAdminItem>>> GetLive(CancellationToken ct)
    {
        var items = await _livestreams.ListLiveAllAsync(ct);
        return Ok(items);
    }

    /// <summary>Grant map: mọi tenant Active + Livestream_Enabled hiệu lực.</summary>
    [HttpGet("grants")]
    public async Task<ActionResult<IReadOnlyList<LivestreamGrantItem>>> GetGrants(CancellationToken ct)
    {
        var tenantList = await _tenants.ListTenantsAsync(ct);
        var grants = await _db.ShopFeatureSettings.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.Livestream_Enabled)
            .Select(s => s.TenantId)
            .ToListAsync(ct);
        var granted = grants.Select(t => t.Value).ToHashSet();
        return Ok(tenantList
            .OrderBy(t => t.Name)
            .Select(t => new LivestreamGrantItem(t.Id, t.Name, granted.Contains(t.Id)))
            .ToList());
    }

    /// <summary>Cấp/thu grant — legal gate: hiệu lực cần cả kill-switch global ON.</summary>
    [HttpPut("grants/{tenantId:guid}")]
    public async Task<IActionResult> SetGrant(Guid tenantId, [FromBody] SetLivestreamGrantRequest request, CancellationToken ct)
    {
        var dto = await _featureSettings.GetSettingsAsync(tenantId, ct);
        dto.Livestream_Enabled = request.Enabled;
        await _featureSettings.UpdateSettingsAsync(tenantId, dto, ct);
        _logger.LogInformation("Livestream grant {Enabled} for tenant {TenantId} (SystemAdmin)", request.Enabled, tenantId);
        return Ok(new { success = true, tenantId, enabled = request.Enabled });
    }

    /// <summary>Cắt ngay phiên vi phạm — ngắt cả publisher lẫn viewers, chốt phí tới thời điểm cắt.</summary>
    [HttpPost("{streamId:guid}/force-end")]
    public async Task<IActionResult> ForceEnd(Guid streamId, CancellationToken ct)
    {
        var ok = await _livestreams.ForceEndAsync(streamId, ct);
        if (!ok) return NotFound(new { error = "Phiên live không tồn tại." });
        _logger.LogWarning("Admin force-ended livestream {StreamId}", streamId);
        return Ok(new { success = true, streamId });
    }

    public record SetLivestreamGrantRequest(bool Enabled);
}
