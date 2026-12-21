using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Credentials;
using VanAn.Gateway.Services;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR5A — Customer credential listing, persistent sharing grant wrapper, and one-time presentation endpoints
/// (X-Customer-Token boundary).
/// </summary>
[ApiController]
[Route("api/v1/credentials")]
[Authorize]
public class CustomerCredentialsController(
    ICustomerCredentialService credentialService,
    ICredentialPresentationService presentationService,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    [HttpGet("my")]
    [AllowAnonymous]
    public async Task<IActionResult> ListMyCredentials(CancellationToken ct)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        Response.Headers.CacheControl = "no-store";
        var items = await credentialService.ListForCustomerAsync(customerId!.Value, ct);
        return Ok(new { items });
    }

    [HttpPost("{id:guid}/sharing")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CreatePersistentSharing(Guid id, [FromBody] CreateCredentialSharingRequest request, CancellationToken ct)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var result = await presentationService.CreatePersistentSharingGrantAsync(customerId!.Value, id, request, ct);
            Response.Headers.CacheControl = "no-store";
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("presentations")]
    [AllowAnonymous]
    [EnableRateLimiting("credential-presentation-create")]
    public async Task<IActionResult> CreatePresentation([FromBody] CreateCredentialPresentationRequest request, CancellationToken ct)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var result = await presentationService.CreateAsync(customerId!.Value, request, ct);
            Response.Headers.CacheControl = "no-store";
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpDelete("presentations/{id:guid}")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> RevokePresentation(Guid id, CancellationToken ct)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            await presentationService.RevokeAsync(id, customerId!.Value, ct);
            return NoContent();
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
        if (status != CustomerTokenValidationStatus.Valid || customerId is null || customerId == Guid.Empty)
            return (null, StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }));

        return (customerId, null);
    }
}
