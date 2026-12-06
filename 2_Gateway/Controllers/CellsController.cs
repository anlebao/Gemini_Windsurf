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
        ILogger<CellsController> logger) : ControllerBase
    {
        private readonly ICellFleetService _cellFleetService = cellFleetService;
        private readonly ILogger<CellsController> _logger = logger;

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

        private async Task<CellDto> ToDtoAsync(Cell cell, CancellationToken ct)
        {
            var bound = await _cellFleetService.GetBoundInstancesAsync(cell.Id, ct);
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
                BoundInstances = bound.Select(i => i.Label).ToList(),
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
        public List<string> BoundInstances { get; set; } = new();
        public DateTime CreatedAt { get; set; }
    }
}
