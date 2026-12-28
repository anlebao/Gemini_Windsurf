using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Compliance;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Tenant tự khai hồ sơ pháp lý TMĐT của chính mình (tenant lấy từ JWT, không nhận từ client).
/// Owner-only: hồ sơ pháp lý là trách nhiệm của chủ shop — nhân viên không xem/sửa (menu cũng chỉ
/// hiện cho Owner). HtxMember và GuardDevice cũng có tenant_id nên phải chặn bằng role.
/// </summary>
[ApiController]
[Route("api/v1/tenants/me/legal-profile")]
[Authorize(Policy = "RequireTenantAccess", Roles = AllowedRoles, AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TenantLegalProfileController(
    ITenantLegalComplianceService legalService,
    ITenantProvider tenantProvider) : ControllerBase
{
    public const string AllowedRoles = "Owner";

    [HttpGet]
    public async Task<ActionResult<LegalProfileDto>> Get(CancellationToken ct)
    {
        if (!tenantProvider.HasTenant)
            return Forbid();

        LegalProfileDto? profile = await legalService.GetProfileAsync(tenantProvider.TenantId, IsOwner, ct);
        return profile is null ? NotFound(new { error = "Legal profile not found." }) : Ok(profile);
    }

    [HttpPut]
    public async Task<ActionResult<LegalProfileDto>> Put([FromBody] SaveLegalProfileRequest request, CancellationToken ct)
    {
        if (!tenantProvider.HasTenant)
            return Forbid();

        try
        {
            return Ok(await legalService.SaveProfileAsync(
                tenantProvider.TenantId, request, IsOwner, tenantProvider.CurrentUser, ct));
        }
        catch (LegalValidationException ex) { return BadRequest(new { error = ex.Message, errors = ex.Errors }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    private bool IsOwner => User.IsInRole("Owner");
}
