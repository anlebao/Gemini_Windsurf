using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Filters;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR2A §4.4: internal service-to-service write/read endpoint cho Priority visit session.
/// Caller = Gateway (public /api/v1/priority/* hoặc booking hook). Auth = shared secret
/// X-Internal-Api-Key ([InternalApiKey]); [AllowAnonymous] vì đây không phải endpoint
/// user-facing — bảo mật hoàn toàn bằng internal key.
///
/// Contract an toàn (AC-06): response JSON KHÔNG BAO GIỜ chứa customerId / fullName /
/// phone — chỉ identifiers + timestamps. ShopERP chỉ recheck tenant-scope + input
/// integrity (tenant phải tồn tại ở scope này); consent/eligibility đã chốt ở Gateway.
/// </summary>
[ApiController]
[Route("api/internal/priority")]
[AllowAnonymous]
[InternalApiKey]
public class InternalPrioritySessionController(
    IPriorityVisitSessionService sessions,
    ShopERPDbContext db,
    IPriorityPresentationPassService presentationPasses,
    IPriorityPassRateLimiter passRateLimiter,
    IPriorityStaffRoutingService routing,
    IPriorityStaffEligibilityService eligibility) : ControllerBase
{
    /// <summary>POST /api/internal/priority/check-in — tạo hoặc trả session open hiện có.</summary>
    [HttpPost("check-in")]
    public async Task<IActionResult> CheckIn([FromBody] InternalCheckInRequest request, CancellationToken ct)
    {
        if (request is null)
            return BadRequest(new { error = "Request body is required." });
        if (request.CustomerId == Guid.Empty)
            return BadRequest(new { error = "customerId is required." });
        if (!TryParseMethod(request.Method, out var method))
            return BadRequest(new { error = $"Invalid check-in method: {request.Method}." });

        // Recheck tenant-scope: tenant phải tồn tại trong SQLite của ShopERP này (A13 không
        // yêu cầu customer row, nhưng tenant phải resolve đúng instance).
        var tenantExists = await db.Tenants
            .IgnoreQueryFilters()
            .AnyAsync(t => t.Id == new TenantId(request.TenantId), ct);
        if (!tenantExists)
            return NotFound(new { error = "Tenant not found." });

        var result = await sessions.CheckInAsync(new PriorityCheckInCommand(
            request.TenantId,
            request.CustomerId,
            method,
            BookingId: request.BookingId,
            IdempotencyKey: request.IdempotencyKey,
            DeviceId: request.DeviceId,
            UtcNow: DateTime.UtcNow,
            CheckInSource: request.Source is { Length: <= 20 } ? request.Source : null), ct);

        var payload = new
        {
            sessionId = result.SessionId,
            status = result.Status.ToString(),
            checkedInAt = result.CheckedInAt,
            expiresAt = result.ExpiresAt,
            existing = result.Existing
        };
        return result.Existing
            ? Ok(payload)
            : StatusCode(StatusCodes.Status201Created, payload);
    }

    /// <summary>POST /api/internal/priority/check-out — đóng session của customer (idempotent).</summary>
    [HttpPost("check-out")]
    public async Task<IActionResult> CheckOut([FromBody] InternalCheckOutRequest request, CancellationToken ct)
    {
        if (request is null)
            return BadRequest(new { error = "Request body is required." });
        if (request.CustomerId == Guid.Empty || request.SessionId == Guid.Empty)
            return BadRequest(new { error = "customerId and sessionId are required." });

        var result = await sessions.CheckOutAsync(
            request.TenantId, request.SessionId, request.CustomerId, ct);

        if (!result.Found)
            return NotFound(new { error = "Session not found." }); // generic — no cross-tenant oracle

        return Ok(new
        {
            sessionId = request.SessionId,
            status = result.Status.ToString(),
            endedAt = result.EndedAt,
            changed = result.Changed
        });
    }

    /// <summary>GET /api/internal/priority/sessions/active — read model tối thiểu (lazy-expire).</summary>
    [HttpGet("sessions/active")]
    public async Task<IActionResult> GetActive(
        [FromQuery] Guid tenantId, [FromQuery] Guid customerId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return BadRequest(new { error = "tenantId and customerId are required." });

        var session = await sessions.GetActiveSessionAsync(tenantId, customerId, DateTime.UtcNow, ct);

        return Ok(new
        {
            active = session is null ? null : new
            {
                sessionId = session.Id,
                tenantId,
                status = session.Status.ToString(),
                checkInMethod = session.CheckInMethod.ToString(),
                checkedInAt = session.CheckedInAt,
                expiresAt = session.ExpiresAt
            }
        });
    }

    /// <summary>
    /// PR4A: GET /api/internal/priority/sessions/{sessionId}/concierge-route — validate
    /// session + trả route decision cho concierge call. direction=customer → target staff
    /// qua routing service; direction=staff → target=customer + check staff eligible.
    /// Response KHÔNG PII (ids + timestamps); customerId ok vì đây là internal boundary
    /// (Gateway cần nó để set grant.CustomerId server-side).
    /// </summary>
    [HttpGet("sessions/{sessionId:guid}/concierge-route")]
    public async Task<IActionResult> ConciergeRoute(
        Guid sessionId,
        [FromQuery] Guid tenantId,
        [FromQuery] Guid? customerId,
        [FromQuery] Guid? staffUserId,
        [FromQuery] int escalationLevel,
        [FromQuery] string direction,
        CancellationToken ct)
    {
        if (tenantId == Guid.Empty || escalationLevel < 0)
            return BadRequest(new { error = "tenantId and escalationLevel >= 0 are required." });

        var session = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.TenantId == new TenantId(tenantId), ct);
        if (session is null)
            return Ok(new { found = false, active = false });

        var active = session.IsOpen() && !session.IsExpiredAt(DateTime.UtcNow);
        var staffEligible = staffUserId is Guid sid
            && await eligibility.IsEligibleAsync(tenantId, sid, ct);

        Guid? targetStaffUserId = null;
        string? routeReason = null;
        var managerEscalation = false;

        if (active && !string.Equals(direction, "staff", StringComparison.OrdinalIgnoreCase))
        {
            // Customer-initiated: ownership check — session phải của customer này.
            if (customerId is not Guid cid || session.CustomerId != cid)
                return Ok(new { found = true, active, ownerMismatch = true });

            var route = await routing.ResolveConciergeTargetAsync(tenantId, sessionId, escalationLevel, ct);
            targetStaffUserId = route?.StaffUserId;
            routeReason = route?.Reason;
            managerEscalation = route?.IsManagerEscalation ?? false;
        }

        return Ok(new
        {
            found = true,
            active,
            ownerMismatch = false,
            customerId = session.CustomerId,
            targetStaffUserId,
            routeReason,
            isManagerEscalation = managerEscalation,
            staffEligible
        });
    }

    /// <summary>POST /api/internal/priority/presentation-pass — mint pass 120s (PR2C §3.5).
    /// Eligibility/consent đã enforce ở Gateway; endpoint này chỉ mint opaque credential.
    /// Rate guard per customer+tenant (5/phút) để tránh mint-flood qua internal path.</summary>
    [HttpPost("presentation-pass")]
    public async Task<IActionResult> CreatePresentationPass(
        [FromBody] InternalPresentationPassRequest request, CancellationToken ct)
    {
        if (request is null || request.CustomerId == Guid.Empty || request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId and customerId are required." });

        var tenantExists = await db.Tenants
            .IgnoreQueryFilters()
            .AnyAsync(t => t.Id == new TenantId(request.TenantId), ct);
        if (!tenantExists)
            return NotFound(new { error = "Tenant not found." });

        if (!passRateLimiter.TryAcquire(
                $"cust:{request.CustomerId}:t{request.TenantId}", 5, TimeSpan.FromMinutes(1)))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { error = "rate_limited" });
        }

        var pass = await presentationPasses.IssueAsync(request.TenantId, request.CustomerId, ct);
        return Ok(new
        {
            passToken = pass.PassToken,
            qrPayload = pass.QrPayload,
            qrImageDataUri = pass.QrImageDataUri,
            expiresAtUtc = pass.ExpiresAtUtc,
            ttlSeconds = pass.TtlSeconds
        });
    }

    private static bool TryParseMethod(string? value, out PriorityCheckInMethod method)
    {
        method = default;
        return !string.IsNullOrWhiteSpace(value)
               && Enum.TryParse(value, ignoreCase: true, out method)
               && Enum.IsDefined(method);
    }
}

/// <summary>Gateway → ShopERP check-in forward. customerId là server-side (đã validate token).</summary>
public sealed record InternalCheckInRequest(
    Guid TenantId,
    Guid CustomerId,
    string? Method,
    Guid? BookingId = null,
    string? IdempotencyKey = null,
    string? DeviceId = null,
    string? Source = null);

public sealed record InternalCheckOutRequest(
    Guid TenantId,
    Guid SessionId,
    Guid CustomerId);

/// <summary>Gateway → ShopERP mint pass forward (PR2C) — customerId server-side đã validate.</summary>
public sealed record InternalPresentationPassRequest(
    Guid TenantId,
    Guid CustomerId);
