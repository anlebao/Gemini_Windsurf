using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Guard;

namespace VanAn.Gateway.Controllers
{
    /// <summary>F2 (SRS §8): reserve token batch + remaining count cho thiết bị.</summary>
    [ApiController]
    [Authorize(Policy = "GuardDevice", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Route("api/guard/tokens")]
    public class GuardTokenController(
        IGuardTokenService tokens,
        IConfiguration configuration) : ControllerBase
    {
        private bool IsEnabled => configuration.GetValue<bool>("Guard:OfflineFirstEnabled");

        private IActionResult Disabled() => StatusCode(503, new { error = "Guard offline-first is disabled." });

        private Guid GetTenantId()
        {
            var claim = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
            return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
        }

        private Guid GetDeviceId()
        {
            var claim = User.FindFirst("device_id")?.Value ?? User.FindFirst("sub")?.Value;
            return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
        }

        [HttpPost("reserve")]
        public async Task<IActionResult> Reserve([FromBody] ReserveGuardTokensRequest? request, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            var deviceId = GetDeviceId();
            if (tenantId == Guid.Empty || deviceId == Guid.Empty)
                return Unauthorized(new { error = "Device token claims missing." });

            if (request is null || request.Count is < 1 or > GuardTokenService.MaxPerDayPerDevice)
                return BadRequest(new { error = $"count must be between 1 and {GuardTokenService.MaxPerDayPerDevice}." });

            if (request.DeviceId != Guid.Empty && request.DeviceId != deviceId)
                return Forbid();

            try
            {
                var result = await tokens.ReserveAsync(tenantId, deviceId, request.Count, request.ForDate ?? DateTime.UtcNow, ct);
                return Ok(result);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { error = "Device not found." });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        [HttpGet("remaining")]
        public async Task<IActionResult> Remaining([FromQuery] DateTime? forDate, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            var deviceId = GetDeviceId();
            if (tenantId == Guid.Empty || deviceId == Guid.Empty)
                return Unauthorized(new { error = "Device token claims missing." });

            var remaining = await tokens.GetRemainingAsync(tenantId, deviceId, forDate ?? DateTime.UtcNow, ct);
            return Ok(new { remaining, forDate = (forDate ?? DateTime.UtcNow).Date });
        }
    }

    public record ReserveGuardTokensRequest(Guid DeviceId, int Count, DateTime? ForDate);
}
