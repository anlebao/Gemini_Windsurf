using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-9: build canonical portal-export payload từ case + profile + members + docs.
/// Bookmarklet/extension phía cổng ĐKKD consume JSON này — shape cố định, versioned qua git.
/// </summary>
public sealed record PortalExportDto
{
    public string PortalForm { get; init; } = "dn";           // dn | hkd | htx
    public string CaseRef { get; init; } = "";
    public DateTime GeneratedAt { get; init; }
    public Dictionary<string, string> Fields { get; init; } = new();
    public List<string> VsicCodes { get; init; } = new();
    public PortalPersonDto? LegalRep { get; init; }
    public List<PortalPersonDto> Members { get; init; } = new();
    public List<PortalDocDto> Docs { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
}

public sealed record PortalPersonDto
{
    public string FullName { get; init; } = "";
    public string? Cccd { get; init; }
    public string? Address { get; init; }
    public string? DateOfBirth { get; init; }               // "yyyy-MM-dd" — bookmarklet đổi dd/mm/yyyy
    public string? Gender { get; init; }                    // "M" | "F"
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? Ward { get; init; }
    public string? City { get; init; }
    public decimal? CapitalShare { get; init; }
    public decimal? SharePercent { get; init; }
    public bool IsLegalRepresentative { get; init; }
    public bool IsBeneficialOwner { get; init; }
}

public sealed record PortalDocDto
{
    public string Kind { get; init; } = "";
    public string FileName { get; init; } = "";
    public string Url { get; init; } = "";
}

public static class PortalExportBuilder
{
    /// <summary>urlFor: map R2Key → presigned download URL (controller cung cấp; test truyền stub).</summary>
    public static PortalExportDto Build(
        BusinessRegistrationCase @case,
        CaseProfileData profile,
        IReadOnlyList<CaseMember> members,
        IReadOnlyList<CaseDocument> docs,
        Func<string, string> urlFor)
    {
        var form = @case.Form switch
        {
            BusinessRegistrationCase.LegalForm.HouseholdBusiness => "hkd",
            BusinessRegistrationCase.LegalForm.Cooperative => "htx",
            _ => "dn"
        };

        var fields = new Dictionary<string, string>();
        if (profile.ProposedNames.Count > 0) fields["nameVi"] = profile.ProposedNames[0];
        if (!string.IsNullOrWhiteSpace(profile.HeadquartersAddress))
            fields["street"] = profile.HeadquartersAddress;
        if (profile.CharterCapital.HasValue && form != "hkd")
            fields["charterVnd"] = profile.CharterCapital.Value.ToString("0");
        if (!string.IsNullOrWhiteSpace(profile.ContactPhone)) fields["phone"] = profile.ContactPhone;
        if (!string.IsNullOrWhiteSpace(profile.ContactEmail)) fields["email"] = profile.ContactEmail;

        var warnings = new List<string>();
        if (form == "htx" && members.Count < 7)
            warnings.Add($"HTX cần tối thiểu 7 thành viên sáng lập — hiện có {members.Count}.");
        if (profile.ProposedNames.Count == 0)
            warnings.Add("Chưa có tên doanh nghiệp phương án nào trong profile.");
        foreach (var m in members)
        {
            var missing = new List<string>();
            if (!m.DateOfBirth.HasValue) missing.Add("ngày sinh");
            if (string.IsNullOrWhiteSpace(m.Gender)) missing.Add("giới tính");
            if (missing.Count > 0)
                warnings.Add($"Thành viên '{m.FullName}' thiếu {string.Join("/", missing)} — điền tay trên cổng.");
        }

        var rep = members.FirstOrDefault(m => m.IsLegalRepresentative);
        var owner = members.FirstOrDefault(m => m.IsBeneficialOwner) ?? members.FirstOrDefault();

        return new PortalExportDto
        {
            PortalForm = form,
            CaseRef = @case.Id.ToString(),
            GeneratedAt = DateTime.UtcNow,
            Fields = fields,
            VsicCodes = profile.VsicCodes.ToList(),
            LegalRep = rep is null ? null : ToPerson(rep),
            Members = members.Select(ToPerson).ToList(),
            Docs = docs.Select(d => new PortalDocDto
            {
                Kind = d.DocKind,
                FileName = System.IO.Path.GetFileName(d.R2Key),
                Url = urlFor(d.R2Key)
            }).ToList(),
            Warnings = warnings
        };
    }

    private static PortalPersonDto ToPerson(CaseMember m) => new()
    {
        FullName = m.FullName,
        Cccd = m.CccdNumber,
        Address = m.Address,
        DateOfBirth = m.DateOfBirth?.ToString("yyyy-MM-dd"),
        Gender = m.Gender,
        Phone = m.Phone,
        Email = m.Email,
        Ward = m.Ward,
        City = m.City,
        CapitalShare = m.CapitalShare,
        SharePercent = m.SharePercent,
        IsLegalRepresentative = m.IsLegalRepresentative,
        IsBeneficialOwner = m.IsBeneficialOwner
    };
}
