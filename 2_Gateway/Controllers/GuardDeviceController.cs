using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Guard;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// F2 (SRS_Guard_Offline_First §8): device pairing + heartbeat.
    /// Owner tạo/revoke; thiết bị pair bằng pairing key (anonymous) → device token.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/guard/devices")]
    public class GuardDeviceController(
        IGuardDeviceService devices,
        IConfiguration configuration,
        ILogger<GuardDeviceController> logger) : ControllerBase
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

        [HttpGet]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var result = await devices.ListAsync(tenantId, ct);
            return Ok(result);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Create([FromBody] CreateGuardDeviceRequest? request, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });
            if (string.IsNullOrWhiteSpace(request?.Name))
                return BadRequest(new { error = "Name is required." });

            try
            {
                var created = await devices.CreateAsync(tenantId, request.Name, ct);
                return Ok(created);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        [HttpPost("{id:guid}/revoke")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            try
            {
                await devices.RevokeAsync(tenantId, id, ct);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { error = "Device not found." });
            }
        }

        [HttpPost("pair")]
        [AllowAnonymous]
        public async Task<IActionResult> Pair([FromBody] PairGuardDeviceRequest? request, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            if (request is null || request.DeviceId == Guid.Empty || string.IsNullOrWhiteSpace(request.PairingKey))
                return BadRequest(new { error = "deviceId and pairingKey are required." });

            try
            {
                var token = await devices.PairAsync(request.DeviceId, request.PairingKey, ct);
                return Ok(token);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { error = "Device not found." });
            }
            catch (UnauthorizedAccessException ex)
            {
                logger.LogWarning("Guard device pairing failed for {DeviceId}: {Error}", request.DeviceId, ex.Message);
                return Unauthorized(new { error = "Invalid pairing key." });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        [HttpPost("heartbeat")]
        [Authorize(Policy = "GuardDevice", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Heartbeat(CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            var deviceId = GetDeviceId();
            if (tenantId == Guid.Empty || deviceId == Guid.Empty)
                return Unauthorized(new { error = "Device token claims missing." });

            try
            {
                await devices.HeartbeatAsync(tenantId, deviceId, ct);
                return Ok(new { ok = true });
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { error = "Device not found." });
            }
        }
    }

    public record CreateGuardDeviceRequest(string Name);
    public record PairGuardDeviceRequest(Guid DeviceId, string PairingKey);
}
