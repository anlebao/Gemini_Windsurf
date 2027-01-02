using System.Text;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;

namespace VanAn.CoreHub.Services.BusinessRegistration;

// ── BR-2: 6 strategies đăng ký mới (SRS §3.3, task card §2.2) ──────────────
// Amendment strategies → BR-6. HTX ngưỡng ≥5 [G10 — khoản 7 Điều 4 Luật 17/2023/QH15].

/// <summary>
/// Base strategy — luật chung: profile tối thiểu + CSHL (DN) + capital consistency.
/// ValidateProfile trả list lỗi tiếng Việt (sysadmin đọc sửa trực tiếp).
/// </summary>
public abstract class RegistrationStrategyBase : IRegistrationProcedureStrategy
{
    /// <summary>VsicCatalog singleton → tra tên ngành cho bảng ngành nghề trong mẫu.</summary>
    protected VsicCatalog Vsic { get; }

    protected RegistrationStrategyBase(VsicCatalog vsic) => Vsic = vsic;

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

    /// <summary>Profile tối thiểu mọi loại hình: tên phương án + trụ sở/địa điểm + ĐDPL.</summary>
    protected static void AddCommonProfileErrors(CaseProfileData p, List<string> errors)
    {
        if (p.ProposedNames.Count == 0 || p.ProposedNames.All(string.IsNullOrWhiteSpace))
            errors.Add("Cần ít nhất 1 phương án tên (proposedNames).");
        if (string.IsNullOrWhiteSpace(p.HeadquartersAddress))
            errors.Add("Thiếu địa chỉ trụ sở / địa điểm kinh doanh (headquartersAddress).");
        // BUG-B4-1 (QC 2027-01-02): schema đánh dấu required + template param chu_ho/
        // dai_dien_phap_luat map từ field này — validation phải chặn để generate-pack không
        // fail ngầm "Thiếu params".
        if (string.IsNullOrWhiteSpace(p.LegalRepresentativeName))
            errors.Add("Thiếu đại diện pháp luật / chủ hộ / chủ tịch (legalRepresentativeName).");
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

    /// <summary>
    /// Params ngữ nghĩa chung cho mọi mẫu BizRegTemplateCatalog — label schema tra trong
    /// dict này (DossierPackService.MapParams). Table params = markdown table 1-param
    /// (audit A4 — renderer không mở rộng).
    /// </summary>
    public virtual IReadOnlyDictionary<string, string> BuildTemplateParams(
        BusinessRegistrationCase @case, IReadOnlyList<CaseMember> members)
    {
        var p = CaseProfileData.TryParse(@case.ProfileJson) ?? new CaseProfileData();
        var name = p.ProposedNames.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "";
        var now = DateTime.UtcNow;
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ten_doanh_nghiep"] = name,
            ["ten_ho_kinh_doanh"] = name,
            ["ten_hop_tac_xa"] = name,
            ["ten_phuong_an_2"] = p.ProposedNames.Skip(1).FirstOrDefault() ?? "",
            ["ten_phuong_an_3"] = p.ProposedNames.Skip(2).FirstOrDefault() ?? "",
            ["tru_so"] = p.HeadquartersAddress ?? "",
            ["dia_diem_kinh_doanh"] = p.HeadquartersAddress ?? "",
            ["von_dieu_le"] = p.CharterCapital?.ToString("N0") ?? "",
            ["nganh_nghe"] = string.Join("; ", p.VsicCodes),
            ["nganh_nghe_ds"] = VsicTable(p.VsicCodes),
            ["dai_dien_phap_luat"] = p.LegalRepresentativeName ?? "",
            ["chu_ho"] = p.LegalRepresentativeName ?? "",
            ["sdt_lien_he"] = p.ContactPhone ?? "",
            ["email_lien_he"] = @case.CaseMailAlias ?? p.ContactEmail ?? "",
            ["ngay_thang"] = $"ngày {now.Day:00} tháng {now.Month:00} năm {now.Year}",
            ["so_thanh_vien"] = members.Count.ToString(),
            ["noi_dung_uy_quyen"] = "Nộp hồ sơ đăng ký, bổ sung/sửa đổi hồ sơ theo yêu cầu của cơ quan đăng ký và nhận kết quả đăng ký.",
            ["noi_dung_thay_doi"] = string.Join("; ", p.AmendmentTypes),
            ["khai_bao_cshl"] = p.DeclaredNoBeneficialOwner
                ? "Doanh nghiệp không có cá nhân sở hữu có lợi ngoài người đã kê khai."
                : "Theo danh sách kèm theo.",
            ["ma_so_doanh_nghiep"] = @case.IssuedTaxCode ?? "",
            ["ds_thanh_vien_table"] = MemberTable(members, capital: true),
            ["ds_cshl_table"] = MemberTable(members.Where(m => m.IsBeneficialOwner).ToList(), capital: true),
            ["ds_codong_table"] = MemberTable(members, capital: true),
            ["ds_thanh_vien_htx_table"] = MemberTable(members, capital: false),
            ["thanh_vien_ho_table"] = MemberTable(members, capital: false),
        };
        return dict;
    }

