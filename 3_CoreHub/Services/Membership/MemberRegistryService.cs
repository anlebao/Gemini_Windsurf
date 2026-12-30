using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using UserTenant = VanAn.Shared.Domain.Aggregates.UserAggregate.UserTenant;

namespace VanAn.CoreHub.Services.Membership
{
    /// <summary>
    /// Membership Infrastructure (2026-09-29): Sổ đăng ký thành viên điện tử (SRS §17).
    ///
    /// Data Integrity Contract (master_plan mục 6):
    /// - Cấm xóa member vật lý — lifecycle bằng status transition (SRS §7).
    /// - GetStatusAsync (public verify) KHÔNG PII — SRS §22.
    /// - ListForCustomerAsync = cross-tenant read CÓ CHỦ ĐÍCH (member là khách của nhiều HTX) —
    ///   authz ở tầng API theo actor đăng nhập.
    /// </summary>
    public class MemberRegistryService(
        IVanAnDbContext dbContext,
        ILogger<MemberRegistryService> logger,
        IOutboxRepository? outboxRepository = null,
        INatsEventPublisher? natsPublisher = null) : IMemberRegistryService
    {
        /// <summary>Member-as-User: mật khẩu mặc định khi officer cấp tài khoản — bắt buộc đổi lần đầu.</summary>
        public const string DefaultMemberPassword = "Demo@2026";

        public async Task<IReadOnlyList<MemberDto>> ListForHtxAsync(
            Guid htxTenantId,
            string? status = null,
            CancellationToken ct = default)
        {
            var htxTenantIdVo = new TenantId(htxTenantId);
            var query = dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.TenantId == htxTenantIdVo);

            if (!string.IsNullOrWhiteSpace(status)
                && Enum.TryParse<MemberStatus>(status, ignoreCase: true, out var statusEnum))
            {
                query = query.Where(m => m.Status == statusEnum);
            }

            var members = await query
                .OrderByDescending(m => m.JoinedAt)
                .ToListAsync(ct);

            var names = await ResolveDisplayNamesAsync(members, ct);
            return members.Select(m => MapToDto(m, names.GetValueOrDefault(m.Id))).ToList();
        }

        /// <summary>QC #215: batch-resolve tên member — customer fullname (cá nhân) hoặc tenant name (DN/HKD).
        /// Key = Member.Id để tránh collision khi 1 customer/tenant xuất hiện nhiều lần.</summary>
        private async Task<Dictionary<Guid, string>> ResolveDisplayNamesAsync(List<Member> members, CancellationToken ct)
        {
            var customerIds = members.Where(m => m.MemberCustomerId is not null)
                .Select(m => m.MemberCustomerId!.Value).Distinct().ToList();
            var tenantIds = members.Where(m => m.MemberTenantId is not null)
                .Select(m => m.MemberTenantId!).Distinct().ToList();

            var customerNames = await dbContext.Customers
                .IgnoreQueryFilters().AsNoTracking()
                .Where(c => customerIds.Contains(c.Id))
                .Select(c => new { c.Id, c.FullName })
                .ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
            var tenantNames = await dbContext.Tenants
                .IgnoreQueryFilters().AsNoTracking()
                .Where(t => tenantIds.Contains(t.Id))
                .Select(t => new { t.Id, t.Name })
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

            var result = new Dictionary<Guid, string>();
            foreach (var m in members)
            {
                if (m.MemberCustomerId is not null && customerNames.TryGetValue(m.MemberCustomerId.Value, out var cn))
                    result[m.Id] = cn;
                else if (m.MemberTenantId is not null && tenantNames.TryGetValue(m.MemberTenantId, out var tn))
                    result[m.Id] = tn;
            }
            return result;
        }

