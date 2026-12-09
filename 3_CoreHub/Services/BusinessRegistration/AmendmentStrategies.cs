using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;

namespace VanAn.CoreHub.Services.BusinessRegistration
{
    /// <summary>
    /// BR-6 (SRS §3.7, FR-13): amendment strategies — thông báo thay đổi nội dung ĐKDN/ĐKHKD/ĐKHTX.
    /// Biên bản/quyết định kèm theo chọn theo LegalForm: TNHH1/DNTN = quyết định CSH,
    /// TNHH2 = biên bản HĐTV, CP = biên bản ĐHĐCĐ, HKD = đơn cấp xã, HTX = biên bản HTX.
    /// Validation amendment nhẹ hơn new-registration: chỉ yêu cầu profile tối thiểu +
    /// AmendmentTypes (vốn/ngành cũ lấy từ tenant — prefill).
    /// </summary>
    public abstract class AmendmentStrategyBase : RegistrationStrategyBase
    {
        protected AmendmentStrategyBase(VsicCatalog c) : base(c) { }

        public override IReadOnlyList<string> ValidateProfile(
            CaseProfileData profile, IReadOnlyList<CaseMember> members,
            IReadOnlyList<CaseDocument> docs)
        {
            var errors = new List<string>();
            AddCommonProfileErrors(profile, errors);
            if (profile.AmendmentTypes.Count == 0)
                errors.Add("Phải chọn ít nhất 1 nội dung thay đổi (amendmentTypes): " +
                    "name|address|industry|capital|legal_rep|members|legal_form.");
            return errors;
        }

        public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
            => BuildGuide(@case,
                "Phòng Đăng ký kinh doanh — Sở Tài chính tỉnh/thành nơi đặt trụ sở (dangkykinhdoanh.gov.vn)",
                "50.000đ phí thông báo thay đổi (thông báo tự do + biên bản/quyết định kèm theo)");
    }

    public sealed class AmendTnhh1Strategy(VsicCatalog c) : AmendmentStrategyBase(c)
    {
        public override RegistrationProcedureDefinition Definition { get; } = new(
            "DN_AMEND_TNHH1", BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.TnhhOneMember,
            "Thay đổi ĐKDN — TNHH một thành viên",
            new[] { "cccd_front" },
            new[] { "TBDK_THAYDOI", "TBDK_QUYETDINH_CSH", "DKDN_UYQUYEN", "HD_NOP" },
            new[] { "thong_bao_thue", "cap_nhat_bien", "cap_nhat_con_dau" });
    }

    public sealed class AmendTnhh2Strategy(VsicCatalog c) : AmendmentStrategyBase(c)
    {
        public override RegistrationProcedureDefinition Definition { get; } = new(
            "DN_AMEND_TNHH2", BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.TnhhMultiMember,
            "Thay đổi ĐKDN — TNHH hai thành viên trở lên",
            new[] { "cccd_front" },
            new[] { "TBDK_THAYDOI", "TBDK_BIENBAN_HDT", "DKDN_UYQUYEN", "HD_NOP" },
            new[] { "thong_bao_thue", "cap_nhat_bien", "cap_nhat_con_dau" });
    }

    public sealed class AmendCpStrategy(VsicCatalog c) : AmendmentStrategyBase(c)
    {
        public override RegistrationProcedureDefinition Definition { get; } = new(
            "DN_AMEND_CP", BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.JointStock,
            "Thay đổi ĐKDN — Cổ phần",
            new[] { "cccd_front" },
            new[] { "TBDK_THAYDOI", "TBDK_BIENBAN_DHDCD", "DKDN_UYQUYEN", "HD_NOP" },
            new[] { "thong_bao_thue", "cap_nhat_bien", "cap_nhat_con_dau" });
    }

    public sealed class AmendDntnStrategy(VsicCatalog c) : AmendmentStrategyBase(c)
    {
        public override RegistrationProcedureDefinition Definition { get; } = new(
            "DN_AMEND_DNTN", BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.PrivateEnterprise,
            "Thay đổi ĐKDN — Doanh nghiệp tư nhân",
            new[] { "cccd_front" },
            new[] { "TBDK_THAYDOI", "TBDK_QUYETDINH_CSH", "HD_NOP" },
            new[] { "thong_bao_thue", "cap_nhat_bien" });
    }

    /// <summary>HKD: đơn thay đổi nộp UBND cấp xã (Mẫu 01 TT 68/2025 reuse).</summary>
    public sealed class AmendHkdStrategy(VsicCatalog c) : AmendmentStrategyBase(c)
    {
        public override RegistrationProcedureDefinition Definition { get; } = new(
            "HKD_AMEND", BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.HouseholdBusiness,
            "Thay đổi đăng ký hộ kinh doanh",
            new[] { "cccd_front" },
            new[] { "HKD_GIAYDENNGHI", "HKD_BIENBAN_HOGIADINH", "HKD_UYQUYEN_CHUHO" },
            new[] { "khai_thue_hkd", "cap_nhat_bien" });

        public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
            => BuildGuide(@case,
                "UBND xã/phường/đặc khu nơi đăng ký hộ kinh doanh",
                "Miễn phí cấp xã (kiểm chứng TT 68/2025 khi triển khai)");
    }

    public sealed class AmendHtxStrategy(VsicCatalog c) : AmendmentStrategyBase(c)
    {
        public override RegistrationProcedureDefinition Definition { get; } = new(
            "HTX_AMEND", BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.Cooperative,
            "Thay đổi đăng ký hợp tác xã",
            new[] { "cccd_front" },
            new[] { "TBDK_THAYDOI", "TBDK_BIENBAN_HTX", "HD_NOP" },
            new[] { "thong_bao_thue", "cap_nhat_so_bo_htx" });
    }
}
