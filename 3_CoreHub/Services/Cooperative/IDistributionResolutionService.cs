using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.2 (2026-12-08): nghị quyết phân phối + config tỷ lệ Điều lệ.
    /// - CreateDraft idempotent theo (TenantId, Period) — trả draft hiện có nếu còn Draft.
    /// - Validate WARN-not-block (Đ86.3a ≥51% pool patronage · Đ59.7 quorum · Đ61.3 &gt;50% phiếu ·
    ///   Đ61.6 biên bản) — cảnh báo chứ không chặn vì Điều lệ/Đại hội là quyết định cuối.
    /// - Approve: unique Approved per (TenantId, Period) — đã có Approved khác cùng kỳ = BLOCK;
    ///   maker=checker = warn (HTX nhỏ 1 người làm, Q3).
    /// </summary>
    public interface IDistributionResolutionService
    {
        Task<DistributionResolutionDto> CreateDraftAsync(
            Guid htxTenantId, string period, decimal totalDistributable,
            decimal fundAllocationPct, decimal otherFundPct,
            decimal patronagePoolPct, decimal capitalPoolPct,
            string? resolutionRef, DateTime effectiveDate,
            decimal? quorumPct, decimal? approvalPct, string? minutesRef,
            Guid enteredByUserId, CancellationToken ct = default);

        Task<ResolutionValidationResult> ValidateAsync(Guid resolutionId, CancellationToken ct = default);

        Task<ResolutionMutationResult> ApproveAsync(Guid resolutionId, Guid approvedByUserId, CancellationToken ct = default);

        /// <summary>QC #222.2: xóa DRAFT — nhập sai mà CreateDraft idempotent-return draft cũ
        /// thì không bao giờ nhập lại được. Chỉ Draft xóa được (Approved/Rejected bất biến CE-3).</summary>
        Task DeleteDraftAsync(Guid resolutionId, Guid deletedByUserId, CancellationToken ct = default);

        /// <summary>Resolution Approved của kỳ (input cho CE-3). Null nếu chưa có/không Approved.</summary>
        Task<DistributionResolutionDto?> GetByPeriodAsync(Guid htxTenantId, string period, CancellationToken ct = default);

        Task<IReadOnlyList<DistributionResolutionDto>> ListAsync(Guid htxTenantId, CancellationToken ct = default);

        // ── Config versioned per Điều lệ ──

        /// <summary>Config hiệu lực tại asOf (mặc định now) — defaults khi chưa có version nào.</summary>
        Task<CoopDistributionConfigDto> GetConfigAsync(Guid htxTenantId, DateTime? asOf = null, CancellationToken ct = default);

        Task<CoopDistributionConfigDto> SaveConfigAsync(
            Guid htxTenantId, decimal patronagePoolMinPct, decimal fundMinPctExternal,
            decimal usageWeight, decimal laborWeight, DateTime effectiveFrom,
            Guid enteredByUserId, CancellationToken ct = default);
    }

    public sealed record DistributionResolutionDto(
        Guid Id, string Period, decimal TotalDistributable,
        decimal FundAllocationPct, decimal OtherFundPct,
        decimal PatronagePoolPct, decimal CapitalPoolPct,
        string? ResolutionRef, DateTime EffectiveDate,
        decimal? QuorumPct, decimal? ApprovalPct, string? MinutesRef,
        string Status, Guid EnteredByUserId, Guid? ApprovedByUserId, DateTime? ApprovedAt,
        DateTime CreatedAt);

    public sealed record ResolutionValidationResult(
        bool PatronagePoolOk, bool QuorumOk, bool ApprovalOk, bool PoolsSumOk,
        IReadOnlyList<string> Warnings);

    public sealed record ResolutionMutationResult(
        DistributionResolutionDto Resolution, IReadOnlyList<string> Warnings);

    public sealed record CoopDistributionConfigDto(
        decimal PatronagePoolMinPct, decimal FundMinPctExternal,
        decimal UsageWeight, decimal LaborWeight,
        DateTime? EffectiveFrom, bool IsCustom);
}
