using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Sổ vốn góp HTX (Luật HTX 2023 Đ74–Đ75).
    /// Append-only — chỉ Record/List/Get, không update/delete.
    /// - Guard: member thuộc HTX, loại LinkedNonCapital KHÔNG được góp vốn (nhất quán guard D6
    ///   ở MemberRegistryService), số dư vốn member không được âm sau bút toán.
    /// - Warn-not-block Đ74.1: tổng vốn member &gt; 30% vốn điều lệ (HtxProfile.CharterCapital)
    ///   → trả warning trong result, vẫn ghi sổ (Điều lệ/luật sư quyết cuối).
    /// </summary>
    public interface ICoopCapitalLedgerService
    {
        /// <summary>Ghi 1 bút toán (Contribution/Return/Adjustment). Trả entry + warnings.</summary>
        Task<CoopCapitalMutationResult> RecordAsync(
            Guid htxTenantId,
            Guid memberId,
            CoopCapitalEntryKind kind,
            decimal amount,
            CoopAssetType assetType,
            DateTime effectiveAt,
            Guid recordedByUserId,
            string? certificateRef = null,
            string? note = null,
            CancellationToken ct = default);

        /// <summary>Sổ chi tiết — lọc theo member + effective-as-of.</summary>
        Task<IReadOnlyList<CoopCapitalEntryDto>> ListEntriesAsync(
            Guid htxTenantId,
            Guid? memberId = null,
            DateTime? asOf = null,
            CancellationToken ct = default);

        /// <summary>V_i(member, atDate) = SUM(Amount) với EffectiveAt &lt;= atDate.</summary>
        Task<decimal> GetCapitalAtAsync(Guid memberId, DateTime atDate, CancellationToken ct = default);

        /// <summary>Tổng vốn góp per member của HTX tại asOf (mặc định = now).</summary>
        Task<IReadOnlyList<MemberCapitalSummaryDto>> SummarizeAsync(
            Guid htxTenantId,
            DateTime? asOf = null,
            CancellationToken ct = default);
    }

    public sealed record CoopCapitalMutationResult(
        CoopCapitalEntryDto Entry,
        IReadOnlyList<string> Warnings);

    public sealed record CoopCapitalEntryDto(
        Guid Id,
        Guid MemberId,
        string? MemberNumber,
        string Kind,
        decimal Amount,
        string AssetType,
        DateTime EffectiveAt,
        string? CertificateRef,
        string? Note,
        Guid RecordedByUserId,
        DateTime CreatedAt);

    public sealed record MemberCapitalSummaryDto(
        Guid MemberId,
        string? MemberNumber,
        decimal TotalAmount,
        int EntryCount);
}
