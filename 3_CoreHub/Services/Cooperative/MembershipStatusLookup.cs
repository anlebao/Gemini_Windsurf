using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>Implementation — xem <see cref="IMembershipStatusLookup"/> cho contract + giới hạn.</summary>
    public class MembershipStatusLookup(VanAnDbContext dbContext) : IMembershipStatusLookup
    {
        public async Task<MemberSnapshot?> FindMembershipAtAsync(
            Guid htxTenantId,
            Guid? memberCustomerId,
            Guid? memberTenantId,
            DateTime at,
            CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            TenantId? memberTenantVo = memberTenantId is not null && memberTenantId.Value != Guid.Empty
                ? new TenantId(memberTenantId.Value)
                : null;

            var query = dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.TenantId == htxVo
                    && (m.EffectiveAt ?? m.JoinedAt) <= at
                    && (m.TerminatedAt == null || m.TerminatedAt > at));

            if (memberCustomerId is not null && memberCustomerId.Value != Guid.Empty)
                query = query.Where(m => m.MemberCustomerId == memberCustomerId.Value);
            else if (memberTenantVo is not null)
                query = query.Where(m => m.MemberTenantId == memberTenantVo);
            else
                return null;

            var member = await query
                .OrderByDescending(m => m.JoinedAt)
                .FirstOrDefaultAsync(ct);
            return member is null ? null : ToSnapshot(member);
        }

        public async Task<MemberSnapshot?> GetMemberAtAsync(Guid memberId, DateTime at, CancellationToken ct = default)
        {
            var member = await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.Id == memberId
                    && (m.EffectiveAt ?? m.JoinedAt) <= at
                    && (m.TerminatedAt == null || m.TerminatedAt > at))
                .FirstOrDefaultAsync(ct);
            return member is null ? null : ToSnapshot(member);
        }

        public async Task<bool> IsOfficialMemberAtAsync(
            Guid htxTenantId,
            Guid? memberCustomerId,
            Guid? memberTenantId,
            DateTime at,
            CancellationToken ct = default)
        {
            var snapshot = await FindMembershipAtAsync(htxTenantId, memberCustomerId, memberTenantId, at, ct);
            return snapshot?.MembershipType == MembershipType.OfficialMember;
        }

        private static MemberSnapshot ToSnapshot(Member m) => new(
            m.Id,
            m.MembershipType,
            m.MemberCustomerId,
            m.MemberTenantId?.Value,
            m.EffectiveAt ?? m.JoinedAt,
            m.TerminatedAt);
    }
}
