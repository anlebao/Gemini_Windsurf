using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): Fleet registry service for edge cells.
    /// Used by Gateway admin API (/api/v1/cells) for the S2-9 admin fleet view and by
    /// the cell enrollment flow (S2-3 — cell + ShopInstance registered atomically).
    ///
    /// Cell is a platform-level entity (TenantId = Guid.Empty sentinel).
    /// Queries use IgnoreQueryFilters() to bypass the multi-tenancy query filter.
    /// </summary>
    public class CellFleetService : ICellFleetService
    {
        private readonly IVanAnDbContext _dbContext;
        private readonly HttpClient _httpClient;
        private readonly ILogger<CellFleetService>? _logger;

        public CellFleetService(IVanAnDbContext dbContext, HttpClient httpClient, ILogger<CellFleetService>? logger = null)
        {
            _dbContext = dbContext;
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<Cell> RegisterAsync(
            string code,
            string type = "edge",
            string? natsLeafUrl = null,
            string? apiBaseUrl = null,
            string? siteId = null,
            string? ingressRelayRoute = null,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Cell code cannot be empty.", nameof(code));

            bool duplicate = await _dbContext.Cells
                .IgnoreQueryFilters()
                .AnyAsync(c => c.Code == code, ct);
            if (duplicate)
                throw new InvalidOperationException($"A Cell with Code '{code}' already exists.");

            var cell = new Cell(code, type, natsLeafUrl, apiBaseUrl, siteId, ingressRelayRoute);
            await _dbContext.Cells.AddAsync(cell, ct);
            await _dbContext.SaveChangesAsync(ct);

            _logger?.LogInformation("Registered Cell {Id} '{Code}' type={Type} site={SiteId}", cell.Id, cell.Code, cell.Type, cell.SiteId);
            return cell;
        }

        public async Task<Cell?> GetByIdAsync(Guid id, CancellationToken ct = default)
        {
            return await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == id, ct);
        }

        public async Task<Cell?> GetByCodeAsync(string code, CancellationToken ct = default)
        {
            return await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Code == code, ct);
        }

        public async Task<List<Cell>> GetAllAsync(CancellationToken ct = default)
        {
            return await _dbContext.Cells
                .IgnoreQueryFilters()
                .AsNoTracking()
                .OrderBy(c => c.Code)
                .ToListAsync(ct);
        }

        public async Task<bool> ActivateAsync(Guid id, CancellationToken ct = default)
        {
            var cell = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == id, ct);
            if (cell is null)
                return false;

            cell.Activate();
            await _dbContext.SaveChangesAsync(ct);
            _logger?.LogInformation("Activated Cell {Id} '{Code}'", id, cell.Code);
            return true;
        }

        public async Task<bool> DecommissionAsync(Guid id, CancellationToken ct = default)
        {
            var cell = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == id, ct);
            if (cell is null)
                return false;

            cell.Decommission();
            await _dbContext.SaveChangesAsync(ct);
            _logger?.LogInformation("Decommissioned Cell {Id} '{Code}'", id, cell.Code);
            return true;
        }

        public async Task<CellHealthResult> CheckHealthAsync(Guid id, CancellationToken ct = default)
        {
            var cell = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == id, ct);
            if (cell is null)
                throw new InvalidOperationException($"Cell with Id '{id}' not found.");

            // Probe path: relay route (public ingress via WG tunnel — S2-2) preferred,
            // else direct ApiBaseUrl. Mirrors ShopInstanceService.CheckHealthAsync.
            string? healthUrl = null;
            if (!string.IsNullOrWhiteSpace(cell.IngressRelayRoute))
            {
                string route = cell.IngressRelayRoute!.TrimEnd('/');
                healthUrl = route.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? $"{route}/health"
                    : $"https://{route}/health";
            }
            else if (!string.IsNullOrWhiteSpace(cell.ApiBaseUrl))
            {
                healthUrl = $"{cell.ApiBaseUrl!.TrimEnd('/')}/health";
            }

            if (healthUrl is null)
            {
                // No probe path configured yet (pre-relay) — honest Unknown, not a failure.
                cell.UpdateHealth("Unknown");
                await _dbContext.SaveChangesAsync(ct);
                return CellHealthResult.Down("No probe path configured (IngressRelayRoute/ApiBaseUrl empty).");
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var response = await _httpClient.GetAsync(healthUrl, ct);
                sw.Stop();

                if (response.IsSuccessStatusCode)
                {
                    cell.UpdateHealth("Healthy");
                    await _dbContext.SaveChangesAsync(ct);
                    _logger?.LogInformation("Health check Cell {Id} '{Code}': Healthy ({Ms}ms)", id, cell.Code, sw.ElapsedMilliseconds);
                    return CellHealthResult.Healthy(sw.ElapsedMilliseconds);
                }

                string error = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
                cell.UpdateHealth("Down");
                await _dbContext.SaveChangesAsync(ct);
                _logger?.LogWarning("Health check Cell {Id} '{Code}': Down — {Error}", id, cell.Code, error);
                return CellHealthResult.Down(error, sw.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                sw.Stop();
                cell.UpdateHealth("Down");
                await _dbContext.SaveChangesAsync(ct);
                _logger?.LogWarning(ex, "Health check Cell {Id} '{Code}': Down — unreachable", id, cell.Code);
                return CellHealthResult.Down(ex.Message, sw.ElapsedMilliseconds);
            }
        }

        public async Task<List<ShopInstance>> GetBoundInstancesAsync(Guid cellId, CancellationToken ct = default)
        {
            return await _dbContext.ShopInstances
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => s.CellId == cellId)
                .ToListAsync(ct);
        }

        public async Task<ShopInstance> EnrollShopInstanceAsync(
            Guid cellId,
            string label,
            string? baseUrl = null,
            string? healthCheckUrl = null,
            int maxTenants = 50,
            CancellationToken ct = default)
        {
            var cell = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == cellId, ct);
            if (cell is null)
                throw new InvalidOperationException($"Cell with Id '{cellId}' not found.");

            bool alreadyBound = await _dbContext.ShopInstances
                .IgnoreQueryFilters()
                .AnyAsync(s => s.CellId == cellId, ct);
            if (alreadyBound)
                throw new InvalidOperationException($"Cell '{cell.Code}' already has a bound ShopInstance (pilot invariant: 1 cell = 1 ShopInstance).");

            // Derivation (card §6.2): BaseUrl = relay route, HealthCheckUrl qua tunnel.
            baseUrl ??= string.IsNullOrWhiteSpace(cell.IngressRelayRoute)
                ? null
                : $"https://{cell.IngressRelayRoute}";
            healthCheckUrl ??= baseUrl is null ? null : $"{baseUrl}/health";
            if (baseUrl is null)
                throw new ArgumentException("BaseUrl is required when the cell has no IngressRelayRoute.", nameof(baseUrl));

            var instance = new ShopInstance(baseUrl, label, maxTenants, healthCheckUrl);
            instance.AssignCell(cellId);
            await _dbContext.ShopInstances.AddAsync(instance, ct);
            await _dbContext.SaveChangesAsync(ct);

            _logger?.LogInformation("Enrolled ShopInstance {InstanceId} for Cell {CellId} '{Code}' (baseUrl={BaseUrl})",
                instance.Id, cellId, cell.Code, instance.BaseUrl);
            return instance;
        }
    }
}
