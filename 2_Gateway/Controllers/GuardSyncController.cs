using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Guard;

namespace VanAn.Gateway.Controllers
{
    /// <summary>F2 (SRS §4.4, §8): batch sync offline sessions.</summary>
    [ApiController]
    [Authorize(Policy = "GuardDevice", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Route("api/guard/sessions")]
    public class GuardSyncController(
        IGuardSyncService sync,
        IConfiguration configuration,
        ILogger<GuardSyncController> logger) : ControllerBase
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

        [HttpPost("sync")]
        public async Task<IActionResult> Sync([FromBody] GuardSyncRequest? request, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            var deviceId = GetDeviceId();
            if (tenantId == Guid.Empty || deviceId == Guid.Empty)
                return Unauthorized(new { error = "Device token claims missing." });

            if (request?.Items is null || request.Items.Count == 0)
                return BadRequest(new { error = "items is required." });

            try
            {
                var result = await sync.SyncAsync(tenantId, deviceId, request.Items, ct);
                return Ok(result);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Guard sync failed for tenant {TenantId} device {DeviceId}", tenantId, deviceId);
                return StatusCode(500, new { error = "Sync failed." });
            }
        }
    }

    public record GuardSyncRequest(IReadOnlyList<GuardSyncItem> Items);
}
