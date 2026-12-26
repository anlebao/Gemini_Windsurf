using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
namespace VanAn.CoreHub.Services.Membership;

/// <summary>
/// HTX Admission Rules (task card: htx_admission_rules — 2026-12-24): pure evaluation logic.
/// Không phụ thuộc EF/DB — input là primitives để unit-test độc lập.
///
/// Severity theo quyết định user 2026-12-24:
/// - Blocker: verification level, capital fee, expected roles, max members — machine-checkable chắc chắn
/// - Warning: region — free-text không match chắc chắn (OQ#2), chỉ cảnh báo trong panel duyệt
/// </summary>
public enum AdmissionViolationCode
{
    VerificationLevelInsufficient = 1,
    CapitalFeeNotSatisfied = 2,
    RegionNotInAllowedList = 3,
    RoleNotInAllowedList = 4,
    MaxActiveMembersReached = 5
}

public enum AdmissionViolationSeverity
{
    Warning = 1,
    Blocker = 2
}

public sealed record AdmissionViolation(
    AdmissionViolationCode Code,
    AdmissionViolationSeverity Severity,
    string Message);

/// <summary>Input primitives cho evaluation — tách khỏi entity để test không cần DB.</summary>
public sealed record AdmissionEvaluationInput(
    IdentityVerificationLevel VerificationLevel,
    CapitalFeeStatus CapitalFeeStatus,
    string? Region,
    ExpectedRole ExpectedRole,
    int ActiveMemberCountOfType);

public static class HtxAdmissionRuleEvaluator
{
    /// <summary>
    /// Đánh giá application input theo ruleset. ruleset null → không violation (backward compatible —
    /// HTX chưa cấu hình rule nào thì approve như hiện tại).
    /// </summary>
    public static IReadOnlyList<AdmissionViolation> Evaluate(
        HtxAdmissionRuleSet? ruleSet,
        AdmissionEvaluationInput input)
    {
        if (ruleSet is null) return Array.Empty<AdmissionViolation>();

        var violations = new List<AdmissionViolation>();

        if (ruleSet.RequiredVerificationLevel is not null
            && input.VerificationLevel < ruleSet.RequiredVerificationLevel.Value)
        {
            violations.Add(new AdmissionViolation(
                AdmissionViolationCode.VerificationLevelInsufficient,
                AdmissionViolationSeverity.Blocker,
                $"Xác minh danh tính chưa đạt: yêu cầu tối thiểu {VerificationLabel(ruleSet.RequiredVerificationLevel.Value)}, hiện tại {VerificationLabel(input.VerificationLevel)}."));
        }

        if (ruleSet.CapitalFeeMustBeSatisfied && input.CapitalFeeStatus != CapitalFeeStatus.Satisfied)
        {
            violations.Add(new AdmissionViolation(
                AdmissionViolationCode.CapitalFeeNotSatisfied,
                AdmissionViolationSeverity.Blocker,
                "Phí/vốn gia nhập chưa hoàn tất — điều lệ yêu cầu hoàn tất trước khi kết nạp."));
        }

        var allowedRegions = ruleSet.ParseAllowedRegions();
        if (allowedRegions.Count > 0
            && !string.IsNullOrWhiteSpace(input.Region)
            && !allowedRegions.Any(r => string.Equals(r, input.Region.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            violations.Add(new AdmissionViolation(
                AdmissionViolationCode.RegionNotInAllowedList,
                AdmissionViolationSeverity.Warning,
                $"Khu vực '{input.Region}' không nằm trong danh sách ưu tiên của HTX ({string.Join(", ", allowedRegions)}) — kiểm tra tay trước khi duyệt."));
        }

        var allowedRoles = ruleSet.ParseAllowedRoles();
        if (allowedRoles.Count > 0 && !allowedRoles.Contains(input.ExpectedRole))
        {
            violations.Add(new AdmissionViolation(
                AdmissionViolationCode.RoleNotInAllowedList,
                AdmissionViolationSeverity.Blocker,
                $"Vai trò dự kiến '{input.ExpectedRole}' không thuộc nhóm HTX đang tuyển ({string.Join(", ", allowedRoles)})."));
        }

        if (ruleSet.MaxActiveMembers is not null && input.ActiveMemberCountOfType >= ruleSet.MaxActiveMembers.Value)
        {
            violations.Add(new AdmissionViolation(
                AdmissionViolationCode.MaxActiveMembersReached,
                AdmissionViolationSeverity.Blocker,
                $"Đã đạt trần {ruleSet.MaxActiveMembers.Value} thành viên loại này theo điều lệ (hiện {input.ActiveMemberCountOfType})."));
        }

        return violations;
    }

    private static string VerificationLabel(IdentityVerificationLevel level) => level switch
    {
        IdentityVerificationLevel.Unverified => "chưa xác thực",
        IdentityVerificationLevel.Level1Otp => "OTP (Level 1)",
        IdentityVerificationLevel.Level2PersonalInfo => "Thông tin cá nhân (Level 2)",
        IdentityVerificationLevel.Level3Kyc => "KYC (Level 3)",
        IdentityVerificationLevel.Level4Manual => "Xác minh thủ công (Level 4)",
        _ => level.ToString()
    };
}
