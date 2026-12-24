namespace VanAn.CoreHub.Services.Membership
{
    /// <summary>
    /// HTX Admission Rules Phase 2c (task card: htx_admission_rules — 2026-12-24).
    /// CRUD rulesets (Owner HTX tự cấu hình — OQ#4) + evaluate preview cho rule-check panel.
    /// Service riêng, KHÔNG nhét vào HtxProfileService (tránh conflict pr5 worktree — STRATEGY.md).
    /// </summary>
    public interface IHtxAdmissionRuleService
    {
        /// <summary>Tất cả rulesets của HTX (mọi loại thành viên, mọi version — admin xem lịch sử).</summary>
        Task<IReadOnlyList<HtxAdmissionRuleSetDto>> ListAsync(Guid htxTenantId, CancellationToken ct = default);

        /// <summary>
        /// Tạo ruleset version mới cho (htx, membershipType). Nếu đã có ruleset active cùng loại
        /// → deactivate cái cũ (versioned: effective từ EffectiveFrom, không retroactive — OQ#3).
        /// </summary>
        Task<Guid> CreateAsync(Guid htxTenantId, UpsertHtxAdmissionRuleSetRequest request, CancellationToken ct = default);

        /// <summary>Cập nhật ruleset hiện có (chỉ khi chưa có enforcement nào dùng nó — MVP: cho update trực tiếp).</summary>
        Task UpdateAsync(Guid ruleSetId, Guid htxTenantId, UpsertHtxAdmissionRuleSetRequest request, CancellationToken ct = default);

        /// <summary>Deactivate ruleset — rule ngừng enforce ngay (soft, không xóa audit history).</summary>
        Task DeactivateAsync(Guid ruleSetId, Guid htxTenantId, CancellationToken ct = default);

        /// <summary>
        /// Rule-check preview cho 1 hồ sơ — cùng logic enforcement nhưng KHÔNG throw, không side effect.
        /// Trả về null nếu HTX chưa cấu hình rule (backward compatible).
        /// </summary>
        Task<AdmissionRuleCheckResult?> EvaluateApplicationAsync(Guid applicationId, CancellationToken ct = default);
    }

    public record UpsertHtxAdmissionRuleSetRequest(
        string MembershipType,
        string? RequiredVerificationLevel,
        bool CapitalFeeMustBeSatisfied,
        string? AllowedRegions,
        string? AllowedExpectedRoles,
        int? MaxActiveMembers,
        DateTime EffectiveFrom);

    public record HtxAdmissionRuleSetDto(
        Guid Id,
        string MembershipType,
        string? RequiredVerificationLevel,
        bool CapitalFeeMustBeSatisfied,
        string? AllowedRegions,
        string? AllowedExpectedRoles,
        int? MaxActiveMembers,
        DateTime EffectiveFrom,
        bool IsActive,
        DateTime CreatedAt);

    /// <summary>Kết quả rule-check preview cho panel duyệt đơn.</summary>
    public record AdmissionRuleCheckResult(
        bool HasViolations,
        bool HasBlockers,
        IReadOnlyList<AdmissionRuleCheckItem> Violations);

    public record AdmissionRuleCheckItem(
        string Code,
        string Severity,
        string Message);
}
