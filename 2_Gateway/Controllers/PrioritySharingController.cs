using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>PR1A thin customer sharing-grant endpoints (X-Customer-Token boundary).</summary>
[ApiController]
[Route("api/v1/priority")]
public class PrioritySharingController(
    ISharingGrantService sharingGrantService,
    IHttpClientFactory httpClientFactory,
    Services.Priority.PriorityAccessDecisionCache decisionCache) : ControllerBase
{
    [HttpPost("sharing/grants")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Create([FromBody] CreatePrioritySharingGrantRequest request)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        if (request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });
        if (!TryParseEnum<SharingDataCategory>(request.DataCategory, out var category))
            return BadRequest(new { error = $"Invalid or unknown dataCategory: {request.DataCategory}." });
        if (!TryParseEnum(request.Source, out var source, ConsentSource.Api))
            return BadRequest(new { error = $"Invalid or unknown source: {request.Source}." });

        try
        {
            var result = await sharingGrantService.CreateOrReactivateAsync(new CreateSharingGrantCommand(
                customerId!.Value,
                request.TenantId,
                category,
                request.ExpiresAt,
                source,
                request.IdempotencyKey), HttpContext.RequestAborted);
            // Eager invalidation: NATS event arrives ~1s later; without this a stale cached
            // deny would mask the brand-new grant for up to the negative TTL (10s).
            decisionCache.InvalidateCustomer(customerId!.Value);
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpGet("sharing/me")]
    [AllowAnonymous]
    public async Task<IActionResult> Mine()
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        var items = await sharingGrantService.ListForCustomerAsync(customerId!.Value, HttpContext.RequestAborted);
        return Ok(new { items });
    }

    /// <summary>Lifecycle revoke; the row remains queryable/auditable and is never hard-deleted.</summary>
    [HttpDelete("sharing/grants/{grantId:guid}")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Revoke(Guid grantId)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            await sharingGrantService.RevokeAsync(grantId, customerId!.Value, HttpContext.RequestAborted);
            // Eager invalidation: revoke must take effect in this process immediately —
            // the NATS-broadcast invalidation still covers other instances ~1s later.
            decisionCache.InvalidateCustomer(customerId!.Value);
            return NoContent();
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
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

public sealed record CreatePrioritySharingGrantRequest(
    Guid TenantId,
    string? DataCategory,
    DateTime? ExpiresAt = null,
    string? Source = null,
    string? IdempotencyKey = null);
