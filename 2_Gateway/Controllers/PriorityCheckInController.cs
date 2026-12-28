using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.Gateway.Services;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR2A §4.3: public Priority check-in surface cho KhachLink.
/// Auth = X-Customer-Token qua <see cref="CustomerTokenValidationHelper"/> (A12 —
/// token chỉ resolve customerId server-side; client KHÔNG gửi customerId).
/// Gate (fail-closed): tenant → Priority_Enabled → opt-in/mode → consent Presence.
/// Forward write/read nghiệp vụ tới đúng ShopERP internal endpoint (multi-VPS
/// routing trong IPrioritySessionGatewayService). Response không chứa CustomerId.
/// </summary>
[ApiController]
[Route("api/v1/priority")]
public class PriorityCheckInController(
    IPrioritySessionGatewayService priority,
    IHttpClientFactory httpClientFactory,
    VanAn.CoreHub.Services.Priority.IPriorityMechanismGate mechanismGate) : ControllerBase
{
    /// <summary>POST /api/v1/priority/check-in {tenantId,method,bookingId?,idempotencyKey?,deviceId?}</summary>
    [HttpPost("check-in")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CheckIn([FromBody] PriorityCheckInApiRequest? request, CancellationToken ct)
    {
        if (request?.TenantId is null || request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });
        if (!TryParseMethod(request.Method, out var method))
            return BadRequest(new { error = $"Invalid method: {request.Method}." });
        if (request.IdempotencyKey is { Length: > 100 })
            return BadRequest(new { error = "idempotencyKey too long (max 100)." });
        if (request.DeviceId is { Length: > 64 })
            return BadRequest(new { error = "deviceId too long (max 64)." });
        if (request.Source is { Length: > 20 })
            return BadRequest(new { error = "source too long (max 20)." });

        var (customerId, tokenError) = await GetCustomerIdFromTokenAsync();
        if (tokenError is not null) return tokenError;

        // PR6A (SRS v2.1 §6): mechanism gate theo check-in method — global AND tenant.
        // Qr door/NFC cùng mechanism CheckinNfc; Manual là legacy fallback không gate.
        var mechanism = MapMechanism(method);
        if (mechanism is not null
            && !await mechanismGate.IsActiveAsync(mechanism.Value, request.TenantId.Value, ct))
            return StatusCode(403, new { error = $"Priority check-in method '{method}' is currently disabled." });

        var eligibility = await priority.EvaluateEligibilityAsync(request.TenantId.Value, customerId!.Value, ct);
        var gate = MapEligibility(eligibility);
        if (gate is not null) return gate;

        return await RelayAsync(() => priority.ForwardCheckInAsync(request.TenantId.Value,
            new InternalCheckInForward(
                request.TenantId.Value,
                customerId.Value,
                method,
                BookingId: request.BookingId,
                IdempotencyKey: request.IdempotencyKey,
                DeviceId: request.DeviceId,
                Source: request.Source), ct));
    }

    /// <summary>POST /api/v1/priority/check-out {tenantId,sessionId} — idempotent.</summary>
    [HttpPost("check-out")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CheckOut([FromBody] PriorityCheckOutApiRequest? request, CancellationToken ct)
    {
        if (request?.TenantId is null || request.TenantId == Guid.Empty
            || request.SessionId == Guid.Empty)
            return BadRequest(new { error = "tenantId and sessionId are required." });

        var (customerId, tokenError) = await GetCustomerIdFromTokenAsync();
        if (tokenError is not null) return tokenError;

        var eligibility = await priority.EvaluateEligibilityAsync(request.TenantId.Value, customerId!.Value, ct);
        var gate = MapEligibility(eligibility);
        if (gate is not null) return gate;

        return await RelayAsync(() => priority.ForwardCheckOutAsync(request.TenantId.Value,
            new InternalCheckOutForward(request.TenantId.Value, request.SessionId, customerId.Value), ct));
    }

    /// <summary>GET /api/v1/priority/sessions/active?tenantId= — read model cho PR2C hub.</summary>
    [HttpGet("sessions/active")]
    [AllowAnonymous]
    public async Task<IActionResult> GetActive([FromQuery] Guid? tenantId, CancellationToken ct)
    {
        if (tenantId is null || tenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required." });

        var (customerId, tokenError) = await GetCustomerIdFromTokenAsync();
        if (tokenError is not null) return tokenError;

        // §4.3 read gate: cùng eligibility với check-in (fail-closed) — customer đọc
        // dữ liệu của chính mình nhưng presence là opt-in surface; giữ gate đồng nhất.
        var eligibility = await priority.EvaluateEligibilityAsync(tenantId.Value, customerId!.Value, ct);
        var gate = MapEligibility(eligibility);
        if (gate is not null) return gate;

        return await RelayAsync(() => priority.ForwardGetActiveAsync(tenantId.Value, customerId.Value, ct));
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static PriorityMechanism? MapMechanism(string method) =>
        method switch
        {
            nameof(PriorityCheckInMethod.Qr) => PriorityMechanism.CheckinNfc,
            nameof(PriorityCheckInMethod.Geofence) => PriorityMechanism.CheckinGeofencePrompt,
            nameof(PriorityCheckInMethod.Booking) => PriorityMechanism.CheckinBooking,
            _ => null, // Manual — legacy fallback, không gate (SRS v2.1 §6)
        };

    private static bool TryParseMethod(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)
            || !Enum.TryParse<PriorityCheckInMethod>(value, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
            return false;
        normalized = parsed.ToString();
        return true;
    }

    /// <summary>Eligibility → HTTP: deny generic (no consent/mode oracle), infra → 503.</summary>
    private IActionResult? MapEligibility(PriorityEligibility eligibility) => eligibility switch
    {
        PriorityEligibility.Allowed => null,
        PriorityEligibility.TenantNotFound => NotFound(new { error = "Tenant not found." }),
        PriorityEligibility.Unavailable => StatusCode(StatusCodes.Status503ServiceUnavailable,
            new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }),
        _ => StatusCode(StatusCodes.Status403Forbidden, new { error = "priority_checkin_denied" })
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

public sealed record PriorityCheckInApiRequest(
    Guid? TenantId,
    string? Method,
    Guid? BookingId = null,
    string? IdempotencyKey = null,
    string? DeviceId = null,
    string? Source = null);

public sealed record PriorityCheckOutApiRequest(
    Guid? TenantId,
    Guid SessionId);
