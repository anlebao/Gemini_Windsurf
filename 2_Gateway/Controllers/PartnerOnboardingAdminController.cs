using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Registrations;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR5B — SystemAdmin endpoint for post-onboarding partner completion
/// (HTX profile + PendingReview issuer + PendingApproval partner-network membership).
/// </summary>
[ApiController]
[Authorize(Policy = "SystemAdmin")]
public class PartnerOnboardingAdminController(IPartnerOnboardingCompletionService completionService) : ControllerBase
{
    [HttpPost("api/v1/admin/partner-onboarding/registrations/{registrationId:guid}/complete")]
    public async Task<ActionResult<PartnerOnboardingCompletionResult>> CompletePartnerOnboarding(
        Guid registrationId,
        [FromBody] CompletePartnerOnboardingRequest? request,
        CancellationToken ct = default)
    {
        var actorId = GetActorUserId();
        try
        {
            var result = await completionService.CompleteAsync(
                registrationId,
                request ?? new CompletePartnerOnboardingRequest(),
                actorId,
                ct);
            return Ok(result);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    private Guid GetActorUserId()
    {
        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
