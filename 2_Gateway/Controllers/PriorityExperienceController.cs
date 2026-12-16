using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.Gateway.Services;
using VanAn.Gateway.Services.Priority;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR2C §3.3/§3.5/§4.2: Priority hub experience + presentation-pass surface.
/// Auth = X-Customer-Token qua <see cref="CustomerTokenValidationHelper"/>
/// (401 invalid / 503 downstream). Response KHÔNG chứa CustomerId/PII.
/// - GET me/experience: eligibility + capabilities + active session (fail-open).
/// - POST me/presentation-pass: action endpoint — eligibility fail → 403
///   PRIORITY_NOT_ELIGIBLE (không phải browse marketing); forward tới ShopERP
///   internal mint endpoint (multi-VPS routing ở IPrioritySessionGatewayService).
/// </summary>
[ApiController]
[Route("api/v1/priority/me")]
[AllowAnonymous]
public class PriorityExperienceController(
    IPriorityExperienceGatewayService experience,
    IPrioritySessionGatewayService priority,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    /// <summary>GET /api/v1/priority/me/experience?tenantId= — hub read model.</summary>
    [HttpGet("experience")]
    public async Task<IActionResult> GetExperience(
        [FromQuery] Guid? tenantId, CancellationToken ct)
    {
        var (customerId, tokenError) = await GetCustomerIdFromTokenAsync();
        if (tokenError is not null) return tokenError;

        var result = await experience.GetExperienceAsync(customerId!.Value, tenantId, ct);
        return Ok(result);
    }

    /// <summary>POST /api/v1/priority/me/presentation-pass {tenantId} — 120s QR pass.</summary>
    [HttpPost("presentation-pass")]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CreatePresentationPass(
        [FromBody] PriorityPresentationPassApiRequest? request, CancellationToken ct)
    {
        if (request?.TenantId is null || request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });

        var (customerId, tokenError) = await GetCustomerIdFromTokenAsync();
        if (tokenError is not null) return tokenError;

        var eligibility = await priority.EvaluateEligibilityAsync(
            request.TenantId.Value, customerId!.Value, ct);
        var gate = MapEligibility(eligibility);
        if (gate is not null) return gate;

        return await RelayAsync(() => priority.ForwardCreatePresentationPassAsync(
            request.TenantId.Value, customerId.Value, ct));
    }

    // ── helpers (mirror PriorityCheckInController — fail-closed contract giữ đồng nhất) ──

    /// <summary>Eligibility → HTTP: action endpoint → deny generic PRIORITY_NOT_ELIGIBLE.</summary>
    private IActionResult? MapEligibility(PriorityEligibility eligibility) => eligibility switch
    {
        PriorityEligibility.Allowed => null,
        PriorityEligibility.TenantNotFound => NotFound(new { error = "Tenant not found." }),
        PriorityEligibility.Unavailable => StatusCode(StatusCodes.Status503ServiceUnavailable,
            new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }),
        _ => StatusCode(StatusCodes.Status403Forbidden,
            new { error = "priority_denied", errorCode = "PRIORITY_NOT_ELIGIBLE" })
    };

    /// <summary>Relay internal response verbatim (đã sanitize PII ở ShopERP); transport fail → 503.</summary>
    private async Task<IActionResult> RelayAsync(Func<Task<HttpResponseMessage>> send)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await send();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { error = "Tenant not found." });
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync();
            return new ContentResult
            {
                StatusCode = (int)resp.StatusCode,
                Content = body,
                ContentType = resp.Content.Headers.ContentType?.ToString() ?? "application/json"
            };
        }
    }

    private async Task<(Guid? CustomerId, IActionResult? Error)> GetCustomerIdFromTokenAsync()
    {
        if (!Request.Headers.TryGetValue("X-Customer-Token", out var token) || string.IsNullOrWhiteSpace(token))
            return (null, Unauthorized(new { error = "X-Customer-Token header is required." }));

        var (status, customerId) = await CustomerTokenValidationHelper.ValidateAsync(
            httpClientFactory, token.ToString(), HttpContext.RequestAborted);

        if (status == CustomerTokenValidationStatus.InvalidToken)
            return (null, Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." }));
        if (status != CustomerTokenValidationStatus.Valid || customerId is null)
            return (null, StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }));
        return (customerId, null);
    }
}

/// <summary>PR2C: body cho POST presentation-pass — chỉ tenantId (customerId server-side).</summary>
public sealed record PriorityPresentationPassApiRequest(Guid? TenantId);
