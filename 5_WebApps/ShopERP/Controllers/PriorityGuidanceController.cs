using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.ShopERP.Modules.Priority;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR4B §4.4: staff guidance endpoint — thin mapping claims→service.
/// Tenant từ `tenant_id` claim (không nhận body override); response không identity fields.
/// includeAi chỉ đổi hành vi khi =true — mọi giá trị khác xử lý deterministic =false.
/// </summary>
[ApiController]
[Route("api/v1/priority/staff")]
[Authorize(Roles = "Owner,Staff")]
public class PriorityGuidanceController(IPriorityGuidanceService guidance) : ControllerBase
{
    private Guid TenantClaim()
        => Guid.TryParse(
            User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value,
            out var t) ? t : Guid.Empty;

    private Guid StaffUserId()
        => Guid.TryParse(
            User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            out var u) ? u : Guid.Empty;

    /// <summary>GET api/v1/priority/staff/sessions/{sessionId}/guidance?includeAi=false</summary>
    [HttpGet("sessions/{sessionId:guid}/guidance")]
    public async Task<IActionResult> Get(Guid sessionId, [FromQuery] bool includeAi, CancellationToken ct)
    {
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty)
            return Unauthorized();

        var r = await guidance.GetForStaffAsync(staff, tenant, sessionId, includeAi, ct);
        if (r.Ok) return Ok(r.Response);

        return r.ErrorCode switch
        {
            "forbidden" or "missing_preference_sharing" or "missing_personalization"
                => StatusCode(403, new { errorCode = r.ErrorCode }),
            "session_invalid" or "tenant_mismatch"
                => NotFound(new { errorCode = r.ErrorCode }),
            "feature_off" => NotFound(new { errorCode = r.ErrorCode }),
            _ => StatusCode(503, new { errorCode = r.ErrorCode ?? "unavailable" })
        };
    }
}
