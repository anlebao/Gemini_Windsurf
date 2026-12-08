using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>Implementation — xem <see cref="ICoopGovernanceService"/> cho contract Đ62.</summary>
    public class CoopGovernanceService(
        VanAnDbContext dbContext,
        IMembershipStatusLookup membershipLookup,
        ILogger<CoopGovernanceService> logger) : ICoopGovernanceService
    {
        public async Task<Guid> CreateTermAsync(
            Guid htxTenantId, string name, DateTime startDate, DateTime? endDate = null,
            string? resolutionRef = null, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var isHtx = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(p => p.TenantId == htxVo, ct);
            if (!isHtx)
                throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");

            var term = CoopGovernanceTerm.Create(htxVo, name, startDate, endDate, resolutionRef);
            dbContext.CoopGovernanceTerms.Add(term);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("CoopTerm {TermId} '{Name}' created for HTX {HtxId}", term.Id, term.Name, htxTenantId);
            return term.Id;
        }

        public async Task CloseTermAsync(Guid termId, string? resolutionRef = null, CancellationToken ct = default)
        {
            var term = await dbContext.CoopGovernanceTerms
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == termId, ct)
                ?? throw new KeyNotFoundException($"Term {termId} not found.");

            term.Close(resolutionRef);

            // Auto-end mọi position còn active của nhiệm kỳ.
            var activePositions = await dbContext.CoopGovernancePositions
                .IgnoreQueryFilters()
                .Where(p => p.TermId == termId && p.EndedAt == null)
                .ToListAsync(ct);
            foreach (var p in activePositions)
                p.End("Term closed", term.ClosedAt);

            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("CoopTerm {TermId} closed — {Count} active positions ended", termId, activePositions.Count);
        }

        public async Task<IReadOnlyList<CoopTermDto>> ListTermsAsync(Guid htxTenantId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var terms = await dbContext.CoopGovernanceTerms
                .IgnoreQueryFilters().AsNoTracking()
                .Where(t => t.TenantId == htxVo)
                .OrderByDescending(t => t.StartDate)
                .ToListAsync(ct);

            var termIds = terms.Select(t => t.Id).ToList();
            var activeCounts = await dbContext.CoopGovernancePositions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => termIds.Contains(p.TermId) && p.EndedAt == null)
                .GroupBy(p => p.TermId)
                .Select(g => new { TermId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TermId, x => x.Count, ct);

            return terms.Select(t => new CoopTermDto(
                t.Id, t.Name, t.StartDate, t.EndDate, t.ResolutionRef,
                t.IsClosed, activeCounts.GetValueOrDefault(t.Id))).ToList();
        }

        public async Task<CoopPositionMutationResult> AppointAsync(
            Guid htxTenantId,
            Guid termId,
            CoopGovernanceRole role,
            Guid? memberId,
            string? externalName,
            DateTime appointedAt,
            Guid appointedByUserId,
            CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var warnings = new List<string>();

            var term = await dbContext.CoopGovernanceTerms
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == termId, ct)
                ?? throw new KeyNotFoundException($"Term {termId} not found.");
            if (term.TenantId != htxVo)
                throw new InvalidOperationException($"Term {termId} does not belong to HTX {htxTenantId}.");
            if (term.IsClosed)
                throw new InvalidOperationException($"Term {termId} is closed — cannot appoint.");

            // Domain guard trước (exactly-one + external-only-Director).
            var position = CoopGovernancePosition.Appoint(htxVo, termId, role, memberId, externalName, appointedAt);

            if (position.MemberId is not null)
            {
                // Đ62.1a/Đ62.3a: chức danh bầu cử phải là thành viên CHÍNH THỨC tại ngày bổ nhiệm.
                var snapshot = await membershipLookup.GetMemberAtAsync(position.MemberId.Value, appointedAt, ct);
                if (snapshot is null)
                    throw new InvalidOperationException(
                        $"Member {position.MemberId} has no effective membership at {appointedAt:d}.");
                if (snapshot.MembershipType != MembershipType.OfficialMember)
                    throw new InvalidOperationException(
                        $"Role {role} requires an OfficialMember (Đ62 Luật HTX 2023) — member is {snapshot.MembershipType}.");

                await EnforceNoConcurrentPositionsAsync(termId, position.MemberId.Value, role, ct);
            }
            else
            {
                warnings.Add("Đ62.2a: giám đốc thuê ngoài — lưu ý kiểm soát viên giám sát hợp đồng thuê.");
            }

            dbContext.CoopGovernancePositions.Add(position);
            await dbContext.SaveChangesAsync(ct);

            var memberNumber = position.MemberId is null
                ? null
                : await GetMemberNumberAsync(position.MemberId.Value, ct);

            logger.LogInformation(
                "CoopPosition {Role} appointed: term {TermId} member {MemberId} external '{External}' by {UserId}",
                role, termId, position.MemberId, externalName, appointedByUserId);

            return new CoopPositionMutationResult(
                ToDto(position, memberNumber), warnings);
        }

        /// <summary>
        /// Đ62.1b/2b/3b: Controller không kiêm chức danh quản lý; 1 người không trùng role 2 lần
        /// trong cùng nhiệm kỳ. BLOCK bằng InvalidOperationException.
        /// </summary>
        private async Task EnforceNoConcurrentPositionsAsync(
            Guid termId, Guid memberId, CoopGovernanceRole newRole, CancellationToken ct)
        {
            var activeRoles = await dbContext.CoopGovernancePositions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TermId == termId && p.MemberId == memberId && p.EndedAt == null)
                .Select(p => p.Role)
                .ToListAsync(ct);

            if (activeRoles.Contains(newRole))
                throw new InvalidOperationException(
                    $"Member already holds an active {newRole} position in this term.");

            // Kiểm soát viên không kiêm nhiệm chức danh quản lý (và ngược lại).
            var conflicts = newRole == CoopGovernanceRole.Controller
                ? activeRoles.Any(r => r != CoopGovernanceRole.Controller)
                : activeRoles.Contains(CoopGovernanceRole.Controller);
            if (conflicts)
                throw new InvalidOperationException(
                    "Đ62 Luật HTX 2023: Controller không được kiêm chức danh quản lý (HĐQT/Giám đốc) trong cùng nhiệm kỳ.");
        }

        public async Task EndPositionAsync(Guid positionId, DateTime? endedAt, string? reason, CancellationToken ct = default)
        {
            var position = await dbContext.CoopGovernancePositions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.Id == positionId, ct)
                ?? throw new KeyNotFoundException($"Position {positionId} not found.");

            position.End(reason, endedAt);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("CoopPosition {PositionId} ended: {Reason}", positionId, reason);
        }

        public async Task<IReadOnlyList<CoopPositionDto>> ListRosterAsync(
            Guid htxTenantId, Guid? termId = null, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var query = dbContext.CoopGovernancePositions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == htxVo);
            if (termId is not null && termId.Value != Guid.Empty)
                query = query.Where(p => p.TermId == termId.Value);

            var positions = await query
                .OrderByDescending(p => p.AppointedAt)
                .ToListAsync(ct);

            var memberIds = positions.Where(p => p.MemberId is not null).Select(p => p.MemberId!.Value).ToList();
            var memberNumbers = memberIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await dbContext.Members
                    .IgnoreQueryFilters().AsNoTracking()
                    .Where(m => memberIds.Contains(m.Id))
                    .ToDictionaryAsync(m => m.Id, m => m.MemberNumber, ct);

            return positions
                .Select(p => ToDto(p, p.MemberId is null ? null : memberNumbers.GetValueOrDefault(p.MemberId.Value)))
                .ToList();
        }

        private async Task<string?> GetMemberNumberAsync(Guid memberId, CancellationToken ct)
        {
            return await dbContext.Members
                .IgnoreQueryFilters().AsNoTracking()
                .Where(m => m.Id == memberId)
                .Select(m => m.MemberNumber)
                .FirstOrDefaultAsync(ct);
        }

        private static CoopPositionDto ToDto(CoopGovernancePosition p, string? memberNumber) => new(
            p.Id, p.TermId, p.Role.ToString(), p.MemberId, memberNumber,
            p.ExternalName, p.AppointedAt, p.EndedAt, p.EndReason, p.IsActive);
    }
}
