using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>Implementation — xem <see cref="ICoopCapitalLedgerService"/> cho contract.</summary>
    public class CoopCapitalLedgerService(
        VanAnDbContext dbContext,
        ILogger<CoopCapitalLedgerService> logger,
        // UC-POR-04 (CE-2.3): notify member khi vốn thay đổi — optional để test seed không bắt buộc;
        // DI inject khi chạy thật. Notify non-fatal (best-effort).
        INotificationCenterService? notificationCenter = null) : ICoopCapitalLedgerService
    {
        /// <summary>Đ74.1 Luật HTX 2023: trần vốn góp 1 thành viên = 30% vốn điều lệ.</summary>
        private const decimal MaxMemberCapitalPct = 0.30m;

        public async Task<CoopCapitalMutationResult> RecordAsync(
            Guid htxTenantId,
            Guid memberId,
            CoopCapitalEntryKind kind,
            decimal amount,
            CoopAssetType assetType,
            DateTime effectiveAt,
            Guid recordedByUserId,
            string? certificateRef = null,
            string? note = null,
            CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);

            // Guard: HTX phải đã kích hoạt.
            var htx = await dbContext.HtxProfiles
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.TenantId == htxVo, ct)
                ?? throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");

            // Guard: member tồn tại + thuộc HTX.
            var member = await dbContext.Members
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct)
                ?? throw new KeyNotFoundException($"Member {memberId} not found.");
            if (member.TenantId != htxVo)
                throw new InvalidOperationException($"Member {memberId} does not belong to HTX {htxTenantId}.");

            // Guard D6 nhất quán: thành viên liên kết không góp vốn KHÔNG có sổ vốn.
            if (member.MembershipType == MembershipType.LinkedNonCapitalMember)
                throw new InvalidOperationException(
                    "Linked non-capital member cannot have capital entries (guard D6 — Luật HTX 2023).");

            var entry = CoopCapitalEntry.Record(
                htxVo, memberId, kind, amount, assetType, effectiveAt,
                recordedByUserId, certificateRef, note);

            var warnings = new List<string>();

            // Số dư vốn member sau bút toán — cấm âm (hoàn trả vượt vốn hiện có = sai dữ liệu).
            var currentTotal = await GetCapitalAtAsync(memberId, effectiveAt, ct);
            var newTotal = currentTotal + entry.Amount;
            if (newTotal < 0)
                throw new InvalidOperationException(
                    $"Capital balance would go negative for member {memberId}: {currentTotal:N0} + ({entry.Amount:N0}) = {newTotal:N0}.");

            // Đ74.1 warn-not-block: tổng vốn member > 30% vốn điều lệ.
            if (htx.CharterCapital is > 0 && newTotal > MaxMemberCapitalPct * htx.CharterCapital.Value)
            {
                warnings.Add(
                    $"Đ74.1: vốn góp member {newTotal:N0} vượt 30% vốn điều lệ " +
                    $"({MaxMemberCapitalPct * htx.CharterCapital.Value:N0} của {htx.CharterCapital.Value:N0}) — cần Đại hội/Điều lệ cho phép.");
            }

            dbContext.CoopCapitalEntries.Add(entry);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "CoopCapital {Kind} {Amount} recorded: member {MemberId} HTX {HtxId} effective {EffectiveAt} by {UserId} (warnings: {WarnCount})",
                kind, entry.Amount, memberId, htxTenantId, effectiveAt, recordedByUserId, warnings.Count);

            // UC-POR-04: notify member (customer-side) khi vốn góp thay đổi — best-effort.
            if (notificationCenter is not null && member.MemberCustomerId is not null)
            {
                try
                {
                    await notificationCenter.CreateForCustomerAsync(
                        member.MemberCustomerId.Value,
                        NotificationCategory.System,
                        "Vốn góp HTX đã cập nhật",
                        $"Bút toán {kind} {entry.Amount:N0}đ đã ghi nhận — số dư vốn mới {newTotal:N0}đ.",
                        actionUrl: "/coop/statement",
                        referenceType: "CoopCapitalEntry",
                        referenceId: entry.Id,
                        ct: CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Notify member {MemberId} for capital entry failed (non-fatal)", memberId);
                }
            }

            return new CoopCapitalMutationResult(ToDto(entry, member.MemberNumber), warnings);
        }

        public async Task<IReadOnlyList<CoopCapitalEntryDto>> ListEntriesAsync(
            Guid htxTenantId,
            Guid? memberId = null,
            DateTime? asOf = null,
            CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var query = dbContext.CoopCapitalEntries
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.TenantId == htxVo);

            if (memberId is not null && memberId.Value != Guid.Empty)
                query = query.Where(e => e.MemberId == memberId.Value);
            if (asOf is not null)
                query = query.Where(e => e.EffectiveAt <= asOf.Value);

            var entries = await query
                .OrderByDescending(e => e.EffectiveAt)
                .ThenByDescending(e => e.CreatedAt)
                .ToListAsync(ct);

            var memberNumbers = await LoadMemberNumbersAsync(htxVo, entries.Select(e => e.MemberId), ct);
            return entries.Select(e => ToDto(e, memberNumbers.GetValueOrDefault(e.MemberId))).ToList();
        }

        public async Task<decimal> GetCapitalAtAsync(Guid memberId, DateTime atDate, CancellationToken ct = default)
        {
            // Client-side sum: SQLite (test infra) không hỗ trợ SUM(decimal); sổ vốn per-member
            // bounded nhỏ nên aggregate client-side chấp nhận được.
            var amounts = await dbContext.CoopCapitalEntries
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.MemberId == memberId && e.EffectiveAt <= atDate)
                .Select(e => e.Amount)
                .ToListAsync(ct);
            return amounts.Sum();
        }

        public async Task<IReadOnlyList<MemberCapitalSummaryDto>> SummarizeAsync(
            Guid htxTenantId,
            DateTime? asOf = null,
            CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var cutoff = asOf ?? DateTime.UtcNow;

            // Fetch + group client-side (SQLite SUM(decimal) limitation — xem GetCapitalAtAsync).
            var rows = await dbContext.CoopCapitalEntries
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.TenantId == htxVo && e.EffectiveAt <= cutoff)
                .Select(e => new { e.MemberId, e.Amount })
                .ToListAsync(ct);

            var grouped = rows
                .GroupBy(r => r.MemberId)
                .Select(g => new { MemberId = g.Key, Total = g.Sum(r => r.Amount), Count = g.Count() })
                .ToList();

            var memberNumbers = await LoadMemberNumbersAsync(htxVo, grouped.Select(g => g.MemberId), ct);
            return grouped
                .Select(g => new MemberCapitalSummaryDto(
                    g.MemberId, memberNumbers.GetValueOrDefault(g.MemberId), g.Total, g.Count))
                .OrderByDescending(s => s.TotalAmount)
                .ToList();
        }

        private async Task<Dictionary<Guid, string>> LoadMemberNumbersAsync(
            TenantId htxVo, IEnumerable<Guid> memberIds, CancellationToken ct)
        {
            var ids = memberIds.Distinct().ToList();
            if (ids.Count == 0) return new();
            return await dbContext.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.TenantId == htxVo && ids.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.MemberNumber, ct);
        }

        private static CoopCapitalEntryDto ToDto(CoopCapitalEntry e, string? memberNumber) => new(
            e.Id, e.MemberId, memberNumber, e.Kind.ToString(), e.Amount, e.AssetType.ToString(),
            e.EffectiveAt, e.CertificateRef, e.Note, e.RecordedByUserId, e.CreatedAt);
    }
}
