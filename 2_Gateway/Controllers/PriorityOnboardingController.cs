using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR1D customer-facing Priority onboarding endpoints. Authentication is the KhachLink
/// X-Customer-Token boundary — customerId can never come from body/path. This controller
/// performs validation/error mapping only; all policy lives in IPriorityOnboardingService.
/// </summary>
[ApiController]
[Route("api/v1/priority")]
public class PriorityOnboardingController(
    IPriorityOnboardingService onboardingService,
    IHttpClientFactory httpClientFactory,
    VanAn.Gateway.Services.Priority.IPrioritySessionGatewayService sessionGateway,
    VanAn.Gateway.Services.Priority.PriorityAccessDecisionCache decisionCache) : ControllerBase
{
    /// <summary>Current Priority status for the authenticated customer at a tenant.</summary>
    [HttpGet("me")]
    [AllowAnonymous]
    public async Task<IActionResult> Me([FromQuery] Guid? tenantId)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (tenantId is null || tenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });

        try
        {
            return Ok(await onboardingService.GetStatusAsync(
                customerId!.Value, tenantId.Value, HttpContext.RequestAborted));
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }

    /// <summary>Opt in to Priority: grants the accepted consents then enables flags.</summary>
    [HttpPost("opt-in")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> OptIn([FromBody] PriorityOptInRequest request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (request.TenantId is null || request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });

        var grants = new List<PriorityConsentGrantRequest>();
        foreach (var g in request.Grants ?? new List<PriorityGrantRequest>())
        {
            if (!TryParsePurpose(g.Purpose, out var purpose))
                return BadRequest(new { error = $"Invalid or unknown purpose: {g.Purpose}." });
            grants.Add(new PriorityConsentGrantRequest(purpose, g.Accepted));
        }

        try
        {
            var status = await onboardingService.OptInAsync(new PriorityOptInCommand(
                customerId!.Value,
                request.TenantId.Value,
                grants,
                request.IdempotencyKey,
                request.EvidenceReference), HttpContext.RequestAborted);
            decisionCache.InvalidateCustomer(customerId!.Value); // consent flip → drop cached decisions now, not at TTL
            return Ok(status);
        }
        catch (PriorityOnboardingException ex) { return MapOnboardingError(ex); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }

    /// <summary>Opt out of Priority — always allowed, even while the tenant flag is OFF.</summary>
    [HttpPost("opt-out")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> OptOut([FromBody] PriorityOptOutRequest? request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var status = await onboardingService.OptOutAsync(new PriorityOptOutCommand(
                customerId!.Value,
                request?.TenantId ?? Guid.Empty,
                request?.Reason,
                request?.IdempotencyKey), HttpContext.RequestAborted);
            decisionCache.InvalidateCustomer(customerId!.Value); // opt-out revokes consents — must not be masked by stale allow
            return Ok(status);
        }
        catch (PriorityOnboardingException ex) { return MapOnboardingError(ex); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }

    /// <summary>Pause/resume Priority Mode. ON requires feature + opt-in + required consents.</summary>
    [HttpPost("mode")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Mode([FromBody] PriorityModeRequest request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (request.TenantId is null || request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });

        try
        {
            var status = await onboardingService.SetModeAsync(
                customerId!.Value,
                request.TenantId.Value,
                request.Enabled,
                request.IdempotencyKey,
                HttpContext.RequestAborted);
            decisionCache.InvalidateCustomer(customerId!.Value); // mode toggle changes access surface
            return Ok(status);
        }
        catch (PriorityOnboardingException ex) { return MapOnboardingError(ex); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }

    /// <summary>
    /// PR-B (magic QR onboarding): consume bootstrap token — anonymous vì khách chưa login.
    /// Forward tới ShopERP public consume (routing multi-VPS theo tenantId nhúng trong magic URL).
    /// Không cần X-Customer-Token: chính bootstrap token là proof-of-possession.
    /// </summary>
    [HttpPost("bootstrap/consume")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> ConsumeBootstrap([FromBody] ConsumeBootstrapRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenant_required" });
        if (string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(new { error = "token_required" });

        HttpResponseMessage resp;
        try
        {
            resp = await sessionGateway.ForwardConsumeBootstrapAsync(request.TenantId, request.Token, ct);
        }
        catch (KeyNotFoundException) { return NotFound(new { error = "tenant_not_found" }); }
        catch (InvalidOperationException) { return StatusCode(503, new { error = "shop_unavailable" }); }

        var body = await resp.Content.ReadAsStringAsync(ct);
        // Pass-through nguyên body (success: customerToken+planCode; fail: error enum) — Gateway không
        // thêm/bớt field nào để tránh leak surface khác nhau giữa 2 tầng.
        return new ContentResult
        {
            Content = body,
            ContentType = "application/json",
            StatusCode = (int)resp.StatusCode
        };
    }

    private IActionResult MapOnboardingError(PriorityOnboardingException ex) => ex.Code switch
    {
        "priority_feature_disabled" => StatusCode(StatusCodes.Status403Forbidden,
            new { error = ex.Code, missingPurposes = ex.MissingPurposes }),
        "missing_required_consents" => UnprocessableEntity(
            new { error = ex.Code, missingPurposes = ex.MissingPurposes }),
        "minor_restricted" or "priority_not_enabled" => Conflict(
            new { error = ex.Code, missingPurposes = ex.MissingPurposes }),
        _ => Conflict(new { error = ex.Code, missingPurposes = ex.MissingPurposes })
    };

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

    private static bool TryParsePurpose(string? value, out ConsentPurposeKind parsed)
    {
        parsed = default;
        return !string.IsNullOrWhiteSpace(value)
            && Enum.TryParse<ConsentPurposeKind>(value, ignoreCase: true, out parsed)
            && Enum.IsDefined(parsed);
    }
}

public sealed record PriorityOptInRequest(
    Guid? TenantId,
    List<PriorityGrantRequest>? Grants = null,
    string? IdempotencyKey = null,
    string? EvidenceReference = null);

public sealed record PriorityGrantRequest(string? Purpose, bool Accepted);

public sealed record PriorityOptOutRequest(
    Guid? TenantId = null,
    string? Reason = null,
    string? IdempotencyKey = null);

public sealed record PriorityModeRequest(
    Guid? TenantId,
    bool Enabled,
    string? IdempotencyKey = null);

public sealed record ConsumeBootstrapRequest(Guid TenantId, string? Token);
