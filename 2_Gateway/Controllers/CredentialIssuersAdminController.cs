using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Credentials;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR5A — PlatformAdmin endpoints for credential issuer registry and platform-level credential issuance/revocation.
/// </summary>
[ApiController]
[Authorize(Policy = "SystemAdmin")]
public class CredentialIssuersAdminController(
    ICredentialIssuerService issuerService,
    ICustomerCredentialService credentialService) : ControllerBase
{
    [HttpPost("api/v1/admin/credential-issuers")]
    public async Task<IActionResult> CreateIssuer([FromBody] CreateIssuerHttpRequest request, CancellationToken ct)
    {
        if (!TryParseEnum<CredentialIssuerType>(request.IssuerType, out var issuerType))
            return BadRequest(new { error = $"Invalid issuerType: {request.IssuerType}." });

        var actorId = GetActorUserId();
        try
        {
            var id = await issuerService.CreateAsync(
                new CreateCredentialIssuerRequest(issuerType, request.TenantIdValue, request.DisplayName ?? string.Empty, request.LegalName),
                actorId, ct);
            return StatusCode(StatusCodes.Status201Created, new { id });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpGet("api/v1/admin/credential-issuers")]
    public async Task<IActionResult> ListIssuers([FromQuery] string? status, CancellationToken ct)
    {
        try
        {
            var items = await issuerService.ListAsync(status, ct);
            return Ok(new { items });
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/credential-issuers/{id:guid}/activate")]
    public async Task<IActionResult> ActivateIssuer(Guid id, [FromBody] IssuerReviewHttpRequest? request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await issuerService.ActivateAsync(id, actorId, request?.Note, ct);
            return Ok(new { id, status = nameof(CredentialIssuerStatus.Active) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/credential-issuers/{id:guid}/suspend")]
    public async Task<IActionResult> SuspendIssuer(Guid id, [FromBody] IssuerReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await issuerService.SuspendAsync(id, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { id, status = nameof(CredentialIssuerStatus.Suspended) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/credential-issuers/{id:guid}/revoke")]
    public async Task<IActionResult> RevokeIssuer(Guid id, [FromBody] IssuerReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await issuerService.RevokeAsync(id, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { id, status = nameof(CredentialIssuerStatus.Revoked) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/credentials/issue")]
    public async Task<IActionResult> IssuePlatformCredential([FromBody] IssuePlatformCredentialHttpRequest request, CancellationToken ct)
    {
        if (!TryParseEnum<CustomerCredentialType>(request.CredentialType, out var credType))
            return BadRequest(new { error = $"Invalid credentialType: {request.CredentialType}." });

        var actorId = GetActorUserId();
        try
        {
            var id = await credentialService.IssuePlatformCredentialAsync(
                request.CustomerId, credType, actorId, request.IdempotencyKey, ct);
            return StatusCode(StatusCodes.Status201Created, new { id });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/credentials/{id:guid}/revoke")]
    public async Task<IActionResult> RevokeCredential(Guid id, [FromBody] IssuerReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await credentialService.RevokeCredentialAsync(id, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { id, status = nameof(CustomerCredentialStatus.Revoked) });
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

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed) where TEnum : struct, Enum
    {
        if (!string.IsNullOrWhiteSpace(value) && Enum.TryParse(value.Trim(), ignoreCase: true, out parsed) && Enum.IsDefined(parsed))
            return true;
        parsed = default;
        return false;
    }
}

public sealed record CreateIssuerHttpRequest(
    string? IssuerType,
    Guid? TenantIdValue,
    string? DisplayName,
    string? LegalName);

public sealed record IssuerReviewHttpRequest(string? Note);
public sealed record IssuerReasonHttpRequest(string? Reason);

public sealed record IssuePlatformCredentialHttpRequest(
    Guid CustomerId,
    string? CredentialType,
    string? IdempotencyKey);
