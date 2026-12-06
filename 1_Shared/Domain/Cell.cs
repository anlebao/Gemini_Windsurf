using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain
{
    /// <summary>
    /// Edge-Cell S1/T6 (D-6 approved 2026-12-05): a Cell is one edge deployment unit —
    /// the physical shop machine running ShopERP with its local SQLite store. Platform-level
    /// routing entity (TenantId = Guid.Empty sentinel), same pattern as ShopInstance.
    /// Type distinguishes edge cells (at the shop) from regional cells (aggregation points).
    /// Query with <c>IgnoreQueryFilters()</c> — not tenant-scoped.
    /// </summary>
    public class Cell : BaseEntity
    {
        /// <summary>Stable machine-readable identity (e.g., "cell-vanan-cafe-01") — used as reconcile scope key.</summary>
        public string Code { get; private set; } = string.Empty;

        /// <summary>"edge" | "regional".</summary>
        public string Type { get; private set; } = "edge";

        /// <summary>NATS leafnode URL this cell connects through.</summary>
        public string? NatsLeafUrl { get; private set; }

        /// <summary>Base API URL of the cell's ShopERP instance.</summary>
        public string? ApiBaseUrl { get; private set; }

        /// <summary>Ingress relay route when the cell sits behind NAT (S2 relay architecture).</summary>
        public string? IngressRelayRoute { get; private set; }

        /// <summary>Physical/logical site grouping (shop location).</summary>
        public string? SiteId { get; private set; }

        /// <summary>"Active" | "Provisioning" | "Decommissioned".</summary>
        public string Status { get; private set; } = "Provisioning";

        /// <summary>Tunnel probe health: "Healthy", "Down", "Unknown" (default — pre-relay S2-2).</summary>
        public string HealthStatus { get; private set; } = "Unknown";

        /// <summary>Timestamp of the last tunnel/relay health probe.</summary>
        public DateTime? LastHealthCheck { get; private set; }

        /// <summary>PA-2: hardware fingerprint announced by the box (machine-id / MAC).</summary>
        public string? DeviceFingerprint { get; private set; }

        /// <summary>PA-2: WireGuard public key generated on-box at first boot.</summary>
        public string? DeviceWgPubkey { get; private set; }

        /// <summary>PA-2: "Pending" (announced, awaiting admin) | "Approved" (bundle ready) | "Enrolled" (bundle claimed). Manual registrations are "Enrolled".</summary>
        public string ProvisionState { get; private set; } = "Enrolled";

        /// <summary>PA-2: one-time provisioning bundle JSON — cleared after the box claims it.</summary>
        public string? ProvisionBundle { get; private set; }

        /// <summary>PA-2/Phase B: single-writer fencing epoch — incremented on each (re)approval.</summary>
        public int Generation { get; private set; } = 1;

        /// <summary>PA-2: golden image version reported by the box.</summary>
        public string? ImageVersion { get; private set; }

        /// <summary>PA-2: last announce timestamp.</summary>
        public DateTime? AnnouncedAt { get; private set; }

        /// <summary>PA-2: assigned WG tunnel IP with prefix (e.g., "10.99.0.11/24").</summary>
        public string? WgTunnelIp { get; private set; }

        private Cell() { }

        public Cell(string code, string type = "edge", string? natsLeafUrl = null, string? apiBaseUrl = null, string? siteId = null, string? ingressRelayRoute = null)
            : base(new TenantId(Guid.Empty))
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Cell code cannot be empty.", nameof(code));
            if (type is not ("edge" or "regional"))
                throw new ArgumentException("Cell type must be 'edge' or 'regional'.", nameof(type));

            Code = code;
            Type = type;
            NatsLeafUrl = natsLeafUrl;
            ApiBaseUrl = apiBaseUrl;
            SiteId = siteId;
            IngressRelayRoute = ingressRelayRoute;
        }

        /// <summary>PA-2: factory for a box announcing itself (unauthenticated) — pending until admin approves.</summary>
        public static Cell AnnouncePending(string fingerprint, string wgPubkey, string? imageVersion)
        {
            var cell = new Cell($"pending-{fingerprint[..Math.Min(92, fingerprint.Length)]}"); // unique per fingerprint (Code ≤100 chars)
            cell.DeviceFingerprint = fingerprint;
            cell.DeviceWgPubkey = wgPubkey;
            cell.ImageVersion = imageVersion;
            cell.ProvisionState = "Pending";
            cell.AnnouncedAt = DateTime.UtcNow;
            return cell;
        }

        /// <summary>PA-2: box re-announced (retry/poll) — refresh metadata, stay pending.</summary>
        public void Reannounce(string wgPubkey, string? imageVersion)
        {
            DeviceWgPubkey = wgPubkey;
            ImageVersion = imageVersion;
            AnnouncedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>PA-2: admin approved — assign identity + WG IP + provision bundle (claimable once).</summary>
        public void ApproveProvisioning(string code, string? siteId, string wgTunnelIp, string provisionBundleJson)
        {
            if (ProvisionState != "Pending")
                throw new InvalidOperationException($"Cell '{Code}' is not pending approval (ProvisionState={ProvisionState}).");
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Cell code cannot be empty.", nameof(code));
            if (string.IsNullOrWhiteSpace(wgTunnelIp))
                throw new ArgumentException("WG tunnel IP cannot be empty.", nameof(wgTunnelIp));
            if (string.IsNullOrWhiteSpace(provisionBundleJson))
                throw new ArgumentException("Provision bundle cannot be empty.", nameof(provisionBundleJson));

            Code = code;
            SiteId = siteId;
            WgTunnelIp = wgTunnelIp;
            ProvisionBundle = provisionBundleJson;
            ProvisionState = "Approved";
            Generation++;
            UpdateAudit();
        }

        /// <summary>PA-4: admin rejects a pending device — stays rejected on re-announce (pending-cap hygiene).</summary>
        public void RejectProvisioning()
        {
            if (ProvisionState != "Pending")
                throw new InvalidOperationException($"Cell '{Code}' is not pending approval (ProvisionState={ProvisionState}).");
            ProvisionState = "Rejected";
            UpdateAudit();
        }

        /// <summary>PA-2: box claims its bundle — returns JSON once, then clears it (secrets served once).</summary>
        public string? ClaimBundle()
        {
            if (ProvisionState != "Approved" || ProvisionBundle is null)
                return null;
            var bundle = ProvisionBundle;
            ProvisionBundle = null;
            ProvisionState = "Enrolled";
            Status = "Active";
            UpdateAudit();
            return bundle;
        }

        /// <summary>Update tunnel-probe health status + timestamp (S2-9 — probe wired in S2-2).</summary>
        public void UpdateHealth(string status, DateTime? checkedAt = null)
        {
            if (string.IsNullOrWhiteSpace(status))
                throw new ArgumentException("Health status cannot be empty.", nameof(status));
            HealthStatus = status;
            LastHealthCheck = checkedAt ?? DateTime.UtcNow;
            UpdateAudit();
        }

        public void Activate()
        {
            Status = "Active";
            UpdateAudit();
        }

        public void Decommission()
        {
            Status = "Decommissioned";
            UpdateAudit();
        }
    }
}
