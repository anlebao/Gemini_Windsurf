using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Roster quản trị HTX — nhiệm kỳ + chức danh.
    /// Luật HTX 2023 Đ62:
    /// - Chỉ Director được thuê ngoài (Đ62.2a) — enforce domain factory + CHECK constraint.
    /// - BoardMember/Chairperson/Controller bắt buộc OfficialMember TẠI ngày bổ nhiệm
    ///   (point-in-time qua IMembershipStatusLookup).
    /// - Kiêm nhiệm cấm (Đ62.1b/2b/3b): Controller không đồng thời giữ chức danh quản lý khác;
    ///   1 người không giữ 2 chức danh trùng role trong cùng nhiệm kỳ. Vi phạm = BLOCK.
    /// </summary>
    public interface ICoopGovernanceService
    {
        // ── Terms ──
        Task<Guid> CreateTermAsync(
            Guid htxTenantId, string name, DateTime startDate, DateTime? endDate = null,
            string? resolutionRef = null, CancellationToken ct = default);

        /// <summary>Đóng nhiệm kỳ + tự động End() mọi position đang active của term.</summary>
        Task CloseTermAsync(Guid termId, string? resolutionRef = null, CancellationToken ct = default);

        Task<IReadOnlyList<CoopTermDto>> ListTermsAsync(Guid htxTenantId, CancellationToken ct = default);

        // ── Positions ──
        Task<CoopPositionMutationResult> AppointAsync(
            Guid htxTenantId,
            Guid termId,
            CoopGovernanceRole role,
            Guid? memberId,
            string? externalName,
            DateTime appointedAt,
            Guid appointedByUserId,
            CancellationToken ct = default);

        Task EndPositionAsync(Guid positionId, DateTime? endedAt, string? reason, CancellationToken ct = default);

        /// <summary>Roster — lọc theo term (null = tất cả terms của HTX).</summary>
        Task<IReadOnlyList<CoopPositionDto>> ListRosterAsync(
            Guid htxTenantId, Guid? termId = null, CancellationToken ct = default);
    }

    public sealed record CoopTermDto(
        Guid Id, string Name, DateTime StartDate, DateTime? EndDate,
        string? ResolutionRef, bool IsClosed, int ActivePositionCount);

    public sealed record CoopPositionDto(
        Guid Id, Guid TermId, string Role, Guid? MemberId, string? MemberNumber,
        string? ExternalName, DateTime AppointedAt, DateTime? EndedAt, string? EndReason, bool IsActive);

    public sealed record CoopPositionMutationResult(
        CoopPositionDto Position,
        IReadOnlyList<string> Warnings);
}
