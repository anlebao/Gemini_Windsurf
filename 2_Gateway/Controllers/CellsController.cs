using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): Admin API for the edge-cell fleet registry.
    /// Platform-level list + status toggle + tunnel-probe health. SystemAdmin Bearer JWT only.
    /// </summary>
    [ApiController]
    [Route("api/v1/cells")]
    public class CellsController(
        ICellFleetService cellFleetService,
        ILogger<CellsController> logger,
        ICellReceiptReconcileService? receiptReconcileService = null) : ControllerBase
    {
        private readonly ICellFleetService _cellFleetService = cellFleetService;
        private readonly ILogger<CellsController> _logger = logger;
        private readonly ICellReceiptReconcileService? _receiptReconcileService = receiptReconcileService;

        /// <summary>List all cells (fleet view).</summary>
        [HttpGet]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<List<CellDto>>> List(CancellationToken ct = default)
        {
            var cells = await _cellFleetService.GetAllAsync(ct);
            var dtos = new List<CellDto>();
            foreach (var c in cells)
                dtos.Add(await ToDtoAsync(c, ct));
            return Ok(dtos);
        }

        /// <summary>Get a cell by Id.</summary>
        [HttpGet("{id:guid}")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<CellDto>> GetById(Guid id, CancellationToken ct = default)
        {
            var cell = await _cellFleetService.GetByIdAsync(id, ct);
            if (cell is null)
                return NotFound();
            return Ok(await ToDtoAsync(cell, ct));
        }

        /// <summary>
        /// PA-10 (FR-9): receipt↔voucher reconcile report cho 1 cell. Relink pending rows
        /// trước khi report (post-heal entries vừa tới sẽ được gắn voucher/entry id).
        /// </summary>
        [HttpGet("{code}/receipts")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<CellReceiptReconcileReport>> GetReceipts(string code, CancellationToken ct = default)
        {
            if (_receiptReconcileService == null)
                return StatusCode(503, "Receipt reconcile service not available");

            _ = await _receiptReconcileService.RelinkAsync(code, ct);
            return Ok(await _receiptReconcileService.GetReportAsync(code, ct));
        }

        /// <summary>Register a new cell (enrollment flow — S2-3 uses this too).</summary>
        [HttpPost]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<CellDto>> Register(
            [FromBody] RegisterCellRequest request,
            CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            try
            {
                var cell = await _cellFleetService.RegisterAsync(
                    request.Code, request.Type, request.NatsLeafUrl, request.ApiBaseUrl,
                    request.SiteId, request.IngressRelayRoute, ct);
                return CreatedAtAction(nameof(GetById), new { id = cell.Id }, await ToDtoAsync(cell, ct));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid Cell register request");
                return BadRequest(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Cell conflict");
                return Conflict(new { error = ex.Message });
            }
        }

        /// <summary>Activate a cell.</summary>
        [HttpPut("{id:guid}/activate")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Activate(Guid id, CancellationToken ct = default)
        {
            var result = await _cellFleetService.ActivateAsync(id, ct);
            return result ? NoContent() : NotFound();
        }

        /// <summary>Decommission a cell.</summary>
        [HttpPut("{id:guid}/decommission")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<IActionResult> Decommission(Guid id, CancellationToken ct = default)
        {
            var result = await _cellFleetService.DecommissionAsync(id, ct);
            return result ? NoContent() : NotFound();
        }

        /// <summary>
        /// Cell enrollment (S2-3): create the ShopInstance representing this cell's ShopERP,
        /// atomically bound (CellId set). Pilot invariant: 1 cell = 1 ShopInstance.
        /// </summary>
        [HttpPost("{id:guid}/enroll-instance")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<EnrolledInstanceDto>> EnrollInstance(
            Guid id, [FromBody] EnrollInstanceRequest request, CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            try
            {
                var instance = await _cellFleetService.EnrollShopInstanceAsync(
                    id, request.Label, request.BaseUrl, request.HealthCheckUrl,
                    request.MaxTenants ?? 50, ct);
                return Ok(new EnrolledInstanceDto
                {
                    Id = instance.Id,
                    CellId = id,
                    BaseUrl = instance.BaseUrl,
                    Label = instance.Label,
                    HealthCheckUrl = instance.HealthCheckUrl,
                    IsActive = instance.IsActive
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Cell enroll-instance conflict {Id}", id);
                return Conflict(new { error = ex.Message });
            }
        }

        /// <summary>Trigger a tunnel/relay health probe.</summary>
        [HttpPost("{id:guid}/health-check")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<CellHealthResult>> HealthCheck(Guid id, CancellationToken ct = default)
        {
            try
            {
                var result = await _cellFleetService.CheckHealthAsync(id, ct);
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }

        // ── PA-2: zero-touch provisioning (announce → approve → claim) ──────────

        /// <summary>
        /// PA-2: box announces itself after first boot (unauthenticated — grants nothing;
        /// creates/refreshes a pending device record only). Admin must approve before
        /// any credential is issued.
        /// </summary>
        [HttpPost("announce")]
        [AllowAnonymous]
        public async Task<ActionResult> Announce(
            [FromBody] AnnounceDeviceRequest request,
            CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            try
            {
                var cell = await _cellFleetService.AnnounceDeviceAsync(
                    request.Fingerprint, request.WgPubkey, request.ImageVersion, ct);
                return Accepted(new
                {
                    fingerprint = cell.DeviceFingerprint,
                    provisionState = cell.ProvisionState
                });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Announce rejected (pending cap)");
                return StatusCode(StatusCodes.Status429TooManyRequests, new { error = ex.Message });
            }
        }

        /// <summary>PA-2: box polls its provision state (no secrets in this payload).</summary>
        [HttpGet("announce/{fingerprint}/status")]
        [AllowAnonymous]
        public async Task<ActionResult> ProvisionStatus(string fingerprint, CancellationToken ct = default)
        {
            var cell = await _cellFleetService.GetProvisionStatusAsync(fingerprint, ct);
            if (cell is null)
                return NotFound(new { error = "Unknown device fingerprint." });
            return Ok(new
            {
                fingerprint = cell.DeviceFingerprint,
                provisionState = cell.ProvisionState,
                cellCode = cell.ProvisionState == "Pending" ? null : cell.Code
            });
        }

        /// <summary>
        /// PA-2: box claims its provision bundle — served exactly once after approval;
        /// afterwards the cell is Enrolled and the bundle is wiped server-side.
        /// </summary>
        [HttpPost("announce/{fingerprint}/claim")]
        [AllowAnonymous]
        public async Task<ActionResult> ClaimBundle(string fingerprint, CancellationToken ct = default)
        {
            var bundle = await _cellFleetService.ClaimProvisionBundleAsync(fingerprint, ct);
            if (bundle is null)
                return NotFound(new { error = "No claimable bundle for this fingerprint (unknown, pending, or already claimed)." });
            return Content(bundle, "application/json");
        }

        /// <summary>PA-2: admin approves a pending device → allocates WG IP, renders bundle, auto-enrolls ShopInstance.</summary>
        [HttpPost("{id:guid}/approve")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<CellDto>> Approve(
            Guid id, [FromBody] ApproveDeviceRequest request, CancellationToken ct = default)
        {
            try
            {
                var cell = await _cellFleetService.ApproveDeviceAsync(id, request.Code, request.SiteId, ct);
                return Ok(await ToDtoAsync(cell, ct));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Approve device conflict {Id}", id);
                return Conflict(new { error = ex.Message });
            }
        }

        /// <summary>PA-4: admin rejects a pending device — stays Rejected on re-announce (pending-cap hygiene).</summary>
        [HttpPost("{id:guid}/reject")]
        [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
        public async Task<ActionResult<CellDto>> Reject(Guid id, CancellationToken ct = default)
        {
            try
            {
                var cell = await _cellFleetService.RejectDeviceAsync(id, ct);
                return Ok(await ToDtoAsync(cell, ct));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Reject device conflict {Id}", id);
                return Conflict(new { error = ex.Message });
            }
        }

        /// <summary>
        /// PA-3: desired WG peer set for the hub-agent reconcile loop (internal
        /// service-to-service — X-Internal-Api-Key header, not JWT).
        /// </summary>
        [HttpGet("wg-peers")]
        [VanAn.Gateway.Filters.InternalApiKey]
        public async Task<ActionResult<List<WgPeerInfo>>> WgPeers(CancellationToken ct = default)
        {
            var peers = await _cellFleetService.GetWgPeersAsync(ct);
            return Ok(peers);
        }

        private async Task<CellDto> ToDtoAsync(Cell cell, CancellationToken ct)
        {
            var bound = await _cellFleetService.GetBoundInstancesAsync(cell.Id, ct);
            var tenants = await _cellFleetService.GetBoundTenantsAsync(cell.Id, ct);
            return new CellDto
            {
                Id = cell.Id,
                Code = cell.Code,
                Type = cell.Type,
                Status = cell.Status,
                SiteId = cell.SiteId,
                NatsLeafUrl = cell.NatsLeafUrl,
                ApiBaseUrl = cell.ApiBaseUrl,
                IngressRelayRoute = cell.IngressRelayRoute,
                HealthStatus = cell.HealthStatus,
                LastHealthCheck = cell.LastHealthCheck,
                ProvisionState = cell.ProvisionState,
                DeviceFingerprint = cell.DeviceFingerprint,
                ImageVersion = cell.ImageVersion,
                AnnouncedAt = cell.AnnouncedAt,
                BoundInstances = bound.Select(i => i.Label).ToList(),
                BoundTenants = tenants
                    .Select(t => new CellTenantDto
                    {
                        TenantId = t.TenantId,
                        Name = t.Name,
                        ShopInstanceId = t.ShopInstanceId
                    }).ToList(),
                CreatedAt = cell.CreatedAt
            };
        }
    }

    public sealed class RegisterCellRequest
    {
        public string Code { get; set; } = string.Empty;
        public string Type { get; set; } = "edge";
        public string? NatsLeafUrl { get; set; }
        public string? ApiBaseUrl { get; set; }
        public string? SiteId { get; set; }
        public string? IngressRelayRoute { get; set; }
    }

    public sealed class EnrollInstanceRequest
    {
        public string Label { get; set; } = string.Empty;
        public string? BaseUrl { get; set; }
        public string? HealthCheckUrl { get; set; }
        public int? MaxTenants { get; set; }
    }

    public sealed class AnnounceDeviceRequest
    {
        [System.ComponentModel.DataAnnotations.Required]
        public string Fingerprint { get; set; } = string.Empty;
        [System.ComponentModel.DataAnnotations.Required]
        public string WgPubkey { get; set; } = string.Empty;
        public string? ImageVersion { get; set; }
    }

    public sealed class ApproveDeviceRequest
    {
        public string? Code { get; set; }
        public string? SiteId { get; set; }
    }

    public sealed class CellTenantDto
    {
        public Guid TenantId { get; set; }
        public string Name { get; set; } = string.Empty;
        public Guid? ShopInstanceId { get; set; }
    }

    public sealed class EnrolledInstanceDto
    {
        public Guid Id { get; set; }
        public Guid CellId { get; set; }
        public string BaseUrl { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string? HealthCheckUrl { get; set; }
        public bool IsActive { get; set; }
    }

    public sealed class CellDto
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Type { get; set; } = "edge";
        public string Status { get; set; } = "Provisioning";
        public string? SiteId { get; set; }
        public string? NatsLeafUrl { get; set; }
        public string? ApiBaseUrl { get; set; }
        public string? IngressRelayRoute { get; set; }
        public string HealthStatus { get; set; } = "Unknown";
        public DateTime? LastHealthCheck { get; set; }
        public string ProvisionState { get; set; } = "Enrolled";
        public string? DeviceFingerprint { get; set; }
        public string? ImageVersion { get; set; }
        public DateTime? AnnouncedAt { get; set; }
        public List<string> BoundInstances { get; set; } = new();
        public List<CellTenantDto> BoundTenants { get; set; } = new();
        public DateTime CreatedAt { get; set; }
    }
}
