using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;

namespace VanAn.Gateway.Controllers
{
    /// <summary>A4: ParkingCamera CRUD + provider list + test + capture (FR-CAM-*).</summary>
    [ApiController]
    [Route("api/parking")]
    [Authorize]
    public class ParkingCameraController(
        IParkingCameraRepository cameras,
        ICameraProviderFactory providerFactory,
        ICameraCredentialProtector protector,
        ICameraEndpointValidator endpointValidator,
        ICameraCaptureService captureService,
        IR2StorageService r2Storage,
        IAuditTrailService audit,
        IConfiguration configuration,
        ILogger<ParkingCameraController> logger) : ControllerBase
    {
        private bool IsEnabled => configuration.GetValue<bool>("Parking:CameraEnabled");

        private IActionResult Disabled() => StatusCode(503, new { error = "Parking camera is disabled." });

        private Guid GetTenantId()
        {
            var claim = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
            return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
        }

        // ── Providers ──────────────────────────────────────────

        [HttpGet("providers")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public IActionResult ListProviders()
        {
            if (!IsEnabled) return Disabled();
            return Ok(providerFactory.GetProviders());
        }

        // ── Cameras CRUD ───────────────────────────────────────

        [HttpGet("cameras")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var list = await cameras.ListAsync(tenantId, ct);
            return Ok(list.Select(ParkingCameraDto.From));
        }

        [HttpGet("cameras/{id:guid}")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var camera = await cameras.GetByIdAsync(id, tenantId, ct);
            return camera is null ? NotFound() : Ok(ParkingCameraDto.From(camera));
        }

        [HttpPost("cameras")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Create([FromBody] ParkingCameraUpsertRequest req, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            if (!providerFactory.IsProviderRegistered(req.ProviderId))
                return BadRequest(new { error = $"Provider '{req.ProviderId}' is not registered." });

            if (!Uri.TryCreate(req.Endpoint, UriKind.Absolute, out var endpoint))
                return BadRequest(new { error = CameraErrorCodes.SsrfBlocked, reason = "Invalid endpoint URI." });

            var check = await endpointValidator.ValidateAsync(endpoint, ct);
            if (!check.IsValid)
                return BadRequest(new { error = CameraErrorCodes.SsrfBlocked, reason = check.Reason });

            var camera = new ParkingCamera(
                new TenantId(tenantId), req.GateCode, req.DisplayName,
                req.ProviderId, req.Transport, req.Endpoint,
                req.SnapshotUrlTemplate, req.ChannelId,
                protector.Protect(req.Username), protector.Protect(req.Password));

            try
            {
                await cameras.AddAsync(camera, ct);
                await cameras.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Create camera failed tenant={TenantId} gate={GateCode}", tenantId, req.GateCode);
                return Conflict(new { error = "Gate code already exists or invalid data." });
            }

            await audit.LogCreateAsync(AuditableEntityType.ParkingCamera, camera.Id,
                JsonSerializer.Serialize(new { camera.GateCode, camera.ProviderId, camera.Endpoint }),
                cancellationToken: ct);

            return Ok(ParkingCameraDto.From(camera));
        }

        [HttpPut("cameras/{id:guid}")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Update(Guid id, [FromBody] ParkingCameraUpsertRequest req, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var camera = await cameras.GetByIdAsync(id, tenantId, ct);
            if (camera is null) return NotFound();

            // INV-CAM-07: ProviderId không đổi được
            if (!string.IsNullOrEmpty(req.ProviderId) && req.ProviderId != camera.ProviderId)
                return BadRequest(new { error = "ProviderId cannot be changed." });

            if (!Uri.TryCreate(req.Endpoint, UriKind.Absolute, out var endpoint))
                return BadRequest(new { error = CameraErrorCodes.SsrfBlocked, reason = "Invalid endpoint URI." });

            var check = await endpointValidator.ValidateAsync(endpoint, ct);
            if (!check.IsValid)
                return BadRequest(new { error = CameraErrorCodes.SsrfBlocked, reason = check.Reason });

            camera.UpdateConnection(
                req.DisplayName, req.Endpoint, req.SnapshotUrlTemplate, req.ChannelId,
                req.Username is null ? camera.UsernameCipher : protector.Protect(req.Username),
                req.Password is null ? camera.PasswordCipher : protector.Protect(req.Password));
            await cameras.SaveChangesAsync(ct);
            return Ok(ParkingCameraDto.From(camera));
        }

        [HttpPost("cameras/{id:guid}/disable")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Disable(Guid id, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var camera = await cameras.GetByIdAsync(id, tenantId, ct);
            if (camera is null) return NotFound();

            camera.Disable();
            await cameras.SaveChangesAsync(ct);
            return Ok(ParkingCameraDto.From(camera));
        }

        [HttpDelete("cameras/{id:guid}")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var camera = await cameras.GetByIdAsync(id, tenantId, ct);
            if (camera is null) return NotFound();

            // Hard delete + audit — không đụng VehicleSession/ảnh (INV-CAM-11 chỉ áp cho Disable)
            await audit.LogDeleteAsync(AuditableEntityType.ParkingCamera, camera.Id,
                JsonSerializer.Serialize(new { camera.GateCode, camera.ProviderId, camera.Endpoint }),
                cancellationToken: ct);
            cameras.Remove(camera);
            await cameras.SaveChangesAsync(ct);
            return NoContent();
        }

        // ── Test / capture ─────────────────────────────────────

        [HttpPost("cameras/{id:guid}/test")]
        [Authorize(Policy = "RequireOwnerRole", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Test(Guid id, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var result = await captureService.TestAsync(tenantId, id, ct);
            string? previewUrl = result.PhotoKey is null
                ? null
                : r2Storage.GetPresignedDownloadUrl(result.PhotoKey, 5); // preview TTL 5'
            return Ok(new
            {
                reachable = result.ErrorCode is null or not (CameraErrorCodes.Unreachable or CameraErrorCodes.SsrfBlocked),
                snapshotOk = result.Success,
                latencyMs = result.LatencyMs,
                errorCode = result.ErrorCode,
                previewUrl
            });
        }

        /// <summary>FR-CAM-12: GuardApp BoxCaptureSource gọi endpoint này.</summary>
        [HttpPost("cameras/{id:guid}/capture")]
        [Authorize(Roles = "Guard", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Capture(Guid id, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var result = await captureService.CaptureAsync(tenantId, id, ct);
            return Ok(new
            {
                success = result.Success,
                photoKey = result.PhotoKey,
                errorCode = result.ErrorCode,
                latencyMs = result.LatencyMs
            });
        }
    }

    public record ParkingCameraUpsertRequest(
        string GateCode,
        string DisplayName,
        string ProviderId,
        CameraTransport Transport,
        string Endpoint,
        string? SnapshotUrlTemplate,
        int? ChannelId,
        string? Username,
        string? Password);

    /// <summary>DTO không bao giờ chứa Password — chỉ HasPassword.</summary>
    public record ParkingCameraDto(
        Guid Id, string GateCode, string DisplayName, string ProviderId,
        CameraTransport Transport, string Endpoint, string? SnapshotUrlTemplate,
        int? ChannelId, bool HasUsername, bool HasPassword, bool IsEnabled,
        DateTime? LastHealthAt, bool? LastHealthOk, string? LastErrorCode)
    {
        public static ParkingCameraDto From(ParkingCamera c) => new(
            c.Id, c.GateCode, c.DisplayName, c.ProviderId, c.Transport,
            c.Endpoint, c.SnapshotUrlTemplate, c.ChannelId,
            c.UsernameCipher is not null, c.PasswordCipher is not null,
            c.IsEnabled, c.LastHealthAt, c.LastHealthOk, c.LastErrorCode);
    }
}
