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
    ILogger<TenantPriorityConfigController> logger,
    VanAn.Shared.Domain.Common.IMeteringClient? metering = null,
    VanAn.Shared.Domain.Common.IMeteringTenantAttributeResolver? attributeResolver = null) : ControllerBase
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
                c.EffectiveFrom, c.EffectiveTo, c.Reason, c.ChangedByUserId, c.CreatedAt,
                c.VipSiloEnabled, c.VipSiloSettlementPercent
            })
            .ToListAsync(ct);

        return Ok(new
        {
            current = current is null ? null : new
            {
                current.Id, current.Version, mode = current.ServiceFeeMode.ToString(),
                current.ServiceFeePercent, current.ServiceFeeFixedVnd,
                current.EffectiveFrom, current.EffectiveTo,
                current.AccountantConfirmedAt, current.AccountantConfirmedByName,
                current.VipSiloEnabled, current.VipSiloSettlementPercent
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
    public async Task<IActionResult> UpsertConfig(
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
            // PR3A (card §4.3): deny gate priority.membership — ví cạn → 402, trang bị DenyGate che.
            await VanAn.Shared.Domain.Common.MeteringDenyGuard.CheckOrThrowAsync(
                metering, attributeResolver, tenantId, "priority.membership", ct);

            var next = await configService.UpsertConfigAsync(
                new TenantId(tenantId), mode, req.ServiceFeePercent, req.ServiceFeeFixedVnd,
                req.EffectiveFrom ?? DateTime.UtcNow, req.Reason, GetUserIdFromContext(), ct);

            logger.LogInformation("Priority config upserted: tenant={TenantId} v{Version} mode={Mode} by {UserId}",
                tenantId, next.Version, next.ServiceFeeMode, GetUserIdFromContext());

            return Ok(new
            {
                next.Id, next.Version, mode = next.ServiceFeeMode.ToString(),
                next.ServiceFeePercent, next.ServiceFeeFixedVnd,
                next.EffectiveFrom, next.EffectiveTo, next.Reason,
                next.AccountantConfirmedAt
            });
        }
        catch (VanAn.Shared.Domain.Common.MeteringDeniedException ex) { return MeteringDenied(ex); }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>PR3A request body — tên người xác nhận checklist kế toán trưởng (bắt buộc).</summary>
    public sealed record AccountantConfirmRequest(string? ConfirmedByName);

    /// <summary>
    /// PR3A (D-FEE.2 note — blocking gate): owner xác nhận đã chốt cách trình bày
    /// phụ thu trên hóa đơn với kế toán trưởng/đại lý thuế. Fee chỉ thu sau khi confirm.
    /// </summary>
    [HttpPost("accountant-confirm")]
    public async Task<IActionResult> ConfirmAccountant(
        Guid tenantId, [FromBody] AccountantConfirmRequest req, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        if (string.IsNullOrWhiteSpace(req?.ConfirmedByName))
            return BadRequest(new { error = "confirmedByName required — tên người xác nhận." });

        try
        {
            await VanAn.Shared.Domain.Common.MeteringDenyGuard.CheckOrThrowAsync(
                metering, attributeResolver, tenantId, "priority.membership", ct);

            var row = await configService.ConfirmAccountantChecklistAsync(
                new TenantId(tenantId), req.ConfirmedByName, GetUserIdFromContext(), ct);
            return Ok(new { row.Id, row.Version, row.AccountantConfirmedAt, row.AccountantConfirmedByName });
        }
        catch (VanAn.Shared.Domain.Common.MeteringDeniedException ex) { return MeteringDenied(ex); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>PR7B request body — bật/tắt bán gói VIP riêng + % settle (optional).</summary>
    public sealed record VipSiloRequest(bool Enabled, decimal? SettlementPercent);

    /// <summary>
    /// PR7B (SRS v2.3 §4.2): owner opt-in VIP Silo mode — tenant tự tạo gói riêng.
    /// In-place version hiện tại; sync sang PG replica cho resolver + plan-buy path.
    /// </summary>
    [HttpPost("vip-silo")]
    public async Task<IActionResult> SetVipSilo(
        Guid tenantId, [FromBody] VipSiloRequest req, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        if (req is null) return BadRequest(new { error = "body required" });

        try
        {
            var row = await configService.SetVipSiloAsync(
                new TenantId(tenantId), req.Enabled, req.SettlementPercent, GetUserIdFromContext(), ct);
            logger.LogInformation("VIP silo {State} for tenant {TenantId} v{Version} settle={Settle} by {UserId}",
                req.Enabled ? "enabled" : "disabled", tenantId, row.Version, req.SettlementPercent, GetUserIdFromContext());
            return Ok(new { row.Id, row.Version, row.VipSiloEnabled, row.VipSiloSettlementPercent });
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>PR3A: rút xác nhận — fee ngừng thu trên order mới ngay lập tức.</summary>
    [HttpPost("accountant-unconfirm")]
    public async Task<IActionResult> UnconfirmAccountant(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        if (!IsTenantAuthorized(tenantId)) return Forbid();

        try
        {
            var row = await configService.UnconfirmAccountantChecklistAsync(
                new TenantId(tenantId), GetUserIdFromContext(), ct);
            return Ok(new { row.Id, row.Version, row.AccountantConfirmedAt });
        }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Phí nền tảng deny (rate-card Deny + hết ví) → 402 + hướng nạp.</summary>
    private static IActionResult MeteringDenied(VanAn.Shared.Domain.Common.MeteringDeniedException ex) =>
        new ObjectResult(new { message = ex.Message, serviceCode = ex.ServiceCode })
        { StatusCode = StatusCodes.Status402PaymentRequired };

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
