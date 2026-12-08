using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.MembershipAggregate
{
    /// <summary>
    /// Membership Infrastructure (2026-09-29): Hồ sơ HTX — đánh dấu tenant là HTX (quyết định A1)
    /// + phiên bản Điều lệ/Điều kiện hiện hành (cho consent versioning — SRS §14).
    ///
    /// Entity (BaseEntity — không lifecycle riêng).
    /// Một tenant chỉ có TỐI ĐA 1 HtxProfile (unique index TenantId — EF config Phase 2).
    /// KHÔNG sửa TenantSettings (tránh phá 12 With methods) — đây là nơi duy nhất đánh dấu HTX.
    /// </summary>
    public class HtxProfile : BaseEntity
    {
        public string CharterVersion { get; private set; } = string.Empty;   // Phiên bản Điều lệ hiện hành
        public string TermsVersion { get; private set; } = string.Empty;     // Phiên bản điều kiện gia nhập
        public string? CharterUrl { get; private set; }                      // Link/ref tài liệu Điều lệ

        // CEE CE-1.1 (2026-12-20): Vốn điều lệ kê khai — cần cho kiểm tra trần 30%/member (Đ74.1
        // Luật HTX 2023: vốn góp 1 thành viên ≤ 30% vốn điều lệ). Nullable — HTX chưa kê khai thì
        // service bỏ qua warn-check (không block).
        public decimal? CharterCapital { get; private set; }

        // CEE CE-2.2 (2026-12-21): UC-GOV-03 — công khai báo cáo tài chính/quỹ cho thành viên
        // trên member statement (Luật HTX 2023 §III chương V — công khai minh bạch). Default false —
        // HTX/ĐH quyết định bật; CE-2.3 statement đọc flag này (false → ẩn phần tài chính).
        public bool PublishFinancialsToMembers { get; private set; }

        // EF Core requires parameterless constructor
        private HtxProfile() { }

        /// <summary>
        /// Factory: tạo hồ sơ HTX cho 1 tenant (đánh dấu tenant tham gia Membership Infrastructure).
        /// </summary>
        public static HtxProfile Create(
            TenantId htxTenantId,
            string charterVersion,
            string termsVersion,
            string? charterUrl = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(charterVersion);
            ArgumentException.ThrowIfNullOrWhiteSpace(termsVersion);

            var profile = new HtxProfile
            {
                CharterVersion = charterVersion,
                TermsVersion = termsVersion,
                CharterUrl = charterUrl
            };
            profile.SetTenantId(htxTenantId);
            return profile;
        }

        /// <summary>Cập nhật phiên bản Điều lệ hiện hành (applicant mới consent theo bản mới).</summary>
        public void UpdateCharter(string charterVersion, string? charterUrl = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(charterVersion);
            CharterVersion = charterVersion;
            CharterUrl = charterUrl;
            UpdateAudit();
        }

        /// <summary>Kê khai vốn điều lệ (Đ74.1 — theo Điều lệ/đăng ký thành lập). Null = chưa kê khai.</summary>
        public void SetCharterCapital(decimal? charterCapital)
        {
            if (charterCapital is not null && charterCapital.Value < 0)
                throw new ArgumentException("Charter capital cannot be negative.", nameof(charterCapital));
            CharterCapital = charterCapital;
            UpdateAudit();
        }

        /// <summary>UC-GOV-03: bật/tắt công khai tài chính cho thành viên (member statement CE-2.3 đọc).</summary>
        public void SetPublishFinancials(bool publish)
        {
            if (PublishFinancialsToMembers == publish) return;
            PublishFinancialsToMembers = publish;
            UpdateAudit();
        }

        /// <summary>Cập nhật phiên bản điều kiện gia nhập.</summary>
        public void UpdateTerms(string termsVersion)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(termsVersion);
            TermsVersion = termsVersion;
            UpdateAudit();
        }
    }
}
