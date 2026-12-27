using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Compliance;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Ops (SystemAdmin): đọc hồ sơ pháp lý (CCCD đã che), cập nhật trạng thái/badge và trang chính sách.
/// Thông tin tự khai chỉ tenant sửa được, qua <see cref="TenantLegalProfileController"/>.
/// </summary>
[ApiController]
[Route("api/v1/admin/tenants/{id:guid}")]
[Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TenantLegalAdminController(ITenantLegalComplianceService legalService) : ControllerBase
{
    [HttpGet("legal-profile")]
    public async Task<ActionResult<LegalProfileDto>> GetProfile(Guid id, CancellationToken ct)
    {
        LegalProfileDto? profile = await legalService.GetProfileAsync(id, includeCccd: false, ct);
        return profile is null ? NotFound(new { error = "Legal profile not found." }) : Ok(profile);
    }

    [HttpPut("legal-profile")]
    public async Task<ActionResult<LegalProfileDto>> PutProfile(
        Guid id, [FromBody] UpdateLegalDossierRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await legalService.UpdateDossierAsync(id, request, User.Identity?.Name, ct));
        }
        catch (LegalValidationException ex) { return BadRequest(new { error = ex.Message, errors = ex.Errors }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPut("legal-pages/{key}")]
    public async Task<ActionResult<LegalPageDto>> PutPage(
        Guid id, string key, [FromBody] SaveLegalPageRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await legalService.SavePageAsync(id, key, request, User.Identity?.Name, ct));
        }
        catch (LegalValidationException ex) { return BadRequest(new { error = ex.Message, errors = ex.Errors }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }
}
