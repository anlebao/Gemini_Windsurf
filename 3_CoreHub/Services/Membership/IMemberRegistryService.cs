using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Membership
{
    /// <summary>
    /// Membership Infrastructure (2026-09-29): Sổ đăng ký thành viên điện tử (SRS §17, §22).
    /// Registry PG-only (A3 — không sync SQLite).
    ///
    /// Public status verify (GetStatusAsync) KHÔNG trả PII — chỉ status + HTX name + joined (SRS §22).
    /// </summary>
    public interface IMemberRegistryService
    {
        /// <summary>Danh sách thành viên của 1 HTX (HTX officer, tenant-scoped).</summary>
        Task<IReadOnlyList<MemberDto>> ListForHtxAsync(Guid htxTenantId, string? status = null, CancellationToken ct = default);

        /// <summary>
        /// 2026-10-02 (Luồng 2 — SystemAdmin): thêm tenant làm thành viên HTX trực tiếp.
        /// Guard: HTX phải có HtxProfile · member tenant phải Active (verify) · góp vốn theo loại (D6) · duplicate (htx, tenant).
        /// </summary>
        Task<Guid> AddMemberAsync(
            Guid htxTenantId,
            Guid memberTenantId,
            MembershipType membershipType,
            decimal? capitalContributionAmount,
            Guid reviewedByUserId,
            CancellationToken ct = default);

        /// <summary>Chi tiết 1 member (HTX officer).</summary>
        Task<MemberDto?> GetAsync(Guid memberId, CancellationToken ct = default);

        /// <summary>
        /// Public verification (SRS §22 — quét Member QR). Tra theo MemberNumber.
        /// KHÔNG PII: chỉ Active flag + status + member number + HTX name + joined.
        /// Cross-tenant read CÓ CHỦ ĐÍCH (IgnoreQueryFilters) — token/QR là credential.
        /// </summary>
        Task<MemberStatusDto?> GetStatusAsync(string memberNumber, CancellationToken ct = default);

        /// <summary>Active → Suspended (tạm đình chỉ — chỉ Active).</summary>
        /// <summary>QC #215: cập nhật vốn góp cam kết — member qua application flow vào với null,
        /// cần đường cập nhật sau (ảnh hưởng pool vốn distribution).</summary>
        Task UpdateCapitalCommitmentAsync(Guid memberId, decimal? amount, CancellationToken ct = default);

        Task SuspendAsync(Guid memberId, string reason, CancellationToken ct = default);

        /// <summary>Suspended → Active (khôi phục — chỉ Suspended).</summary>
        Task ReactivateAsync(Guid memberId, CancellationToken ct = default);

        /// <summary>Active/Suspended → Resigned (tự rút).</summary>
        Task ResignAsync(Guid memberId, string reason, CancellationToken ct = default);

        /// <summary>Active/Suspended → Terminated (chấm dứt tư cách).</summary>
        Task TerminateAsync(Guid memberId, string reason, CancellationToken ct = default);

        /// <summary>Danh sách HTX mà 1 network identity (customer) đang là member — cross-tenant read có chủ đích.</summary>
        Task<IReadOnlyList<MemberDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct = default);

        // ── Member-as-User (2026-12-30 — task htx_member_user_accounts) ──────────

        /// <summary>
        /// Officer cấp tài khoản đăng nhập ShopERP cho member: DemoUser (Role=HtxMember) +
        /// UserTenant + Member.MemberUserId. Password mặc định Demo@2026, bắt buộc đổi lần đầu.
        /// Username mặc định = member number lowercase; throw nếu member đã có account (dùng re-provision).
        /// </summary>
        Task<MemberAccountDto> ProvisionUserAccountAsync(
            Guid memberId, Guid actorUserId, string? username = null, CancellationToken ct = default);

        /// <summary>Thu hồi + cấp lại tài khoản (quên password / nhân sự mới): deactivate user cũ, tạo user mới.</summary>
        Task<MemberAccountDto> ReprovisionUserAccountAsync(
            Guid memberId, Guid actorUserId, CancellationToken ct = default);

        /// <summary>Member resolve chính mình theo userId (JWT sub) + tenant_id claim — member portal /htx/me.</summary>
        Task<MemberDto?> GetForUserAsync(Guid userId, Guid htxTenantId, CancellationToken ct = default);
    }
}
