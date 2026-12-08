using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Chức danh quản trị trong 1 nhiệm kỳ.
    /// Luật HTX 2023 Đ62:
    /// - Party exactly-one: MemberId (thành viên chính thức) XOR ExternalName (thuê ngoài).
    /// - CHỈ Director được ExternalName (Đ62.2a) — BoardMember/Chairperson/Controller bắt buộc member.
    /// - Kiêm nhiệm cấm (Đ62.1b/2b/3b) enforce ở service layer (cần query roster hiện tại).
    /// - IsActive = EndedAt == null; kết thúc sớm qua End() (từ chức/miễn nhiệm).
    /// </summary>
    public class CoopGovernancePosition : BaseEntity
    {
        /// <summary>FK CoopGovernanceTerms.Id — nhiệm kỳ chứa chức danh.</summary>
        public Guid TermId { get; private set; }

        public CoopGovernanceRole Role { get; private set; }

        /// <summary>FK Members.Id — thành viên chính thức giữ chức danh (null khi thuê ngoài).</summary>
        public Guid? MemberId { get; private set; }

        /// <summary>Họ tên người thuê ngoài — CHỈ hợp lệ khi Role = Director (Đ62.2a).</summary>
        public string? ExternalName { get; private set; }

        /// <summary>Ngày bổ nhiệm (hiệu lực).</summary>
        public DateTime AppointedAt { get; private set; }

        public DateTime? EndedAt { get; private set; }

        public string? EndReason { get; private set; }

        public bool IsActive => EndedAt is null;

        // EF Core requires parameterless constructor
        private CoopGovernancePosition() { }

        /// <summary>
        /// Bổ nhiệm chức danh. Guard (Đ62): exactly-one party + ExternalName chỉ cho Director.
        /// OfficialMember-check + concurrency-check nằm ở service (cần DB lookup).
        /// </summary>
        public static CoopGovernancePosition Appoint(
            TenantId htxTenantId,
            Guid termId,
            CoopGovernanceRole role,
            Guid? memberId,
            string? externalName,
            DateTime appointedAt)
        {
            if (termId == Guid.Empty)
                throw new ArgumentException("TermId cannot be empty.", nameof(termId));
            if (appointedAt == default)
                throw new ArgumentException("AppointedAt is required.", nameof(appointedAt));

            var hasMember = memberId is not null && memberId.Value != Guid.Empty;
            var hasExternal = !string.IsNullOrWhiteSpace(externalName);
            if (hasMember == hasExternal)
                throw new InvalidOperationException(
                    "Governance position requires exactly one party: memberId (official member) or externalName (hired), not both or neither.");

            // Đ62.2a: chỉ Giám đốc được thuê ngoài — HĐQT/BKS bắt buộc thành viên chính thức.
            if (hasExternal && role != CoopGovernanceRole.Director)
                throw new InvalidOperationException(
                    $"Only Director may be externally hired (Đ62.2a Luật HTX 2023). Role {role} requires an official member.");

            var position = new CoopGovernancePosition
            {
                TermId = termId,
                Role = role,
                MemberId = hasMember ? memberId : null,
                ExternalName = hasExternal ? externalName!.Trim() : null,
                AppointedAt = appointedAt
            };
            position.SetTenantId(htxTenantId);
            return position;
        }

        /// <summary>Kết thúc chức danh sớm (từ chức, miễn nhiệm, hết nhiệm kỳ).</summary>
        public void End(string? reason = null, DateTime? endedAt = null)
        {
            if (EndedAt is not null) return;
            EndedAt = endedAt ?? DateTime.UtcNow;
            EndReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            UpdateAudit();
        }
    }
}
