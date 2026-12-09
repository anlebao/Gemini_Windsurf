using System.Text;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;

namespace VanAn.CoreHub.Services.BusinessRegistration;

// ── BR-2: 6 strategies đăng ký mới (SRS §3.3, task card §2.2) ──────────────
// Amendment strategies → BR-6. HTX ngưỡng ≥7 [G10 — verify NĐ 295/2026 trước deploy].

/// <summary>
/// Base strategy — luật chung: profile tối thiểu + CSHL (DN) + capital consistency.
/// ValidateProfile trả list lỗi tiếng Việt (sysadmin đọc sửa trực tiếp).
/// </summary>
public abstract class RegistrationStrategyBase : IRegistrationProcedureStrategy
{
    public abstract RegistrationProcedureDefinition Definition { get; }

    /// <summary>Doanh nghiệp (không phải HKD/HTX) → áp dụng rule CSHL + vốn ĐL.</summary>
    protected virtual bool IsEnterprise => true;

    public virtual IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile,
        IReadOnlyList<CaseMember> members,
        IReadOnlyList<CaseDocument> docs)
    {
        var errors = new List<string>();
        AddCommonProfileErrors(profile, errors);
        if (IsEnterprise) AddEnterpriseErrors(profile, members, errors);
        return errors;
    }

    /// <summary>Profile tối thiểu mọi loại hình: tên phương án + trụ sở/địa điểm.</summary>
    protected static void AddCommonProfileErrors(CaseProfileData p, List<string> errors)
    {
        if (p.ProposedNames.Count == 0 || p.ProposedNames.All(string.IsNullOrWhiteSpace))
            errors.Add("Cần ít nhất 1 phương án tên (proposedNames).");
        if (string.IsNullOrWhiteSpace(p.HeadquartersAddress))
            errors.Add("Thiếu địa chỉ trụ sở / địa điểm kinh doanh (headquartersAddress).");
    }

    /// <summary>Luật chung DN: vốn ĐL + VSIC + CSHL (FR-04).</summary>
    protected static void AddEnterpriseErrors(CaseProfileData p, IReadOnlyList<CaseMember> members, List<string> errors)
    {
        if (p.CharterCapital is null or <= 0)
            errors.Add("Vốn điều lệ (charterCapital) phải > 0.");
        if (p.VsicCodes.Count == 0)
            errors.Add("Chưa chọn mã ngành nghề VSIC cấp 4 (vsicCodes).");

        // CSHL — NĐ 168/2025: ≥1 IsBeneficialOwner hoặc khai "không có cá nhân chi phối"
        if (!members.Any(m => m.IsBeneficialOwner) && !p.DeclaredNoBeneficialOwner)
            errors.Add("Phải khai ≥1 chủ sở hữu hưởng lợi (CSHL) hoặc khai báo không có cá nhân chi phối (declaredNoBeneficialOwner).");

        // Tổng vốn góp = vốn điều lệ; tổng % ≤ 100 (chỉ kiểm khi member có nhập)
        if (members.Count > 0 && p.CharterCapital is > 0)
        {
            var shares = members.Where(m => m.CapitalShare.HasValue).Select(m => m.CapitalShare!.Value).ToList();
            if (shares.Count == members.Count && shares.Sum() != p.CharterCapital.Value)
                errors.Add($"Tổng vốn góp ({shares.Sum():N0}) không bằng vốn điều lệ ({p.CharterCapital.Value:N0}).");
        }
        var pctSum = members.Where(m => m.SharePercent.HasValue).Sum(m => m.SharePercent!.Value);
        if (pctSum > 100m)
            errors.Add($"Tổng tỷ lệ góp vốn ({pctSum:N1}%) vượt quá 100%.");
    }

    /// <summary>Doc bắt buộc tồn tại trong case docs (dùng cho HKD/HTX rules đặc thù).</summary>
    protected static bool HasDoc(IReadOnlyList<CaseDocument> docs, string kind)
        => docs.Any(d => string.Equals(d.DocKind, kind, StringComparison.OrdinalIgnoreCase) && !d.IsDeleted);

    /// <summary>Params chung — BR-3 sẽ mở rộng per-template.</summary>
    public virtual IReadOnlyDictionary<string, string> BuildTemplateParams(
        BusinessRegistrationCase @case, IReadOnlyList<CaseMember> members)
    {
        var p = CaseProfileData.TryParse(@case.ProfileJson) ?? new CaseProfileData();
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ten_doanh_nghiep"] = p.ProposedNames.FirstOrDefault() ?? "",
            ["tru_so"] = p.HeadquartersAddress ?? "",
            ["von_dieu_le"] = p.CharterCapital?.ToString("N0") ?? "",
            ["nganh_nghe"] = string.Join("; ", p.VsicCodes),
            ["dai_dien_phap_luat"] = p.LegalRepresentativeName ?? "",
        };
        return dict;
    }

    public abstract string BuildSubmissionGuide(BusinessRegistrationCase @case);

    /// <summary>Guide chung — cơ quan nộp + mode + alias mail.</summary>
    protected string BuildGuide(BusinessRegistrationCase @case, string authority, string feeNote)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## Hướng dẫn nộp — {Definition.Name}");
        sb.AppendLine();
        sb.AppendLine($"**Cơ quan tiếp nhận:** {authority}");
        sb.AppendLine($"**Lệ phí:** {feeNote}");
        sb.AppendLine();
        sb.AppendLine("**Giấy tờ kèm theo:**");
        foreach (var d in Definition.RequiredDocKinds) sb.AppendLine($"- {d}");
        foreach (var t in Definition.DossierTemplateCodes) sb.AppendLine($"- {t} (bản in)");
        sb.AppendLine();
        if (@case.SubMode == BusinessRegistrationCase.SubmissionMode.Service)
        {
            sb.AppendLine("**Chế độ nộp:** Đội dịch vụ nộp hộ — bắt buộc kèm `DKDN_UYQUYEN` + người được ủy quyền xác thực VNeID tài khoản nộp.");
        }
        else
        {
            sb.AppendLine("**Chế độ nộp:** Chủ hộ/chủ DN tự nộp — đăng nhập cổng bằng tài khoản định danh VNeID mức 2.");
        }
        if (!string.IsNullOrWhiteSpace(@case.CaseMailAlias))
        {
            sb.AppendLine();
            sb.AppendLine($"**Email liên hệ trên cổng:** `{@case.CaseMailAlias}` — phản hồi của cơ quan sẽ tự động cập nhật vào hồ sơ này.");
        }
        return sb.ToString();
    }
}

