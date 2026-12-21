using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Credentials;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR5A — Partner/staff credential verification endpoints (minimum disclosure + mandatory DataAccessAudit).
/// </summary>
[ApiController]
[Route("api/v1/partner/credentials")]
[Authorize]
public class PartnerCredentialsController(
    ICredentialPresentationService presentationService) : ControllerBase
{
    [HttpPost("verify-presentation")]
    [EnableRateLimiting("credential-verify")]
    public async Task<IActionResult> VerifyPresentation([FromBody] VerifyPresentationHttpRequest request, CancellationToken ct)
    {
        var (staffUserId, tenantId, error) = ResolveStaffAndTenant();
        if (error is not null) return error;

        Response.Headers.CacheControl = "no-store";
        var result = await presentationService.VerifyAsync(
            staffUserId, tenantId, request.RawCode ?? string.Empty, request.IdempotencyKey, ct);
        return Ok(result);
    }

    [HttpGet("by-session/{prioritySessionId:guid}")]
    public async Task<IActionResult> GetBySession(Guid prioritySessionId, CancellationToken ct)
    {
        var (staffUserId, tenantId, error) = ResolveStaffAndTenant();
        if (error is not null) return error;

        Response.Headers.CacheControl = "no-store";
        try
        {
            var items = await presentationService.ListSharedForSessionAsync(staffUserId, tenantId, prioritySessionId, ct);
            return Ok(new { items });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    private (Guid StaffUserId, Guid TenantId, IActionResult? Error) ResolveStaffAndTenant()
    {
        var tenantClaim = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("tenantid")?.Value;
        if (!Guid.TryParse(tenantClaim, out var tenantId) || tenantId == Guid.Empty)
            return (Guid.Empty, Guid.Empty, Unauthorized(new { error = "Missing or invalid tenant_id claim." }));

        var userClaim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userClaim, out var staffUserId) || staffUserId == Guid.Empty)
            return (Guid.Empty, Guid.Empty, Unauthorized(new { error = "Missing or invalid staff user claim." }));

        return (staffUserId, tenantId, null);
    }
}

public sealed record VerifyPresentationHttpRequest(string? RawCode, string? IdempotencyKey = null);
