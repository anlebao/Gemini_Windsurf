using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Services;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR2B (task card §4.6): staff-facing Priority API boundary.
/// Controller = thin mapping (status codes + claims) — logic sống ở
/// IPriorityStaffInboxService (Blazor page dùng cùng service — không duplicate).
/// Tenant từ `tenant_id` claim, staffUserId từ `sub`; response không customerId.
/// </summary>
[ApiController]
[Route("api/v1/priority/staff")]
[Authorize(Roles = "Owner,Staff")]
public class PriorityStaffController(
    IPriorityStaffInboxService inbox,
    IPriorityRealtimeTokenService realtimeTokens,
    IStaffPushSubscriptionService pushSubs,
    IShopFeatureSettingsService featureSettings) : ControllerBase
{
    private Guid TenantClaim()
        => Guid.TryParse(
            User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value,
            out var t) ? t : Guid.Empty;

    private Guid StaffUserId()
        => Guid.TryParse(
            User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            out var u) ? u : Guid.Empty;

    private bool IsOwner => User.IsInRole("Owner");

    private IActionResult Map(PriorityMutationResult r) => r.Status switch
    {
        PriorityMutationStatus.Ok => Ok(new { ok = true }),
        PriorityMutationStatus.NotFound => NotFound(new { errorCode = r.ErrorCode ?? "NOT_FOUND" }),
        PriorityMutationStatus.Forbidden => StatusCode(403, new { errorCode = r.ErrorCode ?? "FORBIDDEN" }),
        PriorityMutationStatus.Conflict => Conflict(new { errorCode = r.ErrorCode ?? "CONFLICT" }),
        PriorityMutationStatus.Gone => StatusCode(410, new { errorCode = r.ErrorCode ?? "SESSION_CLOSED" }),
        _ => StatusCode(500, new { errorCode = "INTERNAL" })
    };

    /// <summary>GET /api/v1/priority/staff/realtime-token → {token, expiresAt} (≤10 phút).</summary>
    [HttpGet("realtime-token")]
    public Task<IActionResult> GetRealtimeToken(CancellationToken ct)
    {
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty)
            return Task.FromResult<IActionResult>(Unauthorized());

        var lifetime = TimeSpan.FromMinutes(10);
        var token = realtimeTokens.CreateToken(tenant, staff, lifetime);
        return Task.FromResult<IActionResult>(Ok(new
        {
            token,
            expiresAt = DateTime.UtcNow + lifetime
        }));
    }

    /// <summary>GET /api/v1/priority/staff/inbox?includeCompleted=false&take=50</summary>
    [HttpGet("inbox")]
    public async Task<IActionResult> GetInbox(
        [FromQuery] bool includeCompleted, [FromQuery] int take, CancellationToken ct)
    {
        var tenant = TenantClaim();
        if (tenant == Guid.Empty)
            return Unauthorized();

        var result = await inbox.GetInboxAsync(
            tenant, StaffUserId(), includeCompleted, take <= 0 ? 50 : take, ct);
        if (!result.FeatureEnabled)
            return StatusCode(403, new { errorCode = "PRIORITY_DISABLED" });
        return Ok(result.Items);
    }

    /// <summary>GET /api/v1/priority/staff/eligible — dropdown cho assign (staff ids, not PII).</summary>
    [HttpGet("eligible")]
    public async Task<IActionResult> GetEligible(
        [FromServices] IPriorityStaffEligibilityService eligibility, CancellationToken ct)
    {
        var tenant = TenantClaim();
        if (tenant == Guid.Empty)
            return Unauthorized();
        if (!await featureSettings.IsEnabledAsync(tenant, "Priority_Enabled", ct))
            return StatusCode(403, new { errorCode = "PRIORITY_DISABLED" });
        return Ok(await eligibility.GetEligibleStaffAsync(tenant, ct));
    }

    /// <summary>POST /api/v1/priority/staff/sessions/{sessionId}/acknowledge</summary>
    [HttpPost("sessions/{sessionId:guid}/acknowledge")]
    public async Task<IActionResult> Acknowledge(Guid sessionId, CancellationToken ct)
        => Map(await inbox.AcknowledgeAsync(TenantClaim(), sessionId, StaffUserId(), ct));

    /// <summary>POST /api/v1/priority/staff/sessions/{sessionId}/assign {staffUserId}</summary>
    [HttpPost("sessions/{sessionId:guid}/assign")]
    public async Task<IActionResult> Assign(
        Guid sessionId, [FromBody] PriorityAssignRequest request, CancellationToken ct)
    {
        if (request is null || request.StaffUserId == Guid.Empty)
            return BadRequest(new { errorCode = "STAFF_USER_ID_REQUIRED" });
        return Map(await inbox.AssignAsync(
            TenantClaim(), sessionId, StaffUserId(), IsOwner, request.StaffUserId, ct));
    }

    /// <summary>POST /api/v1/priority/staff/sessions/{sessionId}/complete</summary>
    [HttpPost("sessions/{sessionId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid sessionId, CancellationToken ct)
        => Map(await inbox.CompleteAsync(TenantClaim(), sessionId, StaffUserId(), IsOwner, ct));

    /// <summary>POST /api/v1/priority/staff/push/subscribe {subscriptionJson, userAgent?}</summary>
    [HttpPost("push/subscribe")]
    public async Task<IActionResult> PushSubscribe(
        [FromBody] StaffPushSubscribeRequest request, CancellationToken ct)
    {
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty)
            return Unauthorized();
        if (request is null || string.IsNullOrWhiteSpace(request.SubscriptionJson))
            return BadRequest(new { errorCode = "SUBSCRIPTION_REQUIRED" });

        try
        {
            var sub = await pushSubs.SubscribeAsync(
                tenant, staff, request.SubscriptionJson, request.UserAgent, ct);
            return Ok(new { subscriptionId = sub.Id, active = sub.IsActive });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { errorCode = "INVALID_SUBSCRIPTION", detail = ex.Message });
        }
    }

    /// <summary>DELETE /api/v1/priority/staff/push/subscribe {endpoint?} — idempotent.</summary>
    [HttpDelete("push/subscribe")]
    public async Task<IActionResult> PushUnsubscribe(
        [FromBody] StaffPushUnsubscribeRequest? request, CancellationToken ct)
    {
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty)
            return Unauthorized();

        var n = await pushSubs.UnsubscribeAsync(tenant, staff, request?.Endpoint, ct);
        return Ok(new { deactivated = n });
    }
}

public sealed record PriorityAssignRequest(Guid StaffUserId);
public sealed record StaffPushSubscribeRequest(string SubscriptionJson, string? UserAgent);
public sealed record StaffPushUnsubscribeRequest(string? Endpoint);