public sealed class NewTnhh1Strategy : RegistrationStrategyBase
{
    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_TNHH1", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.TnhhOneMember,
        "Thành lập TNHH một thành viên",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI", "DKDN_DIEULE_TNHH1", "DKDN_DS_CSHL", "DKDN_UYQUYEN", "HD_NOP" },
        new[] { "khac_dau", "treo_bien", "cks_token", "tk_ngan_hang", "khai_thue_dau", "gop_von_90n" });

    public override IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile, IReadOnlyList<CaseMember> members, IReadOnlyList<CaseDocument> docs)
    {
        var errors = base.ValidateProfile(profile, members, docs).ToList();
        if (members.Count != 1)
            errors.Add("TNHH một thành viên phải có đúng 1 thành viên (chủ sở hữu).");
        else if (!members[0].IsLegalRepresentative)
            errors.Add("Thành viên duy nhất phải là chủ sở hữu / đại diện pháp luật (isLegalRepresentative).");
        return errors;
    }

    public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
        => BuildGuide(@case, "Phòng Đăng ký kinh doanh — Sở Tài chính tỉnh/thành nơi đặt trụ sở (dangkykinhdoanh.gov.vn)", "50.000đ phí ĐKDN + 300.000đ/năm lệ phí môn bài");
}

