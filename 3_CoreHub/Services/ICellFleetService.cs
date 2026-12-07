using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): Fleet registry service for edge cells.
    /// Platform-level CRUD + status toggle + tunnel-probe health.
    /// Cell is a platform-level entity (TenantId = Guid.Empty sentinel) — queries
    /// use IgnoreQueryFilters() to bypass the multi-tenancy query filter.
    /// DB Cells table is the source of truth for the admin fleet view (S2-9
    /// decision: DB-only + seed; cells.json remains the pipeline input for S2-7).
    /// </summary>
    public interface ICellFleetService
    {
        /// <summary>Register a new cell. Validates unique Code + type (edge|regional).</summary>
        Task<Cell> RegisterAsync(
            string code,
            string type = "edge",
            string? natsLeafUrl = null,
            string? apiBaseUrl = null,
            string? siteId = null,
            string? ingressRelayRoute = null,
            CancellationToken ct = default);

        /// <summary>Gets a Cell by Id. Returns null if not found.</summary>
        Task<Cell?> GetByIdAsync(Guid id, CancellationToken ct = default);

        /// <summary>Gets a Cell by its stable machine-readable Code. Returns null if not found.</summary>
        Task<Cell?> GetByCodeAsync(string code, CancellationToken ct = default);

        /// <summary>Lists all Cells (including decommissioned).</summary>
        Task<List<Cell>> GetAllAsync(CancellationToken ct = default);

        /// <summary>Activates a Cell (Status → "Active"). Returns false if not found.</summary>
        Task<bool> ActivateAsync(Guid id, CancellationToken ct = default);

        /// <summary>Decommissions a Cell (Status → "Decommissioned"). Returns false if not found.</summary>
        Task<bool> DecommissionAsync(Guid id, CancellationToken ct = default);

        /// <summary>
        /// Probes the cell health endpoint (IngressRelayRoute/health or ApiBaseUrl/health).
        /// Updates HealthStatus + LastHealthCheck on the entity. Saves changes.
        /// </summary>
        Task<CellHealthResult> CheckHealthAsync(Guid id, CancellationToken ct = default);

        /// <summary>
        /// Lists ShopInstances bound to this cell (ShopInstance.CellId == id).
        /// Tenant placement semantics (PO approved 2026-12-05): Tenant → ShopInstance → Cell.
        /// </summary>
        Task<List<ShopInstance>> GetBoundInstancesAsync(Guid cellId, CancellationToken ct = default);

        /// <summary>
        /// Lists tenants placed on this cell (Tenant.CellId == id), with their
        /// ShopInstance link — admin tenancy visibility ("tenant nào thuộc cell nào").
        /// </summary>
        Task<List<CellTenantInfo>> GetBoundTenantsAsync(Guid cellId, CancellationToken ct = default);

        /// <summary>
        /// Cell enrollment (S2-3, PO approved 2026-12-05): creates the ShopInstance that
        /// represents this cell's ShopERP — atomic with CellId set at creation.
        /// Invariant pilot: 1 cell = 1 ShopInstance. BaseUrl/HealthCheckUrl default to the
        /// cell's IngressRelayRoute (public ingress via WG tunnel — S2-2).
        /// Throws: InvalidOperationException (cell missing or already bound),
        /// ArgumentException (label empty, or no baseUrl and cell has no IngressRelayRoute).
        /// </summary>
        Task<ShopInstance> EnrollShopInstanceAsync(
            Guid cellId,
            string label,
            string? baseUrl = null,
            string? healthCheckUrl = null,
            int maxTenants = 50,
            CancellationToken ct = default);

        /// <summary>
        /// PA-2 zero-touch provisioning: a box announces itself (unauthenticated endpoint).
        /// Idempotent — same fingerprint returns the same pending Cell (metadata refreshed).
        /// Throws: ArgumentException (invalid fingerprint/pubkey),
        /// InvalidOperationException (pending cap reached — abuse guard).
        /// </summary>
        Task<Cell> AnnounceDeviceAsync(
            string fingerprint,
            string wgPubkey,
            string? imageVersion = null,
            CancellationToken ct = default);

        /// <summary>PA-2: box polls its provision state. Null = unknown fingerprint.</summary>
        Task<Cell?> GetProvisionStatusAsync(string fingerprint, CancellationToken ct = default);

        /// <summary>
        /// PA-2: admin approves a pending box — assigns code/siteId, allocates WG tunnel IP,
        /// renders the one-time provision bundle, auto-enrolls the bound ShopInstance.
        /// Throws: InvalidOperationException (not found or not pending).
        /// </summary>
        Task<Cell> ApproveDeviceAsync(
            Guid cellId,
            string? code = null,
            string? siteId = null,
            CancellationToken ct = default);

        /// <summary>
        /// PA-4: admin rejects a pending device — stays Rejected on re-announce
        /// (pending-cap hygiene; rejected devices are excluded from approval).
        /// Throws: InvalidOperationException (not found or not pending).
        /// </summary>
        Task<Cell> RejectDeviceAsync(Guid cellId, CancellationToken ct = default);

        /// <summary>
        /// PA-2: box claims its provision bundle — returned exactly once (secrets served once);
        /// after claim the cell is Enrolled and the bundle is cleared. Null = no claimable bundle.
        /// </summary>
        Task<string?> ClaimProvisionBundleAsync(string fingerprint, CancellationToken ct = default);

        /// <summary>
        /// PA-3: desired WG peer set for the hub-agent reconcile loop — all cells with a
        /// device pubkey + allocated tunnel IP that are not pending/decommissioned.
        /// Add-only semantics; hub-agent diffs against `wg show wg0 peers`.
        /// </summary>
        Task<List<WgPeerInfo>> GetWgPeersAsync(CancellationToken ct = default);
    }

    /// <summary>PA-3: one desired WG peer on the hub (pubkey + tunnel IP host, no prefix).</summary>
    public sealed record WgPeerInfo(string Pubkey, string WgIp);

    /// <summary>One tenant bound to a cell — name + optional ShopInstance placement.</summary>
    public sealed record CellTenantInfo(Guid TenantId, string Name, Guid? ShopInstanceId);
}
