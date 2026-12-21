using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services;
using VanAn.Gateway.Services.Priority;

namespace VanAn.Gateway.Controllers;

/// <summary>Customer intent body — tenantId client-provided (validated server-side via session).</summary>
public sealed record CreateConciergeCallIntentBody(
    Guid TenantId, Guid PrioritySessionId, string Media, int EscalationLevel = 0, string? IdempotencyKey = null);

public sealed record CreateStaffCallIntentBody(
    Guid PrioritySessionId, string Media, string? IdempotencyKey = null);

public sealed record RevokeCallGrantBody(string? Reason);

/// <summary>
/// PR4A §4.3: POST /api/v1/priority/concierge-calls/* — server-issued call grants.
/// Customer: X-Customer-Token (customerId server-side, never from body).
/// Staff: ShopERP-issued JWT (Bearer — Gateway validates same signing key).
/// Thin controller — business logic in IPriorityConciergeCallService.
/// </summary>
[ApiController]
[Route("api/v1/priority/concierge-calls")]
public class PriorityConciergeCallsController(
    IPriorityConciergeCallService service,
    IHttpClientFactory httpClientFactory,
    PriorityConciergeRateLimiter rateLimiter) : ControllerBase
{
    [HttpPost("intents")]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CreateIntent([FromBody] CreateConciergeCallIntentBody body, CancellationToken ct)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync(ct);
        if (error is not null) return error;
        if (customerId is null)
            return Unauthorized(new { error = "X-Customer-Token header is required." });

        if (!rateLimiter.TryAcquireCustomer(customerId!.Value, body.EscalationLevel, DateTimeOffset.UtcNow))
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "rate_limited" });

        var result = await service.CreateCustomerIntentAsync(customerId.Value,
            new CreatePriorityCallIntentRequest(body.TenantId, body.PrioritySessionId,
                body.Media, body.EscalationLevel, body.IdempotencyKey), ct);
        return Map(result);
    }

    [HttpPost("staff-intents")]
    [Authorize]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CreateStaffIntent([FromBody] CreateStaffCallIntentBody body, CancellationToken ct)
    {
        var staffId = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var tenantIdStr = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        if (!Guid.TryParse(staffId, out var staffUserId) || staffUserId == Guid.Empty)
            return Unauthorized(new { error = "staff identity required." });
        if (!Guid.TryParse(tenantIdStr, out var tenantId) || tenantId == Guid.Empty)
            return Forbid();

        if (!rateLimiter.TryAcquireStaff(staffUserId, DateTimeOffset.UtcNow))
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "rate_limited" });

        var result = await service.CreateStaffIntentAsync(staffUserId, tenantId,
            new CreatePriorityStaffCallIntentRequest(body.PrioritySessionId,
                body.Media, body.IdempotencyKey), ct);
        return Map(result);
    }

    /// <summary>Revoke thủ công — caller (customer token) hoặc staff của tenant.</summary>
    [HttpPost("{grantId:guid}/revoke")]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Revoke(Guid grantId, [FromBody] RevokeCallGrantBody? body, CancellationToken ct)
    {
        // Customer path.
        var (customerId, _) = await GetCustomerIdFromTokenAsync(ct);
        Guid actorId;
        if (customerId is not null)
        {
            actorId = customerId.Value;
        }
        else
        {
            var staffId = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(staffId, out actorId) || actorId == Guid.Empty)
                return Unauthorized(new { error = "authentication required." });
        }

        var ok = await service.RevokeAsync(grantId, actorId, body?.Reason, ct);
        return ok ? Ok(new { revoked = true }) : NotFound(new { error = "grant_not_found" });
    }

    private IActionResult Map(PriorityConciergeIntentResult r)
    {
        if (r.Success)
            return Ok(r.Intent);
        return r.Error switch
        {
            PriorityConciergeIntentError.InvalidRequest => BadRequest(new { error = "invalid_request" }),
            PriorityConciergeIntentError.FeatureDisabled => NotFound(new { error = "feature_disabled" }),
            PriorityConciergeIntentError.SessionNotFound => NotFound(new { error = "session_not_found" }),
            PriorityConciergeIntentError.SessionInactive => Conflict(new { error = "session_inactive" }),
            PriorityConciergeIntentError.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden" }),
            PriorityConciergeIntentError.NoEligibleStaff => Conflict(new { error = "no_eligible_staff" }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "unavailable" })
        };
    }

    private async Task<(Guid? CustomerId, IActionResult? Error)> GetCustomerIdFromTokenAsync(CancellationToken ct)
    {
        if (!Request.Headers.TryGetValue("X-Customer-Token", out var token) || string.IsNullOrWhiteSpace(token))
            return (null, null); // revoke path: null lets caller fall back to JWT identity
        var (status, customerId) = await CustomerTokenValidationHelper.ValidateAsync(
            httpClientFactory, token.ToString(), ct);
        if (status == CustomerTokenValidationStatus.InvalidToken)
            return (null, Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." }));
        if (status != CustomerTokenValidationStatus.Valid || customerId is null)
            return (null, StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Dịch vụ đang bảo trì." }));
        return (customerId, null);
    }
}
