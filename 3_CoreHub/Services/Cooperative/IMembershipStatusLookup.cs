using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Point-in-time membership lookup.
    /// Trả lời "party X có phải thành viên chính thức của HTX tại thời điểm T không?" —
    /// dependency gốc của Internal/External classifier (Đ4.1 Luật HTX 2023) và governance rules.
    ///
    /// Hiệu lực: (EffectiveAt ?? JoinedAt) &lt;= at AND (TerminatedAt == null OR TerminatedAt &gt; at).
    /// GIỚI HẠN ĐÃ BIẾT: chu kỳ Suspended không có timestamp trên Member → không tái tạo được
    /// khoảng đình chỉ lịch sử — coi member suspended-hiện-tại vẫn "active tại at" nếu trong
    /// EffectiveAt..TerminatedAt. Đủ dùng cho classification/governance (conservative).
    /// </summary>
    public interface IMembershipStatusLookup
    {
        /// <summary>Tìm membership của 1 party (customer XOR tenant) trong HTX, hiệu lực tại `at`.</summary>
        Task<MemberSnapshot?> FindMembershipAtAsync(
            Guid htxTenantId,
            Guid? memberCustomerId,
            Guid? memberTenantId,
            DateTime at,
            CancellationToken ct = default);

        /// <summary>Snapshot member theo Id, hiệu lực tại `at` (null nếu không tồn tại/chưa-hết hiệu lực).</summary>
        Task<MemberSnapshot?> GetMemberAtAsync(Guid memberId, DateTime at, CancellationToken ct = default);

        /// <summary>Party có phải thành viên CHÍNH THỨC (OfficialMember) của HTX tại `at` không.</summary>
        Task<bool> IsOfficialMemberAtAsync(
            Guid htxTenantId,
            Guid? memberCustomerId,
            Guid? memberTenantId,
            DateTime at,
            CancellationToken ct = default);
    }

    /// <summary>Snapshot tối thiểu của Member tại 1 thời điểm — không PII.</summary>
    public sealed record MemberSnapshot(
        Guid MemberId,
        MembershipType MembershipType,
        Guid? MemberCustomerId,
        Guid? MemberTenantId,
        DateTime EffectiveAt,
        DateTime? TerminatedAt);
}
