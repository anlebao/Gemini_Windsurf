using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Privacy;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR5C (G5): SystemAdmin-facing Gateway wrapper over <see cref="IPrivacyRightsService"/>
/// (/api/v1/admin/privacy-requests*) so ShopERP Admin UI can fulfill 72h-SLA privacy requests
/// using standard SystemAdmin JWT auth without exposing X-Internal-Api-Key to browsers.
/// Personal data → Cache-Control: no-store on every response.
/// </summary>
[ApiController]
[Route("api/v1/admin/privacy-requests")]
[Authorize(Policy = "SystemAdmin")]
public class PriorityPrivacyAdminController(IPrivacyRightsService privacyService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status,
        [FromQuery] string? type,
        [FromQuery] bool overdueOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        Response.Headers.CacheControl = "no-store";

        PrivacyRequestStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<PrivacyRequestStatus>(status, ignoreCase: true, out var s) || !Enum.IsDefined(s))
                return BadRequest(new { error = $"Invalid or unknown status: {status}." });
            parsedStatus = s;
        }

        PrivacyRequestType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!Enum.TryParse<PrivacyRequestType>(type, ignoreCase: true, out var t) || !Enum.IsDefined(t))
                return BadRequest(new { error = $"Invalid or unknown type: {type}." });
            parsedType = t;
        }

        if (page < 1 || pageSize < 1)
            return BadRequest(new { error = "page must be >= 1 and pageSize must be >= 1." });

        var result = await privacyService.ListRequestsForOpsAsync(
            parsedStatus, parsedType, overdueOnly, page, pageSize, HttpContext.RequestAborted);
        return Ok(result);
    }

    [HttpPost("{requestId:guid}/start-review")]
    public async Task<IActionResult> StartReview(Guid requestId)
    {
        Response.Headers.CacheControl = "no-store";

        var actorId = GetActorUserId();
        if (actorId == Guid.Empty)
            return BadRequest(new { error = "Missing actor user identifier in token." });

        try
        {
            var dto = await privacyService.StartReviewAsync(requestId, actorId, HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("{requestId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid requestId, [FromBody] AdminCompletePrivacyRequestHttpRequest request)
    {
        Response.Headers.CacheControl = "no-store";

        if (!Enum.TryParse<PrivacyRequestOutcome>(request.Outcome, ignoreCase: true, out var outcome)
            || outcome is not (PrivacyRequestOutcome.Fulfilled or PrivacyRequestOutcome.PartiallyRestricted))
        {
            return BadRequest(new { error = "outcome must be Fulfilled or PartiallyRestricted." });
        }

        var actorId = GetActorUserId();
        try
        {
            var dto = await privacyService.CompleteAsync(
                requestId,
                new CompletePrivacyRequestCommand(outcome, request.ResolutionNotes, actorId == Guid.Empty ? null : actorId),
                HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
        catch (PrivacyAuditWriteException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "privacy_audit_unavailable" });
        }
    }

    [HttpPost("{requestId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid requestId, [FromBody] AdminRejectPrivacyRequestHttpRequest request)
    {
        Response.Headers.CacheControl = "no-store";

        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new { error = "reason is required." });

        var actorId = GetActorUserId();
        try
        {
            var dto = await privacyService.RejectAsync(
                requestId,
                request.Reason,
                actorId == Guid.Empty ? null : actorId,
                HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    private Guid GetActorUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : Guid.Empty;
    }
}

public sealed record AdminCompletePrivacyRequestHttpRequest(
    string? Outcome,
    string? ResolutionNotes = null);

public sealed record AdminRejectPrivacyRequestHttpRequest(
    string? Reason);