        public async Task<MemberDto?> GetAsync(Guid memberId, CancellationToken ct = default)
        {
            var member = await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct);
            if (member is null) return null;
            var names = await ResolveDisplayNamesAsync(new List<Member> { member }, ct);
            return MapToDto(member, names.GetValueOrDefault(member.Id));
        }

        public async Task<MemberStatusDto?> GetStatusAsync(string memberNumber, CancellationToken ct = default)
        {
            // Public verify (SRS §22): tra theo MemberNumber (token từ QR). Cross-tenant có chủ đích —
            // bất kỳ ai quét QR đều được xem status, KHÔNG được xem PII.
            var member = await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.MemberNumber == memberNumber, ct);
            if (member is null) return null;

            var tenant = await dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == member.TenantId, ct);

            return new MemberStatusDto(
                IsActive: member.IsActive(),
                Status: member.Status.ToString(),
                MemberNumber: member.MemberNumber,
                HtxName: tenant?.Name,
                JoinedAt: member.JoinedAt);
        }

        public async Task UpdateCapitalCommitmentAsync(Guid memberId, decimal? amount, CancellationToken ct = default)
        {
            var member = await dbContext.Members
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct)
                ?? throw new KeyNotFoundException($"Member {memberId} not found.");
            member.UpdateCapitalCommitment(amount);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Member {MemberId} capital commitment updated → {Amount}", memberId, amount);
        }

        public async Task SuspendAsync(Guid memberId, string reason, CancellationToken ct = default)
        {
            var member = await LoadAsync(memberId, ct);
            member.Suspend(reason);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Member {MemberId} suspended: {Reason}", memberId, reason);
        }

        public async Task ReactivateAsync(Guid memberId, CancellationToken ct = default)
        {
            var member = await LoadAsync(memberId, ct);
            member.Reactivate();
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Member {MemberId} reactivated", memberId);
        }

        public async Task ResignAsync(Guid memberId, string reason, CancellationToken ct = default)
        {
            var member = await LoadAsync(memberId, ct);
            member.Resign(reason);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Member {MemberId} resigned: {Reason}", memberId, reason);
        }

        public async Task TerminateAsync(Guid memberId, string reason, CancellationToken ct = default)
        {
            var member = await LoadAsync(memberId, ct);
            member.Terminate(reason);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Member {MemberId} terminated: {Reason}", memberId, reason);
        }

        /// <inheritdoc />
        /// <summary>Luồng 2 (2026-10-02, user directive): SystemAdmin add tenant làm thành viên HTX.</summary>
        public async Task<Guid> AddMemberAsync(
            Guid htxTenantId,
            Guid memberTenantId,
            MembershipType membershipType,
            decimal? capitalContributionAmount,
            Guid reviewedByUserId,
            CancellationToken ct = default)
        {
            if (memberTenantId == Guid.Empty)
                throw new ArgumentException("Member tenant id cannot be empty.", nameof(memberTenantId));
            if (reviewedByUserId == Guid.Empty)
                throw new ArgumentException("ReviewedByUserId cannot be empty.", nameof(reviewedByUserId));

            // Guard D6: góp vốn theo loại thành viên (Luật HTX 2023 + user directive).
            if (membershipType == MembershipType.LinkedNonCapitalMember && capitalContributionAmount is not null)
                throw new ArgumentException("Linked non-capital member cannot declare a capital contribution.", nameof(capitalContributionAmount));
            if (membershipType != MembershipType.LinkedNonCapitalMember
                && (capitalContributionAmount is null || capitalContributionAmount.Value <= 0))
                throw new ArgumentException("Official and linked-capital members require a capital contribution amount (> 0).", nameof(capitalContributionAmount));

            var htxTenantIdVo = new TenantId(htxTenantId);

            // Guard: HTX phải đã kích hoạt Membership (HtxProfile tồn tại).
            var htxExists = await dbContext.HtxProfiles
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == htxTenantIdVo, ct);
            if (!htxExists)
                throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");

            // Guard D7: member tenant phải đã verify (Active).
            var memberTenant = await dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == new TenantId(memberTenantId), ct);
            if (memberTenant is null || memberTenant.Status != TenantStatus.Active)
                throw new InvalidOperationException(
                    $"Tenant {memberTenantId} must be verified (Active) before joining an HTX as member.");
            if (memberTenantId == htxTenantId)
                throw new InvalidOperationException("A tenant cannot be a member of its own HTX (self-membership).");

            // Duplicate guard: (htx, memberTenant) — unique index UX_Members_HtxTenant.
            var exists = await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(m => m.TenantId == htxTenantIdVo && m.MemberTenantId == new TenantId(memberTenantId), ct);
            if (exists)
                throw new InvalidOperationException($"Tenant {memberTenantId} is already a member of HTX {htxTenantId}.");

            var memberNumber = await GenerateMemberNumberAsync(htxTenantIdVo, ct);
            var member = Member.CreateActive(
                htxTenantIdVo,
                memberNumber,
                membershipType,
                memberCustomerId: null,
                memberTenantId: new TenantId(memberTenantId),
                capitalContributionAmount: capitalContributionAmount);

            dbContext.Members.Add(member);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "Member {MemberId} ({MemberNumber}) added to HTX {HtxId} by SystemAdmin {AdminId} — tenant {MemberTenantId}, type {Type}, capital {Capital}",
                member.Id, memberNumber, htxTenantId, reviewedByUserId, memberTenantId, membershipType, capitalContributionAmount);
            return member.Id;
        }

        public async Task<IReadOnlyList<MemberDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct = default)
        {
            // "HTX của tôi" — member xem các HTX mình đang tham gia (multi-HTX — SRS §19).
            // Cross-tenant read CÓ CHỦ ĐÍCH (mục 7) — authz theo actor ở API, KHÔNG theo tenant context.
            var members = await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.MemberCustomerId == customerId)
                .OrderByDescending(m => m.JoinedAt)
                .ToListAsync(ct);

            var names = await ResolveDisplayNamesAsync(members, ct);
            return members.Select(m => MapToDto(m, names.GetValueOrDefault(m.Id))).ToList();
        }

        // ── Member-as-User (2026-12-30 — task htx_member_user_accounts) ──────────

        /// <inheritdoc />
        public async Task<MemberAccountDto> ProvisionUserAccountAsync(
            Guid memberId, Guid actorUserId, string? username = null, CancellationToken ct = default)
        {
            var member = await LoadAsync(memberId, ct);
            if (member.MemberUserId is not null)
                throw new InvalidOperationException(
                    $"Member {member.MemberNumber} đã có tài khoản đăng nhập — dùng re-provision (cấp lại).");

            return await CreateAccountAsync(member, actorUserId, username, ct);
        }

        /// <inheritdoc />
        public async Task<MemberAccountDto> ReprovisionUserAccountAsync(
            Guid memberId, Guid actorUserId, CancellationToken ct = default)
        {
            var member = await LoadAsync(memberId, ct);

            // Chưa từng provision → cấp mới (username mặc định).
            if (member.MemberUserId is null)
                return await CreateAccountAsync(member, actorUserId, username: null, ct);

            // Re-provision = reset về password mặc định trên CÙNG user row:
            // giữ username + identity/audit continuity, tránh đụng unique username.
            var user = await dbContext.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == member.MemberUserId.Value, ct)
                ?? throw new InvalidOperationException(
                    $"Tài khoản đã link (user {member.MemberUserId}) không tồn tại — dùng provision mới.");

            if (!user.IsActive) user.Reactivate();
            user.ChangePassword(BCrypt.Net.BCrypt.HashPassword(DefaultMemberPassword, 12));
            user.RequirePasswordChange();
            user.BumpTokenVersion(); // revoke mọi JWT cũ — security reset
            await dbContext.SaveChangesAsync(ct);
            await PropagateUserUpsertedAsync(user, ct);

            logger.LogInformation(
                "Member account reprovisioned (password reset): member {MemberId} ({MemberNumber}) → user {UserId} ({Username}) by {ActorId}",
                member.Id, member.MemberNumber, user.Id, user.Username, actorUserId);
            return new MemberAccountDto(member.Id, member.MemberNumber, user.Id, user.Username, MustChangePassword: true);
        }

        /// <inheritdoc />
        public async Task<MemberDto?> GetForUserAsync(
            Guid userId, Guid htxTenantId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var member = await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.MemberUserId == userId && m.TenantId == htxVo, ct);
            if (member is null) return null;
            var names = await ResolveDisplayNamesAsync(new List<Member> { member }, ct);
            return MapToDto(member, names.GetValueOrDefault(member.Id));
        }

        /// <summary>
        /// Tạo DemoUser(Role=HtxMember, MustChangePassword) + UserTenant + link Member.
        /// Username mặc định = "mem-" + member number lowercase (OQ1: mem-htx-2026-0001).
        /// Username là định danh GLOBAL — check unique toàn hệ thống (pattern UserManagementService).
        /// </summary>
        private async Task<MemberAccountDto> CreateAccountAsync(
            Member member, Guid actorUserId, string? username, CancellationToken ct)
        {
            var resolved = string.IsNullOrWhiteSpace(username)
                ? $"mem-{member.MemberNumber.ToLowerInvariant()}"
                : username.Trim();
            var usernameLower = resolved.ToLowerInvariant();

            var conflict = await dbContext.Users
                .IgnoreQueryFilters()
                .AnyAsync(u => u.Username.ToLower() == usernameLower, ct);
            if (!conflict)
            {
                conflict = await dbContext.PlatformUsers
                    .IgnoreQueryFilters()
                    .AnyAsync(u => u.Username.ToLower() == usernameLower, ct);
            }
            if (conflict)
                throw new InvalidOperationException(
                    $"Username '{resolved}' đã tồn tại — chọn username khác.");

            // DisplayName = tên party (customer fullname / tenant name); fallback member number.
            var names = await ResolveDisplayNamesAsync(new List<Member> { member }, ct);
            var displayName = names.GetValueOrDefault(member.Id) ?? member.MemberNumber;

            var user = new DemoUser(
                member.TenantId, resolved, BCrypt.Net.BCrypt.HashPassword(DefaultMemberPassword, 12),
                displayName, UserRole.HtxMember);
            user.RequirePasswordChange();

            dbContext.Users.Add(user);
            dbContext.UserTenants.Add(new UserTenant(user.Id, member.TenantId.Value, UserRole.HtxMember));
            member.AssignUserAccount(user.Id);
            await dbContext.SaveChangesAsync(ct);
            await PropagateUserUpsertedAsync(user, ct);

            logger.LogInformation(
                "Member account provisioned: member {MemberId} ({MemberNumber}) → user {UserId} ({Username}) by {ActorId} — must-change-password",
                member.Id, member.MemberNumber, user.Id, resolved, actorUserId);
            return new MemberAccountDto(member.Id, member.MemberNumber, user.Id, resolved, MustChangePassword: true);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// PG→SQLite mirror: user provision/reset trên Gateway (PG) phải xuống SQLite
        /// để member login ShopERP được — giống TenantOnboardingService.PublishUserUpsertedEventAsync.
        /// 2 legs: outbox "UserUpserted" (durable — NatsSyncWorker → vanan.cloud.user.upserted)
        /// + direct publish (immediate, non-fatal nếu NATS chết).
        /// Payload kèm MustChangePassword (contract extension — subscriber apply khi có field).
        /// </summary>
        private async Task PropagateUserUpsertedAsync(DemoUser user, CancellationToken ct)
        {
            var payload = new
            {
                UserId = user.Id,
                TenantId = user.TenantId.Value,
                Username = user.Username,
                PasswordHash = user.PasswordHash,
                DisplayName = user.DisplayName,
                Role = (int)user.Role,
                IsActive = user.IsActive,
                TrustLevel = (int)user.TrustLevel,
                MustChangePassword = user.MustChangePassword
            };
            var json = JsonSerializer.Serialize(payload);

            if (outboxRepository is not null)
            {
                await outboxRepository.EnqueueAsync(new OutboxEvent(
                    user.TenantId,
                    new ElectronicInvoiceId(Guid.Empty),
                    "UserUpserted",
                    json,
                    correlationId: user.Id), ct);
                // EnqueueAsync chỉ AddAsync (UoW pattern) — phải SaveChanges để event persist
                // → NatsSyncWorker publish lên vanan.cloud.user.upserted.
                await dbContext.SaveChangesAsync(ct);
            }

            if (natsPublisher is not null)
            {
                try
                {
                    await natsPublisher.PublishAsync(
                        "vanan.cloud.user.upserted",
                        JsonSerializer.SerializeToUtf8Bytes(payload),
                        headers: null, ct);
                }
                catch (Exception ex)
                {
                    // Local write đã commit — direct publish fail non-fatal (outbox leg vẫn deliver).
                    logger.LogWarning(ex, "Member account user.upserted direct publish failed for {UserId}", user.Id);
                }
            }
        }

        /// <summary>Member number MEM-{htxSlug}-{seq:D6} (SRS §18) — unique index bảo vệ race.</summary>
        private async Task<string> GenerateMemberNumberAsync(TenantId htxTenantId, CancellationToken ct)
        {
            var tenant = await dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == htxTenantId, ct);
            var slug = tenant?.Settings?.Slug ?? "HTX";

            var count = await dbContext.Members
                .IgnoreQueryFilters()
                .CountAsync(m => m.TenantId == htxTenantId, ct);

            return $"MEM-{slug}-{count + 1:D6}";
        }

        private async Task<Member> LoadAsync(Guid memberId, CancellationToken ct)
        {
            return await dbContext.Members
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct)
                ?? throw new KeyNotFoundException($"Member {memberId} not found.");
        }

        private static MemberDto MapToDto(Member m, string? displayName = null) => new(
            Id: m.Id,
            HtxTenantId: m.TenantId.Value,
            MemberCustomerId: m.MemberCustomerId,
            MemberTenantId: m.MemberTenantId?.Value,
            MembershipType: m.MembershipType.ToString(),
            MemberNumber: m.MemberNumber,
            Status: m.Status.ToString(),
            JoinedAt: m.JoinedAt,
            ApprovedAt: m.ApprovedAt,
            EffectiveAt: m.EffectiveAt,
            TerminatedAt: m.TerminatedAt,
            StatusReason: m.StatusReason,
            CapitalContributionAmount: m.CapitalContributionAmount,
            DisplayName: displayName,
            MemberUserId: m.MemberUserId);
    }
}