public sealed class NewTnhh2Strategy : RegistrationStrategyBase
{
    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_TNHH2", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.TnhhMultiMember,
        "Thành lập TNHH hai thành viên trở lên",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI", "DKDN_DIEULE_TNHH2", "DKDN_DS_THANHVIEN", "DKDN_DS_CSHL", "DKDN_UYQUYEN", "HD_NOP" },
        new[] { "khac_dau", "treo_bien", "cks_token", "tk_ngan_hang", "khai_thue_dau", "gop_von_90n" });

    public override IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile, IReadOnlyList<CaseMember> members, IReadOnlyList<CaseDocument> docs)
    {
        var errors = base.ValidateProfile(profile, members, docs).ToList();
        if (members.Count < 2)
            errors.Add("TNHH hai thành viên trở lên phải có ≥2 thành viên.");
        if (members.Count > 0 && !members.Any(m => m.IsLegalRepresentative))
            errors.Add("Cần chỉ định ≥1 người đại diện pháp luật (isLegalRepresentative).");
        return errors;
    }

    public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
        => BuildGuide(@case, "Phòng Đăng ký kinh doanh — Sở Tài chính tỉnh/thành nơi đặt trụ sở (dangkykinhdoanh.gov.vn)", "50.000đ phí ĐKDN + lệ phí môn bài theo vốn");
}

public sealed class NewCpStrategy : RegistrationStrategyBase
{
    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_CP", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.JointStock,
        "Thành lập Công ty cổ phần",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI", "DKDN_DIEULE_CP", "DKDN_DS_CODONG", "DKDN_DS_CSHL", "DKDN_UYQUYEN", "HD_NOP" },
        new[] { "khac_dau", "treo_bien", "cks_token", "tk_ngan_hang", "khai_thue_dau", "niem_yet_neu_du_dk" });

    public override IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile, IReadOnlyList<CaseMember> members, IReadOnlyList<CaseDocument> docs)
    {
        var errors = base.ValidateProfile(profile, members, docs).ToList();
        if (members.Count < 3)
            errors.Add("Công ty cổ phần phải có ≥3 cổ đông sáng lập.");
        return errors;
    }

    public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
        => BuildGuide(@case, "Phòng Đăng ký kinh doanh — Sở Tài chính tỉnh/thành nơi đặt trụ sở (dangkykinhdoanh.gov.vn)", "50.000đ phí ĐKDN + lệ phí môn bài theo vốn");
}

public sealed class NewDntnStrategy : RegistrationStrategyBase
{
    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_DNTN", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.PrivateEnterprise,
        "Thành lập Doanh nghiệp tư nhân",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI", "DKDN_DIEULE_DNTN", "DKDN_UYQUYEN", "HD_NOP" },
        new[] { "treo_bien", "khai_thue_dau" });

    public override IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile, IReadOnlyList<CaseMember> members, IReadOnlyList<CaseDocument> docs)
    {
        var errors = base.ValidateProfile(profile, members, docs).ToList();
        if (members.Count != 1)
            errors.Add("Doanh nghiệp tư nhân có đúng 1 chủ doanh nghiệp.");
        else if (!members[0].IsLegalRepresentative)
            errors.Add("Chủ doanh nghiệp phải là đại diện pháp luật (isLegalRepresentative).");
        return errors;
    }

    public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
        => BuildGuide(@case, "Phòng Đăng ký kinh doanh — Sở Tài chính tỉnh/thành nơi đặt trụ sở (dangkykinhdoanh.gov.vn)", "50.000đ phí ĐKDN + 300.000đ/năm lệ phí môn bài");
}

public sealed class NewHkdStrategy : RegistrationStrategyBase
{
    protected override bool IsEnterprise => false; // HKD: không vốn ĐL / CSHL / điều lệ

    public override RegistrationProcedureDefinition Definition { get; } = new(
        "HKD_NEW", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.HouseholdBusiness,
        "Đăng ký hộ kinh doanh (Mẫu 01 — TT 68/2025)",
        new[] { "cccd_front", "quyen_dia_diem" },
        new[] { "HKD_GIAYDENNGHI", "HKD_BIENBAN_HOGIADINH", "HKD_UYQUYEN_CHUHO", "HD_NOP" },
        new[] { "treo_bien", "khai_thue_dau", "dang_ky_mst" });

