using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>
    /// Cooperative Economic Engine CE-2.1 (2026-12-21): classifier nội bộ/ngoại per Đ4.1 +
    /// reconcile với account-level (Order.IsInternalToHtx → 511/512).
    /// - INTERNAL chỉ khi buyer là OfficialMember TẠI thời điểm giao dịch (point-in-time,
    ///   qua MembershipStatusLookup) + có evidence thỏa thuận (MembershipApplication approved
    ///   hoặc member record — hồ sơ giấy offline ở pilot).
    /// - Thành viên liên kết (góp vốn lẫn không) → EXTERNAL. Member→member qua sàn → EXTERNAL (Q4 chốt).
    /// - Append-only: reclassify tạo entry mới supersede; idempotent khi kết quả không đổi.
    /// - Reconcile chỉ báo cáo chênh lệch, không tự sửa sổ kế toán.
    /// </summary>
    public interface ITransactionClassifier
    {
        /// <summary>Classify 1 order của HTX (tenant isolation: order không thuộc HTX → KeyNotFound).</summary>
        Task<TransactionClassificationDto> ClassifyOrderAsync(
            Guid htxTenantId, Guid orderId, Guid classifiedByUserId, CancellationToken ct = default);

        /// <summary>Re-run classify toàn bộ orders của HTX trong kỳ — trả số order đã xử lý.</summary>
        Task<int> ClassifyPeriodAsync(
            Guid htxTenantId, DateTime? from, DateTime? to, Guid classifiedByUserId, CancellationToken ct = default);

        /// <summary>Danh sách classification (mặc định latest-only; includeHistory=true → gồm entries đã supersede).</summary>
        Task<IReadOnlyList<TransactionClassificationDto>> ListAsync(
            Guid htxTenantId, DateTime? from, DateTime? to, string? label,
            bool includeHistory = false, CancellationToken ct = default);

        /// <summary>
        /// So sánh Σ INTERNAL/EXTERNAL (legal, transaction-level) vs Order.IsInternalToHtx
        /// (account flag) vs JournalEntry 511/512 — báo lệch + lý do per-order, không auto-fix.
        /// </summary>
        Task<ReconcileReportDto> ReconcileAsync(
            Guid htxTenantId, DateTime? from, DateTime? to, CancellationToken ct = default);
    }

    public sealed record TransactionClassificationDto(
        Guid Id, string SourceType, Guid SourceId, string Label,
        decimal Amount, decimal InternalAmount, decimal ExternalAmount,
        Guid? BuyerCustomerId, Guid? BuyerMemberId, string? BuyerMemberNumber,
        string? AgreementRef, string RuleVersion, DateTime ClassifiedAt,
        bool IsLatest, DateTime? SourceDate);

    public sealed record ReconcileReportDto(
        int OrderCount,
        decimal ClassifiedInternalTotal, decimal ClassifiedExternalTotal,
        decimal FlagInternalTotal, decimal FlagExternalTotal,
        decimal JournalInternalTotal, decimal JournalExternalTotal,
        int FlagMismatchCount,
        IReadOnlyList<ReconcileMismatchDto> Mismatches);

    public sealed record ReconcileMismatchDto(
        Guid OrderId, DateTime OrderDate, decimal Amount,
        bool FlagInternal, string ClassifiedLabel, string Reason);
}
