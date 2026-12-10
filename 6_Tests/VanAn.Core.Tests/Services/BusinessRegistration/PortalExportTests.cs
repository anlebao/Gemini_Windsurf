using FluentAssertions;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using Xunit;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>BR-9 Phase 1: portal-export payload builder (canonical JSON cho bookmarklet).</summary>
public class PortalExportTests
{
    private static BusinessRegistrationCase MakeCase(
        BusinessRegistrationCase.CaseKind kind, BusinessRegistrationCase.LegalForm form)
        => BusinessRegistrationCase.Create(kind, form,
            BusinessRegistrationCase.SubmissionMode.Service, null, "test");

    private static CaseProfileData MakeProfile() => new()
    {
        ProposedNames = new List<string> { "CÔNG TY TNHH ABC", "CÔNG TY TNHH XYZ" },
        HeadquartersAddress = "12 Nguyễn Trãi, Hà Nội",
        CharterCapital = 500_000_000m,
        VsicCodes = new List<string> { "4711", "6201" },
        LegalRepresentativeName = "NGUYỄN VĂN A",
        ContactPhone = "0901234567",
        ContactEmail = "abc@mail.vn"
    };

    [Fact(DisplayName = "PortalExport_DN_Form → portalForm=dn + tên phương án 1")]
    public void Dn_Basic()
    {
        var c = MakeCase(BusinessRegistrationCase.CaseKind.NewRegistration,
            BusinessRegistrationCase.LegalForm.TnhhOneMember);
        var p = MakeProfile();

        var e = PortalExportBuilder.Build(c, p, Array.Empty<CaseMember>(),
            Array.Empty<CaseDocument>(), k => "https://r2/" + k);

        e.PortalForm.Should().Be("dn");
        e.Fields["nameVi"].Should().Be("CÔNG TY TNHH ABC");
        e.Fields["street"].Should().Be("12 Nguyễn Trãi, Hà Nội");
        e.Fields["charterVnd"].Should().Be("500000000");
        e.Fields["phone"].Should().Be("0901234567");
        e.VsicCodes.Should().BeEquivalentTo(new[] { "4711", "6201" });
        e.Docs.Should().BeEmpty();
    }

    [Fact(DisplayName = "PortalExport_HKD → portalForm=hkd, không charterVnd")]
    public void Hkd_Form()
    {
        var c = MakeCase(BusinessRegistrationCase.CaseKind.NewRegistration,
            BusinessRegistrationCase.LegalForm.HouseholdBusiness);
        var p = MakeProfile() with { CharterCapital = null };

        var e = PortalExportBuilder.Build(c, p, Array.Empty<CaseMember>(),
            Array.Empty<CaseDocument>(), k => "u");

        e.PortalForm.Should().Be("hkd");
        e.Fields.Should().NotContainKey("charterVnd");
    }

    [Fact(DisplayName = "PortalExport_HTX → portalForm=htx + cảnh báo <7 members")]
    public void Htx_MemberWarning()
    {
        var c = MakeCase(BusinessRegistrationCase.CaseKind.NewRegistration,
            BusinessRegistrationCase.LegalForm.Cooperative);
        var members = Enumerable.Range(1, 3)
            .Select(i => CaseMember.Create(c, $"M{i}")).ToList();

        var e = PortalExportBuilder.Build(c, MakeProfile(), members,
            Array.Empty<CaseDocument>(), k => "u");

        e.PortalForm.Should().Be("htx");
        e.Warnings.Should().Contain(w => w.Contains("7"));
    }

    [Fact(DisplayName = "PortalExport_LegalRep → member IsLegalRepresentative")]
    public void LegalRep_FromMembers()
    {
        var c = MakeCase(BusinessRegistrationCase.CaseKind.NewRegistration,
            BusinessRegistrationCase.LegalForm.TnhhOneMember);
        var owner = CaseMember.Create(c, "OWNER X",
            isLegalRepresentative: false, isBeneficialOwner: true);
        var rep = CaseMember.Create(c, "REP Y",
            isLegalRepresentative: true);
        rep.Update("REP Y", "001", "HN", null, null, true, false);

        var e = PortalExportBuilder.Build(c, MakeProfile(),
            new[] { owner, rep }, Array.Empty<CaseDocument>(), k => "u");

        e.LegalRep.Should().NotBeNull();
        e.LegalRep!.FullName.Should().Be("REP Y");
        e.LegalRep.Cccd.Should().Be("001");
        e.Members.Should().HaveCount(2);
    }

    [Fact(DisplayName = "PortalExport_Docs → presigned url đi qua")]
    public void Docs_Presigned()
    {
        var c = MakeCase(BusinessRegistrationCase.CaseKind.NewRegistration,
            BusinessRegistrationCase.LegalForm.TnhhOneMember);
        var doc = CaseDocument.Create(c, "cccd_front", "bizreg/x.png");

        var e = PortalExportBuilder.Build(c, MakeProfile(),
            Array.Empty<CaseMember>(), new[] { doc },
            k => "https://r2/presigned/" + k);

        e.Docs.Should().HaveCount(1);
        e.Docs[0].Url.Should().Contain("bizreg/x.png");
        e.Docs[0].Kind.Should().Be("cccd_front");
    }

    [Fact(DisplayName = "PortalExport_MissingData → fields rỗng không null")]
    public void Empty_Profile()
    {
        var c = MakeCase(BusinessRegistrationCase.CaseKind.NewRegistration,
            BusinessRegistrationCase.LegalForm.TnhhOneMember);

        var e = PortalExportBuilder.Build(c, new CaseProfileData(),
            Array.Empty<CaseMember>(),
            Array.Empty<CaseDocument>(), k => "u");

        e.PortalForm.Should().Be("dn");
        e.VsicCodes.Should().BeEmpty();
        e.LegalRep.Should().BeNull();
    }
}
