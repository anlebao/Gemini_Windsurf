using VanAn.Shared.Domain.Common;
namespace VanAn.Shared.Domain.Aggregates.MembershipAggregate
{
    /// <summary>
    /// HTX Admission Rules (task card: htx_admission_rules — user approved Gate 5, 2026-12-24).
    /// Điều kiện kết nạp thành viên machine-checkable, per-HTX + per-loại-thành-viên, versioned theo EffectiveFrom.
    /// Quyết định thiết kế theo user answers 2026-12-24:
    /// - KHÔNG có MinCapitalCommitment (OQ#1: officer nhập vốn cam kết sau duyệt → rule vốn không check tại approve)
    /// - AllowedRegions = cảnh báo mềm (OQ#2: Region free-text không match chắc chắn)
    /// - KHÔNG retroactive (OQ#3: chỉ enforce hồ sơ mới)
    /// - Owner HTX tự cấu hình (OQ#4)
    /// Phân biệt với HtxProfile.TermsVersion: Terms là VĂN BẢN applicant consent;
    /// RuleSet là ĐIỀU KIỆN hệ thống enforce khi approve — bổ sung nhau, không thay thế.
    /// </summary>
    public class HtxAdmissionRuleSet : BaseEntity
    {
        public MembershipType AppliesToMembershipType { get; private set; }

        /// <summary>Mức xác minh danh tính tối thiểu (null = không yêu cầu). Hard-block.</summary>
        public IdentityVerificationLevel? RequiredVerificationLevel { get; private set; }

        /// <summary>Phí/vốn gia nhập phải Satisfied trước approve. Hard-block khi bật.</summary>
        public bool CapitalFeeMustBeSatisfied { get; private set; }

        /// <summary>Khu vực được phép, phân tách bởi ';' (null/rỗng = không giới hạn). SOFT-warning vì Region free-text.</summary>
        public string? AllowedRegions { get; private set; }

        /// <summary>Vai trò dự kiến được phép — enum int values phân tách bởi ';' (null/rỗng = không giới hạn). Hard-block.</summary>
        public string? AllowedExpectedRoles { get; private set; }

        /// <summary>Trần số thành viên active cùng loại (null = không trần). Hard-block.</summary>
        public int? MaxActiveMembers { get; private set; }

        public DateTime EffectiveFrom { get; private set; }
        public bool IsActive { get; private set; } = true;

        private HtxAdmissionRuleSet() { }

        public static HtxAdmissionRuleSet Create(
            TenantId htxTenantId,
            MembershipType appliesToMembershipType,
            DateTime effectiveFrom,
            IdentityVerificationLevel? requiredVerificationLevel = null,
            bool capitalFeeMustBeSatisfied = false,
            string? allowedRegions = null,
            string? allowedExpectedRoles = null,
            int? maxActiveMembers = null)
        {
            if (maxActiveMembers is not null && maxActiveMembers.Value <= 0)
                throw new ArgumentException("Max active members must be positive.", nameof(maxActiveMembers));
            ValidateRoleList(allowedExpectedRoles);

            var ruleSet = new HtxAdmissionRuleSet
            {
                AppliesToMembershipType = appliesToMembershipType,
                RequiredVerificationLevel = requiredVerificationLevel,
                CapitalFeeMustBeSatisfied = capitalFeeMustBeSatisfied,
                AllowedRegions = string.IsNullOrWhiteSpace(allowedRegions) ? null : allowedRegions.Trim(),
                AllowedExpectedRoles = string.IsNullOrWhiteSpace(allowedExpectedRoles) ? null : allowedExpectedRoles.Trim(),
                MaxActiveMembers = maxActiveMembers,
                EffectiveFrom = effectiveFrom,
                IsActive = true
            };
            ruleSet.SetTenantId(htxTenantId);
            return ruleSet;
        }

        public void Update(
            IdentityVerificationLevel? requiredVerificationLevel,
            bool capitalFeeMustBeSatisfied,
            string? allowedRegions,
            string? allowedExpectedRoles,
            int? maxActiveMembers)
        {
            if (maxActiveMembers is not null && maxActiveMembers.Value <= 0)
                throw new ArgumentException("Max active members must be positive.", nameof(maxActiveMembers));
            ValidateRoleList(allowedExpectedRoles);

            RequiredVerificationLevel = requiredVerificationLevel;
            CapitalFeeMustBeSatisfied = capitalFeeMustBeSatisfied;
            AllowedRegions = string.IsNullOrWhiteSpace(allowedRegions) ? null : allowedRegions.Trim();
            AllowedExpectedRoles = string.IsNullOrWhiteSpace(allowedExpectedRoles) ? null : allowedExpectedRoles.Trim();
            MaxActiveMembers = maxActiveMembers;
            UpdateAudit();
        }

        public void Deactivate()
        {
            if (!IsActive) return;
            IsActive = false;
            UpdateAudit();
        }

        /// <summary>Parse AllowedRegions thành list — null/rỗng → empty (không giới hạn).</summary>
        public IReadOnlyList<string> ParseAllowedRegions() =>
            string.IsNullOrWhiteSpace(AllowedRegions)
                ? Array.Empty<string>()
                : AllowedRegions.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>Parse AllowedExpectedRoles thành list enum — null/rỗng → empty (không giới hạn).</summary>
        public IReadOnlyList<ExpectedRole> ParseAllowedRoles()
        {
            if (string.IsNullOrWhiteSpace(AllowedExpectedRoles)) return Array.Empty<ExpectedRole>();
            var result = new List<ExpectedRole>();
            foreach (var part in AllowedExpectedRoles.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Enum.TryParse<ExpectedRole>(part, out var role)) result.Add(role);
            }
            return result;
        }

        private static void ValidateRoleList(string? allowedExpectedRoles)
        {
            if (string.IsNullOrWhiteSpace(allowedExpectedRoles)) return;
            foreach (var part in allowedExpectedRoles.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Enum.TryParse<ExpectedRole>(part, out _))
                    throw new ArgumentException($"Invalid expected role value: '{part}'. Use enum names separated by ';'.", nameof(allowedExpectedRoles));
            }
        }
    }
}
