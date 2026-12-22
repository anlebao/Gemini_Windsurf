using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.PartnerNetworks;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR5B — SystemAdmin endpoints for regional PartnerNetwork governance, tenant membership lifecycle,
/// and per-tenant credential trust policy configuration.
/// </summary>
[ApiController]
[Authorize(Policy = "SystemAdmin")]
public class PartnerNetworksAdminController(IPartnerNetworkService networkService) : ControllerBase
{
    [HttpPost("api/v1/admin/partner-networks")]
    public async Task<IActionResult> CreateNetwork([FromBody] CreatePartnerNetworkHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            var id = await networkService.CreateNetworkAsync(
                new CreatePartnerNetworkRequest(
                    request.Code ?? string.Empty,
                    request.DisplayName ?? string.Empty,
                    request.RegionCode ?? string.Empty,
                    request.RegionName ?? string.Empty,
                    request.ManagingHtxTenantId),
                actorId,
                ct);
            return StatusCode(StatusCodes.Status201Created, new { id });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpGet("api/v1/admin/partner-networks")]
    public async Task<IActionResult> ListNetworks([FromQuery] bool includeArchived = false, CancellationToken ct = default)
    {
        var items = await networkService.ListNetworksAsync(includeArchived, ct);
        return Ok(new { items });
    }

    [HttpGet("api/v1/admin/partner-networks/{id:guid}")]
    public async Task<IActionResult> GetNetwork(Guid id, CancellationToken ct)
    {
        var detail = await networkService.GetNetworkAsync(id, ct);
        return detail is null ? NotFound(new { error = "Partner network not found." }) : Ok(detail);
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/activate")]
    public async Task<IActionResult> ActivateNetwork(Guid id, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.ActivateNetworkAsync(id, actorId, ct);
            return Ok(new { id, status = nameof(PartnerNetworkStatus.Active) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/suspend")]
    public async Task<IActionResult> SuspendNetwork(Guid id, [FromBody] PartnerNetworkReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.SuspendNetworkAsync(id, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { id, status = nameof(PartnerNetworkStatus.Suspended) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/archive")]
    public async Task<IActionResult> ArchiveNetwork(Guid id, [FromBody] PartnerNetworkReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.ArchiveNetworkAsync(id, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { id, status = nameof(PartnerNetworkStatus.Archived) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/managing-htx")]
    public async Task<IActionResult> AssignManagingHtx(Guid id, [FromBody] AssignManagingHtxHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.AssignManagingHtxAsync(id, request.HtxTenantId, actorId, ct);
            return Ok(new { id, managingHtxTenantId = request.HtxTenantId });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/tenants")]
    public async Task<IActionResult> AddTenant(Guid id, [FromBody] AddPartnerNetworkTenantHttpRequest request, CancellationToken ct)
    {
        if (!TryParseRole(request.Role, out var role))
            return BadRequest(new { error = $"Invalid role: {request.Role}." });

        var actorId = GetActorUserId();
        try
        {
            var result = await networkService.AddTenantAsync(id, request.TenantId, role, actorId, ct);
            var statusCode = result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK;
            return StatusCode(statusCode, new
            {
                id = result.Id,
                networkId = result.NetworkId,
                tenantId = result.TenantId,
                role = result.Role.ToString(),
                status = result.Status.ToString(),
                created = result.Created,
                reused = result.Reused
            });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/tenants/{tenantId:guid}/approve")]
    public async Task<IActionResult> ApproveTenant(Guid id, Guid tenantId, [FromBody] PartnerNetworkNoteHttpRequest? request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.ApproveTenantAsync(id, tenantId, actorId, ct);
            return Ok(new { networkId = id, tenantId, status = nameof(PartnerNetworkTenantStatus.Active) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/tenants/{tenantId:guid}/suspend")]
    public async Task<IActionResult> SuspendTenant(Guid id, Guid tenantId, [FromBody] PartnerNetworkReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.SuspendTenantAsync(id, tenantId, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { networkId = id, tenantId, status = nameof(PartnerNetworkTenantStatus.Suspended) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("api/v1/admin/partner-networks/{id:guid}/tenants/{tenantId:guid}/remove")]
    public async Task<IActionResult> RemoveTenant(Guid id, Guid tenantId, [FromBody] PartnerNetworkReasonHttpRequest request, CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.RemoveTenantAsync(id, tenantId, actorId, request.Reason ?? string.Empty, ct);
            return Ok(new { networkId = id, tenantId, status = nameof(PartnerNetworkTenantStatus.Removed) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPut("api/v1/admin/partner-networks/{id:guid}/tenants/{tenantId:guid}/trust-policy")]
    public async Task<IActionResult> UpdateTrustPolicy(
        Guid id,
        Guid tenantId,
        [FromBody] UpdateNetworkTrustPolicyRequest request,
        CancellationToken ct)
    {
        var actorId = GetActorUserId();
        try
        {
            await networkService.UpdateTrustPolicyAsync(id, tenantId, request, actorId, ct);
            return Ok(new
            {
                networkId = id,
                tenantId,
                request.TrustPlatformCredentials,
                request.TrustHtxMemberCredentials,
                request.TrustBusinessLicenseCredentials
            });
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

    private static bool TryParseRole(string? raw, out PartnerNetworkTenantRole role)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            role = PartnerNetworkTenantRole.Member;
            return true;
        }
        return Enum.TryParse(raw.Trim(), ignoreCase: true, out role) && Enum.IsDefined(role);
    }
}

public sealed record CreatePartnerNetworkHttpRequest(
    string? Code,
    string? DisplayName,
    string? RegionCode,
    string? RegionName,
    Guid? ManagingHtxTenantId = null,
    string? Description = null);

public sealed record PartnerNetworkReasonHttpRequest(string? Reason);
public sealed record PartnerNetworkNoteHttpRequest(string? Note);
public sealed record AssignManagingHtxHttpRequest(Guid? HtxTenantId);
public sealed record AddPartnerNetworkTenantHttpRequest(Guid TenantId, string? Role = null);
