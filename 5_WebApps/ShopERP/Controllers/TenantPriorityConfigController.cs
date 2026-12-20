using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR2D (VanAn Priority service fee): owner API cho cấu hình phí ưu tiên.
/// Canonical store = ShopERP SQLite (tenant-scoped, SRS §5.4). POST append row mới
/// (version chain — không sửa row cũ); outbox "PriorityConfigChanged" được enqueue
/// atomic bên trong TenantPriorityConfigService → up-sync sang Gateway PG replica.
/// FEE-CEILING-GUARD: percent ≤ 10%, fixed ≤ 1.000.000đ — domain Create enforce.
/// </summary>
[ApiController]
[Route("api/tenants/{tenantId:guid}/priority-config")]
[Authorize]
public class TenantPriorityConfigController(
    ITenantPriorityConfigService configService,
    VanAn.CoreHub.Infrastructure.IVanAnDbContext db,
    ILogger<TenantPriorityConfigController> logger) : ControllerBase
{
    /// <summary>Current effective config + lịch sử version (audit UI).</summary>
    [HttpGet]
    public async Task<ActionResult<object>> GetConfig(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        var tenantIdObj = new TenantId(tenantId);

        var current = await configService.ResolveConfigAsync(tenantIdObj, DateTime.UtcNow, ct);
        var history = await db.TenantPriorityConfigs
            .Where(c => c.TenantId == tenantIdObj)
            .OrderByDescending(c => c.Version)
            .Select(c => new
            {
                c.Id, c.Version, mode = c.ServiceFeeMode.ToString(),
                c.ServiceFeePercent, c.ServiceFeeFixedVnd,
                c.EffectiveFrom, c.EffectiveTo, c.Reason, c.ChangedByUserId, c.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(new
        {
            current = current is null ? null : new
            {
                current.Id, current.Version, mode = current.ServiceFeeMode.ToString(),
                current.ServiceFeePercent, current.ServiceFeeFixedVnd,
                current.EffectiveFrom, current.EffectiveTo
            },
            history
        });
    }

    /// <summary>Request body cho POST — EffectiveFrom mặc định = now (UTC) nếu client không gửi.</summary>
    public sealed record UpsertPriorityConfigRequest(
        string Mode,
        decimal? ServiceFeePercent,
        decimal? ServiceFeeFixedVnd,
        DateTime? EffectiveFrom,
        string? Reason);

    /// <summary>
    /// Append version mới — đóng row đang open (EffectiveTo = new.EffectiveFrom) +
    /// outbox up-sync atomic trong cùng SaveChanges (xem service).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<object>> UpsertConfig(
        Guid tenantId, [FromBody] UpsertPriorityConfigRequest req, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        if (req is null || string.IsNullOrWhiteSpace(req.Mode))
            return BadRequest(new { error = "mode required" });
        if (!Enum.TryParse<ServiceFeeMode>(req.Mode, ignoreCase: true, out var mode))
            return BadRequest(new { error = $"invalid mode '{req.Mode}' — None|PercentOfOrder|FixedPerVisit|FixedPerOrder" });

        try
        {
            var next = await configService.UpsertConfigAsync(
                new TenantId(tenantId), mode, req.ServiceFeePercent, req.ServiceFeeFixedVnd,
                req.EffectiveFrom ?? DateTime.UtcNow, req.Reason, GetUserIdFromContext(), ct);

            logger.LogInformation("Priority config upserted: tenant={TenantId} v{Version} mode={Mode} by {UserId}",
                tenantId, next.Version, next.ServiceFeeMode, GetUserIdFromContext());

            return Ok(new
            {
                next.Id, next.Version, mode = next.ServiceFeeMode.ToString(),
                next.ServiceFeePercent, next.ServiceFeeFixedVnd,
                next.EffectiveFrom, next.EffectiveTo, next.Reason
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>TenantId claim (staff auth) phải khớp route — sysadmin/impersonation không có claim → allow.</summary>
    private bool IsTenantAuthorized(Guid tenantId)
    {
        var raw = User.FindFirst("TenantId")?.Value;
        return !Guid.TryParse(raw, out var tid) || tid == tenantId;
    }

    private Guid? GetUserIdFromContext()
    {
        // Staff auth: "sub"/"nameidentifier" claim = DemoUser.Id (Guid).
        var raw = User.FindFirst("sub")?.Value
                  ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
