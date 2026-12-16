using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR1A thin customer consent endpoints. Authentication is the KhachLink X-Customer-Token
/// boundary; the controller performs validation/error mapping only and never implements policy.
/// </summary>
[ApiController]
[Route("api/v1/priority")]
public class PriorityConsentsController(
    IConsentService consentService,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    [HttpPost("consents")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Grant([FromBody] GrantPriorityConsentRequest request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        if (!TryParseEnum<ConsentPurposeKind>(request.Purpose, out var purpose))
            return BadRequest(new { error = $"Invalid or unknown purpose: {request.Purpose}." });
        if (!TryParseEnum(request.Source, out var source, ConsentSource.Api))
            return BadRequest(new { error = $"Invalid or unknown source: {request.Source}." });
        if (request.TenantScopeId == Guid.Empty)
            return BadRequest(new { error = "tenantScopeId cannot be empty; omit it for global consent." });

        try
        {
            // PR1A legal-version decision: request.ConsentVersion is intentionally not
            // forwarded. The server always grants against the currently active/effective
            // purpose version and returns that authoritative PurposeVersion.
            var result = await consentService.GrantAsync(new GrantConsentCommand(
                customerId!.Value,
                purpose,
                request.TenantScopeId,
                source,
                request.EvidenceReference,
                request.IdempotencyKey,
                request.CorrelationId), HttpContext.RequestAborted);
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Current effective consent state for the authenticated customer.</summary>
    [HttpGet("consents/me")]
    [AllowAnonymous]
    public async Task<IActionResult> Mine([FromQuery] Guid? tenantScopeId)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (tenantScopeId == Guid.Empty)
            return BadRequest(new { error = "tenantScopeId cannot be empty; omit it for global consent." });

        try
        {
            var items = await consentService.ListCurrentAsync(customerId!.Value, tenantScopeId, HttpContext.RequestAborted);
            return Ok(new { items });
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>
    /// PR1C: revoke by purpose (+optional tenant scope) — the dashboard revokes the current
    /// effective tuple and does not track ledger consent ids. Body carries purpose/scope.
    /// </summary>
    [HttpPost("consents/revoke")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> RevokeByPurpose([FromBody] RevokePriorityConsentByPurposeRequest request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        if (!TryParseEnum<ConsentPurposeKind>(request.Purpose, out var purpose))
            return BadRequest(new { error = $"Invalid or unknown purpose: {request.Purpose}." });
        if (request.TenantScopeId == Guid.Empty)
            return BadRequest(new { error = "tenantScopeId cannot be empty; omit it for global consent." });

        try
        {
            var result = await consentService.RevokeAsync(new RevokeConsentCommand(
                customerId!.Value,
                ConsentId: null,
                Purpose: purpose,
                TenantScopeId: request.TenantScopeId,
                Reason: request.Reason,
                IdempotencyKey: request.IdempotencyKey,
                CorrelationId: request.CorrelationId), HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Revoke a specific grant owned by the authenticated customer.</summary>
    [HttpPost("consents/{consentId:guid}/revoke")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Revoke(Guid consentId, [FromBody] RevokePriorityConsentRequest? request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var result = await consentService.RevokeAsync(new RevokeConsentCommand(
                customerId!.Value,
                consentId,
                Purpose: null,
                TenantScopeId: null,
                Reason: request?.Reason,
                IdempotencyKey: request?.IdempotencyKey,
                CorrelationId: request?.CorrelationId), HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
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

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed) where TEnum : struct, Enum
    {
        parsed = default;
        return !string.IsNullOrWhiteSpace(value)
            && Enum.TryParse<TEnum>(value, ignoreCase: true, out parsed)
            && Enum.IsDefined(parsed);
    }

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed, TEnum defaultValue) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = defaultValue;
            return true;
        }
        return TryParseEnum(value, out parsed);
    }
}

public sealed record GrantPriorityConsentRequest(
    string? Purpose,
    Guid? TenantScopeId = null,
    int? ConsentVersion = null,
    string? Source = null,
    string? EvidenceReference = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);

public sealed record RevokePriorityConsentRequest(
    string? Reason = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);

public sealed record RevokePriorityConsentByPurposeRequest(
    string? Purpose,
    Guid? TenantScopeId = null,
    string? Reason = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);
