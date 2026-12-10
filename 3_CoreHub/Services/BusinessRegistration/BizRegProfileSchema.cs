using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>BR-8: field schema để console render form profile có cấu trúc (thay JSON thô).</summary>
public sealed record ProfileFieldDef(string Key, string Label, string Type,
    bool Required = false, string? Help = null);

/// <summary>
/// Schema profile theo (CaseKind, LegalForm) — single source để UI render form.
/// HKD/HTX không có vốn điều lệ &amp; khai báo CSHL; amendment thêm MST + loại thay đổi.
/// </summary>
public static class BizRegProfileSchema
{
    public static IReadOnlyList<ProfileFieldDef> For(CaseKind kind, LegalForm form)
    {
        var hkd = form == LegalForm.HouseholdBusiness;
        var htx = form == LegalForm.Cooperative;

        var fields = new List<ProfileFieldDef>
        {
            new("proposedNames", hkd ? "Tên hộ kinh doanh dự kiến (tối đa 3 phương án)"
                    : "Tên doanh nghiệp dự kiến (tối đa 3 phương án)",
                "nameList", Required: true,
                Help: "Phương án 1 = tên ưu tiên cao nhất"),
            new("headquartersAddress", hkd ? "Địa điểm kinh doanh" : "Địa chỉ trụ sở chính",
                "text", Required: true),
            new("vsicCodes", "Ngành nghề kinh doanh (mã VSIC)", "vsicList", Required: true,
                Help: "Tìm theo tên ngành hoặc mã — ngành có điều kiện sẽ báo kèm yêu cầu"),
            new("legalRepresentativeName",
                hkd ? "Chủ hộ kinh doanh" : htx ? "Chủ tịch HTX / Đại diện pháp luật"
                    : "Đại diện pháp luật",
                "text", Required: true),
        };

        if (kind == CaseKind.Amendment)
        {
            fields.Insert(0, new ProfileFieldDef("existingTaxCode", "Mã số thuế hiện tại",
                "text", Required: true));
            fields.Add(new ProfileFieldDef("amendmentTypes", "Nội dung thay đổi",
                "amendTypes", Required: true));
        }

        // HKD/HTX không có vốn điều lệ + không có khai báo CSHL trong profile.
        if (!hkd && !htx)
        {
            fields.Add(new ProfileFieldDef("charterCapital", "Vốn điều lệ (đ)", "money", Required: true));
            fields.Add(new ProfileFieldDef("declaredNoBeneficialOwner",
                "Xác nhận KHÔNG có chủ sở hữu lợi ngoài danh sách thành viên", "bool"));
        }

        fields.Add(new ProfileFieldDef("contactPhone", "SĐT liên hệ", "text"));
        fields.Add(new ProfileFieldDef("contactEmail", "Email liên hệ", "text"));

        return fields;
    }
}
