using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Privacy;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR1C thin customer privacy endpoints (/api/v1/priority/privacy/*). Authentication is
/// the KhachLink X-Customer-Token boundary (validated via ShopERP); the controller only
/// maps service results/exceptions — all privacy policy lives in IPrivacyRightsService.
/// Personal data → every response carries Cache-Control: no-store.
/// </summary>
[ApiController]
[Route("api/v1/priority/privacy")]
public class PriorityPrivacyController(
    IPrivacyRightsService privacyService,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    /// <summary>Paged DataAccessAudit projection for the authenticated customer.</summary>
    [HttpGet("access-history")]
    [AllowAnonymous]
    public async Task<IActionResult> AccessHistory([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        if (page < 1 || pageSize < 1)
            return BadRequest(new { error = "page must be >= 1 and pageSize must be >= 1." });

        try
        {
            var result = await privacyService.GetAccessHistoryAsync(customerId!.Value, page, pageSize, HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (PrivacyAuditWriteException) { return AuditUnavailable(); }
    }

    /// <summary>Submit a privacy rights request (Access/Export/Erasure/Restriction) — 72h SLA.</summary>
    [HttpPost("requests")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> SubmitRequest([FromBody] SubmitPrivacyRequestHttpRequest request)
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        if (!Enum.TryParse<PrivacyRequestType>(request.Type, ignoreCase: true, out var type) || !Enum.IsDefined(type))
            return BadRequest(new { error = $"Invalid or unknown privacy request type: {request.Type}." });

        try
        {
            var dto = await privacyService.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
                customerId!.Value, type, request.CustomerNote, request.IdempotencyKey, request.CorrelationId),
                HttpContext.RequestAborted);
            return StatusCode(StatusCodes.Status201Created, dto);
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (PrivacyConflictException ex) { return ConflictError(ex); }
        catch (PrivacyAuditWriteException) { return AuditUnavailable(); }
    }

    /// <summary>List the authenticated customer's privacy requests (SLA state included).</summary>
    [HttpGet("requests")]
    [AllowAnonymous]
    public async Task<IActionResult> ListRequests()
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var items = await privacyService.ListMyRequestsAsync(customerId!.Value, HttpContext.RequestAborted);
            return Ok(new { items });
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>One request — scoped to the authenticated customer (cross-customer → 404).</summary>
    [HttpGet("requests/{requestId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetRequest(Guid requestId)
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        var dto = await privacyService.GetMyRequestAsync(customerId!.Value, requestId, HttpContext.RequestAborted);
        return dto is null ? NotFound(new { error = "Privacy request not found." }) : Ok(dto);
    }

    /// <summary>Customer self-service cancel — only while the request is still open.</summary>
    [HttpPost("requests/{requestId:guid}/cancel")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CancelRequest(Guid requestId, [FromBody] CancelPrivacyRequestHttpRequest? request)
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var dto = await privacyService.CancelMyRequestAsync(
                customerId!.Value, requestId, request?.IdempotencyKey, HttpContext.RequestAborted);
            return dto is null ? NotFound(new { error = "Privacy request not found." }) : Ok(dto);
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
        catch (PrivacyAuditWriteException) { return AuditUnavailable(); }
    }

    /// <summary>
    /// On-demand machine-readable export — JSON attachment, no-store, fail-closed audit.
    /// Canonical route: /api/v1/priority/privacy/export; the second attribute keeps the
    /// short KhachLink alias /api/v1/privacy/export working on the same action.
    /// </summary>
    [HttpGet("export")]
    [HttpGet("~/api/v1/privacy/export")]
    [AllowAnonymous]
    public async Task<IActionResult> Export()
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var export = await privacyService.ExportMyDataAsync(customerId!.Value, HttpContext.RequestAborted);
            return File(Encoding.UTF8.GetBytes(export.Json), "application/json", export.FileName);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (PrivacyAuditWriteException) { return AuditUnavailable(); }
    }

    /// <summary>
    /// PV2: per-tenant sharing matrix — tenant display name + per-category effective
    /// state (granted/no_grant/hidden_global) for the authenticated customer.
    /// </summary>
    [HttpGet("tenants")]
    [AllowAnonymous]
    public async Task<IActionResult> GetTenantMatrix()
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var items = await privacyService.GetTenantPrivacyMatrixAsync(customerId!.Value, HttpContext.RequestAborted);
            return Ok(new { items });
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>Granular hide-from-tenants settings (auto-created + minor-forced on first read).</summary>
    [HttpGet("settings")]
    [AllowAnonymous]
    public async Task<IActionResult> GetSettings()
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var dto = await privacyService.GetSettingsAsync(customerId!.Value, HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (PrivacyAuditWriteException) { return AuditUnavailable(); }
    }

    /// <summary>Full replace of the six hide flags (minor-restricted customers: 409 minor_restricted).</summary>
    [HttpPut("settings")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdatePrivacySettingsHttpRequest request)
    {
        NoStore();
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        try
        {
            var dto = await privacyService.UpdateSettingsAsync(customerId!.Value, new UpdatePrivacySettingsCommand(
                request.HideBasicProfileFromTenants,
                request.HideContactInfoFromTenants,
                request.HidePreferencesFromTenants,
                request.HideCredentialsFromTenants,
                request.HideLoyaltySummaryFromTenants,
                request.HidePresenceHistoryFromTenants), HttpContext.RequestAborted);
            return Ok(dto);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (PrivacyConflictException ex) { return ConflictError(ex); }
        catch (PrivacyAuditWriteException) { return AuditUnavailable(); }
    }

    // ── Internals ────────────────────────────────────────────────────────────

    private void NoStore() => Response.Headers.CacheControl = "no-store";

    /// <summary>Fail-closed: personal-data operations return 503 when the audit write fails.</summary>
    private IActionResult AuditUnavailable()
        => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "privacy_audit_unavailable" });

    private IActionResult ConflictError(PrivacyConflictException ex)
        => Conflict(new { error = ex.Code, message = ex.Message, existingRequestId = ex.ExistingRequestId });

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

public sealed record SubmitPrivacyRequestHttpRequest(
    string? Type,
    string? CustomerNote = null,
    string? IdempotencyKey = null,
    Guid? CorrelationId = null);

public sealed record CancelPrivacyRequestHttpRequest(string? IdempotencyKey = null);

public sealed record UpdatePrivacySettingsHttpRequest(
    bool HideBasicProfileFromTenants,
    bool HideContactInfoFromTenants,
    bool HidePreferencesFromTenants,
    bool HideCredentialsFromTenants,
    bool HideLoyaltySummaryFromTenants,
    bool HidePresenceHistoryFromTenants);