    /// <summary>Bảng mã ngành cấp 4 + tên (VSIC catalog) — điền vào mục ngành nghề của mẫu.</summary>
    protected string VsicTable(IReadOnlyList<string> codes)
    {
        if (codes.Count == 0) return "";
        var sb = new StringBuilder("| STT | Mã ngành | Tên ngành |\n|---|---|---|\n");
        var i = 1;
        foreach (var code in codes)
        {
            var ind = Vsic.Find(code);
            sb.AppendLine($"| {i++} | {code} | {ind?.Name ?? ""}{(ind?.IsConditional == true ? " *(ngành nghề có điều kiện)*" : "")} |");
        }
        return sb.ToString();
    }

    /// <summary>Bảng thành viên markdown: STT | Họ tên | CCCD | Địa chỉ [| Vốn góp | Tỷ lệ].</summary>
    protected static string MemberTable(IReadOnlyList<CaseMember> members, bool capital)
    {
        if (members.Count == 0) return "";
        var head = capital
            ? "| STT | Họ và tên | Số CCCD/định danh | Địa chỉ | Vốn góp (đồng) | Tỷ lệ (%) |\n|---|---|---|---|---|---|\n"
            : "| STT | Họ và tên | Số CCCD/định danh | Địa chỉ |\n|---|---|---|---|\n";
        var sb = new StringBuilder(head);
        var i = 1;
        foreach (var m in members)
        {
            var row = $"| {i++} | {m.FullName} | {m.CccdNumber ?? ""} | {m.Address ?? ""}";
            if (capital)
                row += $" | {(m.CapitalShare?.ToString("N0") ?? "")} | {(m.SharePercent?.ToString("0.##") ?? "")}";
            sb.AppendLine(row + " |");
        }
        return sb.ToString();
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
        foreach (var d in Definition.RequiredDocKinds) sb.AppendLine($"- {DocKindLabels.Label(d)}");
        foreach (var t in Definition.DossierTemplateCodes) sb.AppendLine($"- {DocKindLabels.Label(t)} (bản in)");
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
    public NewTnhh1Strategy(VsicCatalog c) : base(c) { }

    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_TNHH1", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.TnhhOneMember,
        "Thành lập TNHH một thành viên",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI_TNHH1", "DKDN_DIEULE_TNHH1", "DKDN_DS_CSHL", "DKDN_UYQUYEN", "HD_NOP" },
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
    public NewTnhh2Strategy(VsicCatalog c) : base(c) { }

    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_TNHH2", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.TnhhMultiMember,
        "Thành lập TNHH hai thành viên trở lên",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI_TNHH2", "DKDN_DIEULE_TNHH2", "DKDN_DS_THANHVIEN", "DKDN_DS_CSHL", "DKDN_UYQUYEN", "HD_NOP" },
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
    public NewCpStrategy(VsicCatalog c) : base(c) { }

    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_CP", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.JointStock,
        "Thành lập Công ty cổ phần",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI_CP", "DKDN_DIEULE_CP", "DKDN_DS_CODONG", "DKDN_DS_CSHL", "DKDN_UYQUYEN", "HD_NOP" },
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
    public NewDntnStrategy(VsicCatalog c) : base(c) { }

    public override RegistrationProcedureDefinition Definition { get; } = new(
        "DN_NEW_DNTN", BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm.PrivateEnterprise,
        "Thành lập Doanh nghiệp tư nhân",
        new[] { "cccd_front" },
        new[] { "DKDN_GIAYDENNGHI_DNTN", "DKDN_DIEULE_DNTN", "DKDN_UYQUYEN", "HD_NOP" },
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
    public NewHkdStrategy(VsicCatalog c) : base(c) { }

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
    public NewHtxStrategy(VsicCatalog c) : base(c) { }

    // [G10] ≥5 thành viên — khoản 7 Điều 4 Luật HTX 17/2023/QH15 (hiệu lực 01/07/2024),
    // thay ngưỡng 7 của Luật HTX 2012. Trước đây để 7 (luật cũ) — BR-10 sửa về 5.
    public const int MinMembers = 5;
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