    public override IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile, IReadOnlyList<CaseMember> members, IReadOnlyList<CaseDocument> docs)
    {
        var errors = new List<string>();
        AddCommonProfileErrors(profile, errors);

        if (members.Count == 0)
            errors.Add("HKD phải có chủ hộ (thành viên).");
        else if (members.Count(m => m.IsLegalRepresentative) != 1)
            errors.Add("HKD phải có đúng 1 chủ hộ là đại diện (isLegalRepresentative).");

        // Biên bản họp hộ gia đình bắt buộc khi >1 thành viên cùng đăng ký
        if (members.Count > 1 && !HasDoc(docs, "minutes"))
            errors.Add("Hộ kinh doanh >1 thành viên cần biên bản họp hộ gia đình (doc kind 'minutes').");

        // Văn bản quyền sử dụng địa điểm — khác biệt cốt lõi HKD vs DN (SRS §2.3)
        if (!HasDoc(docs, "quyen_dia_diem"))
            errors.Add("Thiếu văn bản quyền sử dụng địa điểm kinh doanh (doc kind 'quyen_dia_diem').");

        if (profile.CharterCapital is > 0)
            errors.Add("HKD không có vốn điều lệ — bỏ charterCapital.");
        if (profile.VsicCodes.Count == 0)
            errors.Add("Chưa chọn mã ngành nghề VSIC cấp 4 (vsicCodes).");
        return errors;
    }

    public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
        => BuildGuide(@case, "UBND cấp xã/phường nơi đặt địa điểm kinh doanh (nộp trực tiếp hoặc cổng dịch vụ công)", "Lệ phí theo quy định địa phương");
}

public sealed class NewHtxStrategy : RegistrationStrategyBase
{
    // [G10] ngưỡng ≥7 thành viên theo Luật HTX 2023 — verify NĐ 295/2026 trước deploy prod.
    public const int MinMembers = 7;
    protected override bool IsEnterprise => false;

    public override RegistrationProcedureDefinition Definition { get; } = new(
        "HTX_NEW", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.Cooperative,
        "Thành lập Hợp tác xã (Luật HTX 2023 + NĐ 295/2026)",
        new[] { "cccd_front", "chuong_trinh_hd" },
        new[] { "HTX_GIAYDENNGHI", "HTX_DIEULE", "HTX_DS_THANHVIEN", "HTX_BIENBAN_THANHLAP", "HTX_CHUONGTRINH_HD", "HD_NOP" },
        new[] { "khac_dau", "treo_bien", "cks_token", "tk_ngan_hang", "khai_thue_dau" });

    public override IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile, IReadOnlyList<CaseMember> members, IReadOnlyList<CaseDocument> docs)
    {
        var errors = new List<string>();
        AddCommonProfileErrors(profile, errors);

        if (members.Count < MinMembers)
            errors.Add($"Hợp tác xã phải có ≥{MinMembers} thành viên (hiện {members.Count}). [G10]");
        if (members.Count > 0 && !members.Any(m => m.IsLegalRepresentative))
            errors.Add("Cần chỉ định Chủ tịch HTX / đại diện pháp luật (isLegalRepresentative).");
        if (!HasDoc(docs, "chuong_trinh_hd"))
            errors.Add("Thiếu chương trình dự kiến hoạt động (doc kind 'chuong_trinh_hd').");
        if (profile.VsicCodes.Count == 0)
            errors.Add("Chưa chọn mã ngành nghề VSIC cấp 4 (vsicCodes).");
        return errors;
    }

    public override string BuildSubmissionGuide(BusinessRegistrationCase @case)
        => BuildGuide(@case, "Phòng Đăng ký kinh doanh — Sở Tài chính tỉnh/thành (dangkykinhdoanh.gov.vn) — hồ sơ ĐKHTX", "50.000đ phí ĐKDN");
}
