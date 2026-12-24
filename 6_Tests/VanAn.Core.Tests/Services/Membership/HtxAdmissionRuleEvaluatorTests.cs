using FluentAssertions;
using VanAn.CoreHub.Services.Membership;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;
namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// HTX Admission Rules (task card: htx_admission_rules — 2026-12-24, user-approved design):
/// pure evaluation logic — blocker vs warning severity theo OQ#2 (region = soft).
/// OQ#1: KHÔNG có rule vốn cam kết (officer nhập sau duyệt). OQ#3: không retroactive.
/// </summary>
public class HtxAdmissionRuleEvaluatorTests
{
    private static readonly TenantId HtxId = new(Guid.NewGuid());

    private static HtxAdmissionRuleSet MakeRuleSet(
        IdentityVerificationLevel? requiredVerification = null,
        bool capitalFeeRequired = false,
        string? allowedRegions = null,
        string? allowedRoles = null,
        int? maxActiveMembers = null,
        MembershipType appliesTo = MembershipType.OfficialMember) =>
        HtxAdmissionRuleSet.Create(
            HtxId, appliesTo, DateTime.UtcNow.Date,
            requiredVerification, capitalFeeRequired, allowedRegions, allowedRoles, maxActiveMembers);

    private static AdmissionEvaluationInput MakeInput(
        IdentityVerificationLevel verification = IdentityVerificationLevel.Level1Otp,
        CapitalFeeStatus feeStatus = CapitalFeeStatus.None,
        string? region = "Quận 1",
        ExpectedRole role = ExpectedRole.Seller,
        int activeMemberCount = 0) =>
        new(verification, feeStatus, region, role, activeMemberCount);

    [Fact]
    public void Evaluate_NoRules_NoViolations()
    {
        var violations = HtxAdmissionRuleEvaluator.Evaluate(null, MakeInput());
        violations.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_AllRulesPass_NoViolations()
    {
        var rules = MakeRuleSet(
            requiredVerification: IdentityVerificationLevel.Level2PersonalInfo,
            capitalFeeRequired: true,
            allowedRegions: "Quận 1;Quận 3",
            allowedRoles: "Seller;Supplier",
            maxActiveMembers: 100);
        var input = MakeInput(
            verification: IdentityVerificationLevel.Level2PersonalInfo,
            feeStatus: CapitalFeeStatus.Satisfied,
            region: "Quận 1",
            role: ExpectedRole.Supplier,
            activeMemberCount: 50);
        HtxAdmissionRuleEvaluator.Evaluate(rules, input).Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_VerificationBelowRequired_Blocker()
    {
        var rules = MakeRuleSet(requiredVerification: IdentityVerificationLevel.Level2PersonalInfo);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(verification: IdentityVerificationLevel.Level1Otp));
        violations.Should().ContainSingle(v =>
            v.Code == AdmissionViolationCode.VerificationLevelInsufficient && v.Severity == AdmissionViolationSeverity.Blocker);
    }

    [Fact]
    public void Evaluate_VerificationAboveRequired_Passes()
    {
        var rules = MakeRuleSet(requiredVerification: IdentityVerificationLevel.Level2PersonalInfo);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(verification: IdentityVerificationLevel.Level3Kyc));
        violations.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_CapitalFeeRequiredButNone_Blocker()
    {
        var rules = MakeRuleSet(capitalFeeRequired: true);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(feeStatus: CapitalFeeStatus.None));
        violations.Should().ContainSingle(v =>
            v.Code == AdmissionViolationCode.CapitalFeeNotSatisfied && v.Severity == AdmissionViolationSeverity.Blocker);
    }

    [Fact]
    public void Evaluate_CapitalFeeRequiredButPending_Blocker()
    {
        var rules = MakeRuleSet(capitalFeeRequired: true);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(feeStatus: CapitalFeeStatus.Pending));
        violations.Should().ContainSingle(v => v.Code == AdmissionViolationCode.CapitalFeeNotSatisfied);
    }

    [Fact]
    public void Evaluate_RegionNotInAllowedList_WarningNotBlocker()
    {
        var rules = MakeRuleSet(allowedRegions: "Quận 1;Quận 3");
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(region: "Hà Nội"));
        violations.Should().ContainSingle(v =>
            v.Code == AdmissionViolationCode.RegionNotInAllowedList && v.Severity == AdmissionViolationSeverity.Warning);
    }

    [Fact]
    public void Evaluate_RegionInAllowedList_Passes()
    {
        var rules = MakeRuleSet(allowedRegions: "Quận 1;Quận 3");
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(region: "quận 3"));
        violations.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_RegionEmptyRuleList_NoViolation()
    {
        var rules = MakeRuleSet(allowedRegions: null);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(region: "Bất kỳ"));
        violations.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_RegionNullInput_NoViolation()
    {
        var rules = MakeRuleSet(allowedRegions: "Quận 1");
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(region: null));
        violations.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_RoleNotInAllowedList_Blocker()
    {
        var rules = MakeRuleSet(allowedRoles: "Seller;Supplier");
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(role: ExpectedRole.Shipper));
        violations.Should().ContainSingle(v =>
            v.Code == AdmissionViolationCode.RoleNotInAllowedList && v.Severity == AdmissionViolationSeverity.Blocker);
    }

    [Fact]
    public void Evaluate_MaxMembersReached_Blocker()
    {
        var rules = MakeRuleSet(maxActiveMembers: 10);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(activeMemberCount: 10));
        violations.Should().ContainSingle(v =>
            v.Code == AdmissionViolationCode.MaxActiveMembersReached && v.Severity == AdmissionViolationSeverity.Blocker);
    }

    [Fact]
    public void Evaluate_MaxMembersNotReached_Passes()
    {
        var rules = MakeRuleSet(maxActiveMembers: 10);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(activeMemberCount: 9));
        violations.Should().BeEmpty();
    }

    [Fact]
    public void Evaluate_MultipleViolations_AllAccumulate()
    {
        var rules = MakeRuleSet(
            requiredVerification: IdentityVerificationLevel.Level3Kyc,
            capitalFeeRequired: true,
            allowedRoles: "Seller");
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules,
            MakeInput(verification: IdentityVerificationLevel.Level1Otp, feeStatus: CapitalFeeStatus.None, role: ExpectedRole.Customer));
        violations.Should().HaveCount(3);
        violations.Should().OnlyContain(v => v.Severity == AdmissionViolationSeverity.Blocker);
    }

    [Fact]
    public void Evaluate_ViolationMessages_AreVietnamese()
    {
        var rules = MakeRuleSet(requiredVerification: IdentityVerificationLevel.Level2PersonalInfo);
        var violations = HtxAdmissionRuleEvaluator.Evaluate(rules, MakeInput(verification: IdentityVerificationLevel.Level1Otp));
        violations[0].Message.Should().NotBeNullOrWhiteSpace();
        violations[0].Message.Should().MatchRegex("[àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ]");
    }
}
