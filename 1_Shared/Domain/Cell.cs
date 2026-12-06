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
