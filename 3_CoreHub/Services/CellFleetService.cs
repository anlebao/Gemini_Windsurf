using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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
        /// <summary>PA-2: max pending devices held before announce is rejected (abuse guard).</summary>
        public const int MaxPendingDevices = 500;

        /// <summary>PA-2: WG tunnel IPs are allocated from 10.99.0.11 up — .1 hub, .2 gateway, .3-.10 reserved for infra/lab.</summary>
        private const int WgIpAllocationStart = 11;

        private readonly IVanAnDbContext _dbContext;
        private readonly HttpClient _httpClient;
        private readonly ILogger<CellFleetService>? _logger;
        private readonly IConfiguration? _configuration;

        public CellFleetService(IVanAnDbContext dbContext, HttpClient httpClient, ILogger<CellFleetService>? logger = null, IConfiguration? configuration = null)
        {
            _dbContext = dbContext;
            _httpClient = httpClient;
            _logger = logger;
            _configuration = configuration;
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

        public async Task<List<CellTenantInfo>> GetBoundTenantsAsync(Guid cellId, CancellationToken ct = default)
        {
            return await _dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.CellId == cellId)
                .OrderBy(t => t.Name)
                .Select(t => new CellTenantInfo(t.Id.Value, t.Name, t.ShopInstanceId))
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

        // ── PA-2: zero-touch provisioning (announce → approve → claim) ──────────

        public async Task<Cell> AnnounceDeviceAsync(
            string fingerprint,
            string wgPubkey,
            string? imageVersion = null,
            CancellationToken ct = default)
        {
            ValidateFingerprint(fingerprint);
            if (string.IsNullOrWhiteSpace(wgPubkey))
                throw new ArgumentException("WG public key cannot be empty.", nameof(wgPubkey));

            var existing = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.DeviceFingerprint == fingerprint, ct);
            if (existing is not null)
            {
                // Idempotent: refresh metadata (AnnouncedAt doubles as last-seen heartbeat
                // for enrolled boxes — cell-agent re-announces every heartbeat interval).
                existing.Reannounce(wgPubkey, imageVersion);
                await _dbContext.SaveChangesAsync(ct);
                return existing;
            }

            int pendingCount = await _dbContext.Cells
                .IgnoreQueryFilters()
                .CountAsync(c => c.ProvisionState == "Pending", ct);
            if (pendingCount >= MaxPendingDevices)
                throw new InvalidOperationException($"Pending device cap reached ({MaxPendingDevices}). Rejecting announce.");

            var cell = Cell.AnnouncePending(fingerprint, wgPubkey, imageVersion);
            await _dbContext.Cells.AddAsync(cell, ct);
            await _dbContext.SaveChangesAsync(ct);

            _logger?.LogInformation("Device announced: fingerprint={Fingerprint} → pending Cell {Id}", fingerprint, cell.Id);
            return cell;
        }

        public async Task<Cell?> GetProvisionStatusAsync(string fingerprint, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(fingerprint))
                return null;
            return await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.DeviceFingerprint == fingerprint, ct);
        }

        public async Task<Cell> ApproveDeviceAsync(
            Guid cellId,
            string? code = null,
            string? siteId = null,
            CancellationToken ct = default)
        {
            var cell = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == cellId, ct);
            if (cell is null)
                throw new InvalidOperationException($"Cell with Id '{cellId}' not found.");
            if (cell.ProvisionState != "Pending")
                throw new InvalidOperationException($"Cell '{cell.Code}' is not pending approval (ProvisionState={cell.ProvisionState}).");

            code ??= $"cell-{cell.DeviceFingerprint![..Math.Min(8, cell.DeviceFingerprint.Length)]}";
            bool codeTaken = await _dbContext.Cells
                .IgnoreQueryFilters()
                .AnyAsync(c => c.Code == code && c.Id != cellId, ct);
            if (codeTaken)
                throw new InvalidOperationException($"Cell code '{code}' is already in use.");

            string wgTunnelIp = await AllocateWgTunnelIpAsync(ct);
            string wgHost = wgTunnelIp.Split('/')[0];

            // Auto-enroll the bound ShopInstance (pilot invariant: 1 cell = 1 ShopInstance).
            // Mini cell has no public ingress — base URL is the WG tunnel address.
            var instance = await EnrollShopInstanceAsync(
                cellId, code, baseUrl: $"http://{wgHost}:5000", healthCheckUrl: $"http://{wgHost}:5000/health", ct: ct);

            string bundle = JsonSerializer.Serialize(new
            {
                cellCode = code,
                cellId = cell.Id,
                shopInstanceId = instance.Id,
                wgTunnelIp,
                allowedIps = "10.99.0.0/24",
                hubEndpoint = _configuration?["EdgeCell:HubEndpoint"] ?? "34.101.99.143:51820",
                // Fleet hub pubkey — same class of value as hubEndpoint (public, not secret).
                hubPublicKey = _configuration?["EdgeCell:HubPublicKey"] ?? "1Lgt4gmq5iM6VkcDpaLIdzfgum3rjc3Wu0kBcwrgbXo=",
                natsLeafHub = _configuration?["EdgeCell:NatsLeafHub"] ?? "nats://10.99.0.1:7422",
                gatewayBaseUrl = _configuration?["EdgeCell:GatewayBaseUrl"] ?? "https://api2.khachvip.online",
                env = new
                {
                    CELL_ID = cell.Id.ToString(),
                    CELL_CODE = code,
                    SHOP_INSTANCE_ID = instance.Id.ToString()
                },
                resticRepository = $"gs:vanan-edge-lab-backup:/restic/{code}",
                secrets = new
                {
                    resticPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)),
                    // Shared JWT secret — cell ShopERP validates staff JWTs locally (offline auth).
                    // Gateway config key is Jwt:Secret (env JWT_SECRET_KEY maps to it inside the
                    // container — the raw env name is NOT visible to Configuration).
                    jwtSecretKey = _configuration?["EdgeCell:JwtSecretKey"] ?? _configuration?["Jwt:Secret"] ?? "",
                    // Backup SA — fleet-shared for v1 (retention lock protects snapshots);
                    // per-cell SA automation = Phase B hardening. Empty when not configured.
                    saJson = _configuration?["EdgeCell:BackupSaJson"] ?? ""
                }
            });

            cell.ApproveProvisioning(code, siteId, wgTunnelIp, bundle);
            await _dbContext.SaveChangesAsync(ct);

            _logger?.LogInformation("Approved device {Fingerprint} → Cell '{Code}' wg={WgIp}", cell.DeviceFingerprint, code, wgTunnelIp);
            return cell;
        }

        public async Task<Cell> RejectDeviceAsync(Guid cellId, CancellationToken ct = default)
        {
            var cell = await _dbContext.Cells
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == cellId, ct);
            if (cell is null)
                throw new InvalidOperationException($"Cell with Id '{cellId}' not found.");

            cell.RejectProvisioning();
            await _dbContext.SaveChangesAsync(ct);
            _logger?.LogInformation("Rejected pending device {Fingerprint} (Cell {Id})", cell.DeviceFingerprint, cell.Id);
            return cell;
        }

        public async Task<string?> ClaimProvisionBundleAsync(string fingerprint, CancellationToken ct = default)
        {
            var cell = await GetProvisionStatusAsync(fingerprint, ct);
            if (cell is null)
                return null;

            var bundle = cell.ClaimBundle();
            if (bundle is not null)
            {
                await _dbContext.SaveChangesAsync(ct);
                _logger?.LogInformation("Cell '{Code}' ({Id}) claimed its provision bundle → Enrolled", cell.Code, cell.Id);
            }
            return bundle;
        }

        public async Task<List<WgPeerInfo>> GetWgPeersAsync(CancellationToken ct = default)
        {
            var cells = await _dbContext.Cells
                .IgnoreQueryFilters()
                .Where(c => c.DeviceWgPubkey != null && c.WgTunnelIp != null
                    && c.ProvisionState != "Pending" && c.Status != "Decommissioned")
                .Select(c => new { c.DeviceWgPubkey, c.WgTunnelIp })
                .ToListAsync(ct);
            return cells
                .Select(c => new WgPeerInfo(c.DeviceWgPubkey!, c.WgTunnelIp!.Split('/')[0]))
                .ToList();
        }

        private async Task<string> AllocateWgTunnelIpAsync(CancellationToken ct)
        {
            var used = await _dbContext.Cells
                .IgnoreQueryFilters()
                .Where(c => c.WgTunnelIp != null)
                .Select(c => c.WgTunnelIp!)
                .ToListAsync(ct);
            var usedHosts = used
                .Select(ip => ip.Split('/')[0])
                .Where(ip => ip.StartsWith("10.99.0.", StringComparison.Ordinal))
                .Select(ip => int.TryParse(ip[8..], out int n) ? n : -1)
                .Where(n => n > 0)
                .ToHashSet();

            int host = WgIpAllocationStart;
            while (usedHosts.Contains(host)) host++;
            return $"10.99.0.{host}/24";
        }

        private static void ValidateFingerprint(string fingerprint)
        {
            if (string.IsNullOrWhiteSpace(fingerprint))
                throw new ArgumentException("Device fingerprint cannot be empty.", nameof(fingerprint));
            if (fingerprint.Length is < 8 or > 128)
                throw new ArgumentException("Device fingerprint must be 8–128 characters.", nameof(fingerprint));
            if (fingerprint.Any(ch => !char.IsLetterOrDigit(ch) && ch is not (':' or '-' or '_')))
                throw new ArgumentException("Device fingerprint contains invalid characters.", nameof(fingerprint));
        }
    }
}
