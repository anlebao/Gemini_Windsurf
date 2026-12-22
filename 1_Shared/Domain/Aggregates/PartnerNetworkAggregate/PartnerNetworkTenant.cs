using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate
{
    /// <summary>
    /// PR5B: Tenant membership & trust policy within a regional PartnerNetwork.
    /// Platform-level under PlatformIds.PlatformTenant; never physically deleted.
    /// Single-Identity Pattern: Id = PK (Guid), no business key VO.
    /// </summary>
    public class PartnerNetworkTenant : BaseEntity
    {
        public Guid NetworkId { get; private set; }
        public Guid TenantIdValue { get; private set; }
        public PartnerNetworkTenantRole Role { get; private set; } = PartnerNetworkTenantRole.Member;
        public PartnerNetworkTenantStatus Status { get; private set; } = PartnerNetworkTenantStatus.PendingApproval;
        public bool TrustPlatformCredentials { get; private set; } = true;
        public bool TrustHtxMemberCredentials { get; private set; } = false;
        public bool TrustBusinessLicenseCredentials { get; private set; } = true;
        public DateTime JoinedAt { get; private set; }
        public Guid? ApprovedByUserId { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public DateTime? RemovedAt { get; private set; }
        public string? StatusReason { get; private set; }
        public int Version { get; private set; } = 1;

        private PartnerNetworkTenant() { }

        public static PartnerNetworkTenant Join(
            Guid networkId,
            Guid tenantIdValue,
            PartnerNetworkTenantRole role,
            Guid actorUserId)
        {
            if (networkId == Guid.Empty)
                throw new ArgumentException("NetworkId cannot be empty.", nameof(networkId));
            if (tenantIdValue == Guid.Empty)
                throw new ArgumentException("TenantIdValue cannot be empty.", nameof(tenantIdValue));
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            if (!Enum.IsDefined(role))
                throw new ArgumentException($"Invalid PartnerNetworkTenantRole: {role}.", nameof(role));

            var membership = new PartnerNetworkTenant
            {
                NetworkId = networkId,
                TenantIdValue = tenantIdValue,
                Role = role,
                Status = PartnerNetworkTenantStatus.PendingApproval,
                TrustPlatformCredentials = true,
                TrustHtxMemberCredentials = false,
                TrustBusinessLicenseCredentials = true,
                JoinedAt = DateTime.UtcNow
            };
            membership.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return membership;
        }

        public void Approve(Guid reviewerUserId)
        {
            if (reviewerUserId == Guid.Empty)
                throw new ArgumentException("ReviewerUserId cannot be empty.", nameof(reviewerUserId));

            if (Status != PartnerNetworkTenantStatus.PendingApproval && Status != PartnerNetworkTenantStatus.Suspended)
                throw new InvalidOperationException($"Cannot approve network membership in status {Status}.");

            Status = PartnerNetworkTenantStatus.Active;
            ApprovedByUserId = reviewerUserId;
            ApprovedAt = DateTime.UtcNow;
            StatusReason = null;
            Version++;
            UpdateAudit();
        }

        public void Suspend(Guid actorUserId, string reason)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            var normalizedReason = PartnerNetworkStatusReason.NormalizeAndValidate(reason, nameof(reason));

            if (Status != PartnerNetworkTenantStatus.Active)
                throw new InvalidOperationException($"Cannot suspend network membership in status {Status}. Only Active memberships can be suspended.");

            Status = PartnerNetworkTenantStatus.Suspended;
            StatusReason = normalizedReason;
            Version++;
            UpdateAudit();
        }

        public void Remove(Guid actorUserId, string reason)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            var normalizedReason = PartnerNetworkStatusReason.NormalizeAndValidate(reason, nameof(reason));

            if (Status == PartnerNetworkTenantStatus.Removed)
                throw new InvalidOperationException("Network membership is already Removed.");

            Status = PartnerNetworkTenantStatus.Removed;
            RemovedAt = DateTime.UtcNow;
            StatusReason = normalizedReason;
            Version++;
            UpdateAudit();
        }

        public void UpdateTrustPolicy(bool platform, bool htxMember, bool businessLicense, Guid actorUserId)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));

            if (Status == PartnerNetworkTenantStatus.Removed)
                throw new InvalidOperationException("Cannot update trust policy for a Removed membership.");

            TrustPlatformCredentials = platform;
            TrustHtxMemberCredentials = htxMember;
            TrustBusinessLicenseCredentials = businessLicense;
            Version++;
            UpdateAudit();
        }
    }
}
