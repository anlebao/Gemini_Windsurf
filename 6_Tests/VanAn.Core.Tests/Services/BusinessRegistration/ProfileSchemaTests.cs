using FluentAssertions;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using Xunit;
using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>
/// BR-8 TDD: BizRegProfileSchema.For(kind, form) — schema-driven profile form.
/// HKD/HTX KHÔNG có charterCapital/declaredNoBeneficialOwner; amendment có
/// existingTaxCode + amendmentTypes; enterprise có vốn ĐL + CSHL flag.
/// </summary>
public class ProfileSchemaTests
{
    private static List<string> Keys(CaseKind k, LegalForm f)
        => BizRegProfileSchema.For(k, f).Select(d => d.Key).ToList();

    [Fact]
    public void Common_AllForms_HasNamesAddressVsicLegalRep()
    {
        foreach (var form in Enum.GetValues<LegalForm>())
        {
            var keys = Keys(CaseKind.NewRegistration, form);
            keys.Should().Contain(new[] { "proposedNames", "headquartersAddress", "vsicCodes", "legalRepresentativeName" },
                $"form {form} cần field chung");
        }
    }

    [Theory]
    [InlineData(LegalForm.TnhhOneMember)]
    [InlineData(LegalForm.TnhhMultiMember)]
    [InlineData(LegalForm.JointStock)]
    [InlineData(LegalForm.PrivateEnterprise)]
    public void Enterprise_HasCapital_AndCshlFlag(LegalForm form)
    {
        var keys = Keys(CaseKind.NewRegistration, form);
        keys.Should().Contain("charterCapital");
        keys.Should().Contain("declaredNoBeneficialOwner");
    }

    [Theory]
    [InlineData(LegalForm.HouseholdBusiness)]
    [InlineData(LegalForm.Cooperative)]
    public void Hkd_Htx_NoCapital_NoCshlFlag(LegalForm form)
    {
        var keys = Keys(CaseKind.NewRegistration, form);
        keys.Should().NotContain("charterCapital", $"{form} không có vốn điều lệ trong profile");
        keys.Should().NotContain("declaredNoBeneficialOwner", $"{form} không có khai báo CSHL");
    }

    [Fact]
    public void Amendment_HasTaxCode_AndAmendTypes()
    {
        var keys = Keys(CaseKind.Amendment, LegalForm.TnhhOneMember);
        keys.Should().Contain("existingTaxCode");
        keys.Should().Contain("amendmentTypes");
    }

    [Fact]
    public void Amendment_Enterprise_StillHasCapital()
    {
        var keys = Keys(CaseKind.Amendment, LegalForm.JointStock);
        keys.Should().Contain("charterCapital");
    }

    [Fact]
    public void RequiredFlags_ProposedNamesAndAddress_Required()
    {
        var fields = BizRegProfileSchema.For(CaseKind.NewRegistration, LegalForm.TnhhOneMember);
        fields.Single(f => f.Key == "proposedNames").Required.Should().BeTrue();
        fields.Single(f => f.Key == "headquartersAddress").Required.Should().BeTrue();
        fields.Single(f => f.Key == "charterCapital").Required.Should().BeTrue();
    }

    [Fact]
    public void FieldTypes_Stable()
    {
        var fields = BizRegProfileSchema.For(CaseKind.NewRegistration, LegalForm.TnhhOneMember);
        fields.Single(f => f.Key == "proposedNames").Type.Should().Be("nameList");
        fields.Single(f => f.Key == "vsicCodes").Type.Should().Be("vsicList");
        fields.Single(f => f.Key == "charterCapital").Type.Should().Be("money");
        fields.Single(f => f.Key == "declaredNoBeneficialOwner").Type.Should().Be("bool");
        fields.Single(f => f.Key == "headquartersAddress").Type.Should().Be("text");
    }

    [Fact]
    public void Labels_Localized_PerForm()
    {
        var hkd = BizRegProfileSchema.For(CaseKind.NewRegistration, LegalForm.HouseholdBusiness);
        hkd.Single(f => f.Key == "legalRepresentativeName").Label.Should().ContainEquivalentOf("chủ hộ");
        hkd.Single(f => f.Key == "headquartersAddress").Label.Should().ContainEquivalentOf("địa điểm");

        var tnhh = BizRegProfileSchema.For(CaseKind.NewRegistration, LegalForm.TnhhOneMember);
        tnhh.Single(f => f.Key == "legalRepresentativeName").Label.Should().ContainEquivalentOf("đại diện pháp luật");
    }
}
