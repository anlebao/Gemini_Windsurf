using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate
{
    /// <summary>
    /// PR5B: Regional partner network configuration (cross-tenant, platform-level under PlatformIds.PlatformTenant).
    /// Controls commercial/trust rollout policies — never acts as a customer consent boundary.
    /// Single-Identity Pattern: Id = PK (Guid), no business key VO.
    /// </summary>
    public class PartnerNetwork : BaseEntity
    {
        public string Code { get; private set; } = string.Empty;
        public string DisplayName { get; private set; } = string.Empty;
        public string RegionCode { get; private set; } = string.Empty;
        public string RegionName { get; private set; } = string.Empty;
        public Guid? ManagingHtxTenantId { get; private set; }
        public PartnerNetworkStatus Status { get; private set; } = PartnerNetworkStatus.Draft;
        public Guid CreatedByUserId { get; private set; }
        public Guid? ReviewedByUserId { get; private set; }
        public DateTime? ActivatedAt { get; private set; }
        public string? StatusReason { get; private set; }
        public int Version { get; private set; } = 1;

        private PartnerNetwork() { }

        public static PartnerNetwork Create(
            string code,
            string displayName,
            string regionCode,
            string regionName,
            Guid createdByUserId,
            Guid? managingHtxTenantId = null)
        {
            var normalizedCode = PartnerNetworkSlug.NormalizeAndValidate(code, nameof(code));

            ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
            var trimmedDisplay = displayName.Trim();
            if (trimmedDisplay.Length < 3 || trimmedDisplay.Length > 120)
                throw new ArgumentException("DisplayName must be between 3 and 120 characters.", nameof(displayName));

            ArgumentException.ThrowIfNullOrWhiteSpace(regionCode);
            var trimmedRegionCode = regionCode.Trim();
            if (trimmedRegionCode.Length < 2 || trimmedRegionCode.Length > 32)
                throw new ArgumentException("RegionCode must be between 2 and 32 characters.", nameof(regionCode));

            ArgumentException.ThrowIfNullOrWhiteSpace(regionName);
            var trimmedRegionName = regionName.Trim();
            if (trimmedRegionName.Length < 2 || trimmedRegionName.Length > 120)
                throw new ArgumentException("RegionName must be between 2 and 120 characters.", nameof(regionName));

            if (createdByUserId == Guid.Empty)
                throw new ArgumentException("CreatedByUserId cannot be empty.", nameof(createdByUserId));

            if (managingHtxTenantId.HasValue && managingHtxTenantId.Value == Guid.Empty)
                throw new ArgumentException("ManagingHtxTenantId cannot be Guid.Empty.", nameof(managingHtxTenantId));

            var network = new PartnerNetwork
            {
                Code = normalizedCode,
                DisplayName = trimmedDisplay,
                RegionCode = trimmedRegionCode,
                RegionName = trimmedRegionName,
                ManagingHtxTenantId = managingHtxTenantId,
                Status = PartnerNetworkStatus.Draft,
                CreatedByUserId = createdByUserId
            };
            network.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return network;
        }

        public void Activate(Guid reviewerUserId)
        {
            if (reviewerUserId == Guid.Empty)
                throw new ArgumentException("ReviewerUserId cannot be empty.", nameof(reviewerUserId));

            if (Status != PartnerNetworkStatus.Draft && Status != PartnerNetworkStatus.Suspended)
                throw new InvalidOperationException($"Cannot activate partner network in status {Status}.");

            Status = PartnerNetworkStatus.Active;
            ReviewedByUserId = reviewerUserId;
            ActivatedAt ??= DateTime.UtcNow;
            StatusReason = null;
            Version++;
            UpdateAudit();
        }

        public void Suspend(Guid actorUserId, string reason)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            var normalizedReason = PartnerNetworkStatusReason.NormalizeAndValidate(reason, nameof(reason));

            if (Status != PartnerNetworkStatus.Active)
                throw new InvalidOperationException($"Cannot suspend partner network in status {Status}. Only Active networks can be suspended.");

            Status = PartnerNetworkStatus.Suspended;
            ReviewedByUserId = actorUserId;
            StatusReason = normalizedReason;
            Version++;
            UpdateAudit();
        }

        public void Archive(Guid actorUserId, string reason)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            var normalizedReason = PartnerNetworkStatusReason.NormalizeAndValidate(reason, nameof(reason));

            if (Status == PartnerNetworkStatus.Archived)
                throw new InvalidOperationException("Partner network is already Archived.");

            Status = PartnerNetworkStatus.Archived;
            ReviewedByUserId = actorUserId;
            StatusReason = normalizedReason;
            Version++;
            UpdateAudit();
        }

        public void AssignManagingHtx(Guid? htxTenantId, Guid actorUserId)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));

            if (Status == PartnerNetworkStatus.Archived)
                throw new InvalidOperationException("Cannot modify an Archived partner network.");

            if (htxTenantId.HasValue && htxTenantId.Value == Guid.Empty)
                throw new ArgumentException("ManagingHtxTenantId cannot be Guid.Empty.", nameof(htxTenantId));

            ManagingHtxTenantId = htxTenantId;
            ReviewedByUserId = actorUserId;
            Version++;
            UpdateAudit();
        }
    }
}
