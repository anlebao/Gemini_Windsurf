using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Privacy;
using VanAn.Gateway.Filters;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR1C internal ops surface for the 72h-SLA privacy rights workflow
/// (/api/internal/priority/privacy/requests*). Service-to-service only — gated by
/// [InternalApiKey] (X-Internal-Api-Key), never reachable by KhachLink browsers.
/// Personal data → Cache-Control: no-store on every response.
/// </summary>
[ApiController]
[Route("api/internal/priority/privacy")]
[AllowAnonymous]
[InternalApiKey]
public class PriorityPrivacyInternalController(IPrivacyRightsService privacyService) : ControllerBase
{
    /// <summary>List requests with status/type/overdue filters + paging (ops triage).</summary>
    [HttpGet("requests")]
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

    /// <summary>Start the review window on a Submitted request.</summary>
    [HttpPost("requests/{requestId:guid}/start-review")]
    public async Task<IActionResult> StartReview(Guid requestId, [FromBody] StartReviewHttpRequest request)
    {
        Response.Headers.CacheControl = "no-store";

        if (request.ActorUserId == Guid.Empty)
            return BadRequest(new { error = "actorUserId is required and cannot be empty." });

        try
        {
            var dto = await privacyService.StartReviewAsync(requestId, request.ActorUserId, HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Complete an open request — executes erasure/restriction side effects atomically.</summary>
    [HttpPost("requests/{requestId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid requestId, [FromBody] CompletePrivacyRequestHttpRequest request)
    {
        Response.Headers.CacheControl = "no-store";

        if (!Enum.TryParse<PrivacyRequestOutcome>(request.Outcome, ignoreCase: true, out var outcome)
            || outcome is not (PrivacyRequestOutcome.Fulfilled or PrivacyRequestOutcome.PartiallyRestricted))
        {
            return BadRequest(new { error = "outcome must be Fulfilled or PartiallyRestricted." });
        }

        try
        {
            var dto = await privacyService.CompleteAsync(requestId, new CompletePrivacyRequestCommand(
                outcome, request.ResolutionNotes, request.ActorUserId), HttpContext.RequestAborted);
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

    /// <summary>Reject an open request — reason is mandatory for the audit trail.</summary>
    [HttpPost("requests/{requestId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid requestId, [FromBody] RejectPrivacyRequestHttpRequest request)
    {
        Response.Headers.CacheControl = "no-store";

        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new { error = "reason is required." });

        try
        {
            var dto = await privacyService.RejectAsync(
                requestId, request.Reason, request.ActorUserId, HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }
}

public sealed record StartReviewHttpRequest(Guid ActorUserId);

public sealed record CompletePrivacyRequestHttpRequest(
    string? Outcome,
    string? ResolutionNotes = null,
    Guid? ActorUserId = null);

public sealed record RejectPrivacyRequestHttpRequest(
    string? Reason,
    Guid? ActorUserId = null);
