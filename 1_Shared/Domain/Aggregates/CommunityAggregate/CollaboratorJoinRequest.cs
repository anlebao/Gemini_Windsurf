using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CommunityAggregate
{
    /// <summary>
    /// CE-2.5 (2026-12-09): Self-service collaborator activation — intent của customer
    /// muốn làm Shipper/Salesman cho 1 tenant (HTX/shop). Owner duyệt → CommunityRole được activate.
    ///
    /// Lifecycle: Draft → Submitted → Approved | Rejected (v1 không NeedInfo).
    /// Data integrity:
    /// - BaseEntity.TenantId = tenant đích (FK Tenants.Id — multi-tenancy tự động).
    /// - CustomerId = customer xin làm cộng tác viên (FK Customers.Id).
    /// - Không xóa vật lý — chỉ chuyển trạng thái.
    /// - Duplicate guard ở service: chỉ 1 request active (Draft/Submitted) per (tenant, customer, role).
    /// </summary>
    public class CollaboratorJoinRequest : AggregateRoot
    {
        public Guid CustomerId { get; private set; }
        public CommunityRoleType DesiredRole { get; private set; }
        public CollaboratorJoinRequestStatus Status { get; private set; } = CollaboratorJoinRequestStatus.Draft;
        public string? Note { get; private set; }

        public DateTime? SubmittedAt { get; private set; }
        public Guid? ReviewedByUserId { get; private set; }
        public DateTime? ReviewedAt { get; private set; }
        public string? RejectionReason { get; private set; }

        private CollaboratorJoinRequest() { }

        /// <summary>Tạo intent ở trạng thái Draft — service gọi Submit() khi customer gửi ngay.</summary>
        public static CollaboratorJoinRequest Create(
            TenantId targetTenantId,
            Guid customerId,
            CommunityRoleType desiredRole,
            string? note = null)
        {
            if (targetTenantId is null || targetTenantId.Value == Guid.Empty)
                throw new ArgumentException("Target tenant cannot be empty.", nameof(targetTenantId));
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (!Enum.IsDefined(desiredRole))
                throw new ArgumentException("DesiredRole must be Shipper or Salesman.", nameof(desiredRole));

            var request = new CollaboratorJoinRequest
            {
                CustomerId = customerId,
                DesiredRole = desiredRole,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                Status = CollaboratorJoinRequestStatus.Draft
            };
            request.SetTenantId(targetTenantId);
            return request;
        }

        /// <summary>Customer gửi intent: Draft → Submitted.</summary>
        public void Submit()
        {
            if (Status != CollaboratorJoinRequestStatus.Draft)
                throw new InvalidOperationException($"Cannot submit join request in status {Status}. Only Draft requests can be submitted.");

            Status = CollaboratorJoinRequestStatus.Submitted;
            SubmittedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>Owner duyệt: Submitted → Approved. Service activate CommunityRole trong cùng unit of work.</summary>
        public void Approve(Guid reviewedByUserId)
        {
            if (Status != CollaboratorJoinRequestStatus.Submitted)
                throw new InvalidOperationException($"Cannot approve join request in status {Status}. Only Submitted requests can be approved.");
            if (reviewedByUserId == Guid.Empty)
                throw new ArgumentException("ReviewedByUserId cannot be empty.", nameof(reviewedByUserId));

            Status = CollaboratorJoinRequestStatus.Approved;
            ReviewedByUserId = reviewedByUserId;
            ReviewedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>Owner từ chối: Submitted → Rejected, kèm lý do (audit trail).</summary>
        public void Reject(Guid reviewedByUserId, string reason)
        {
            if (Status != CollaboratorJoinRequestStatus.Submitted)
                throw new InvalidOperationException($"Cannot reject join request in status {Status}. Only Submitted requests can be rejected.");
            if (reviewedByUserId == Guid.Empty)
                throw new ArgumentException("ReviewedByUserId cannot be empty.", nameof(reviewedByUserId));
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);

            Status = CollaboratorJoinRequestStatus.Rejected;
            ReviewedByUserId = reviewedByUserId;
            ReviewedAt = DateTime.UtcNow;
            RejectionReason = reason.Trim();
            UpdateAudit();
        }

        public bool IsActiveReview() => Status is CollaboratorJoinRequestStatus.Draft or CollaboratorJoinRequestStatus.Submitted;
    }

    public enum CollaboratorJoinRequestStatus
    {
        Draft = 0,
        Submitted = 1,
        Approved = 2,
        Rejected = 3
    }
}
