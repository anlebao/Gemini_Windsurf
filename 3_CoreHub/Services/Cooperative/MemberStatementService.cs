using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>
    /// Statement của 1 thành viên (UC-POR-02). null UsageAmount/WeightedShare = member
    /// KHÔNG nằm trong pool (linked/non-contributing) — UI ẩn hoàn toàn phần phân phối.
    /// </summary>
    public sealed record MemberStatementDto(
        Guid MemberId, string MemberNumber, string LegalMemberType, string MemberStatus,
        Guid HtxTenantId,
        decimal? CommittedCapital, decimal ContributedCapital, decimal? RemainingCapital,
        decimal? UsageAmount, decimal? LaborAmount, decimal? WeightedShare,
        decimal? EstimatedBenefit,
        bool FinancialsPublished, decimal? FundClosingBalance,
        /// <summary>CE-3.2: Σ NetAmount thực nhận từ các run Paid trong kỳ — null = chưa quyết toán.</summary>
        decimal? SettledAmount,
        /// <summary>CE-3.2: các kỳ run đã Paid (vd "2026-Q4") — "Đã quyết toán".</summary>
        IReadOnlyList<string> SettledPeriods,
        DateTime ComputedAt,
        IReadOnlyList<string> Disclaimers);

    /// <summary>Dòng giao dịch của member với HTX (đơn nội bộ / hoa hồng nhận).</summary>
    public sealed record MemberTransactionDto(
        Guid Id, DateTime Date, string Kind, decimal Amount, string? DocumentRef);

    public interface IMemberStatementService
    {
        /// <summary>IDOR-safe: null nếu member không tồn tại hoặc không thuộc customerId.</summary>
        Task<MemberStatementDto?> GetStatementAsync(
            Guid memberId, Guid customerId, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default);

        /// <summary>Giao dịch nội bộ + hoa hồng của member trong kỳ — IDOR-safe như trên.</summary>
        Task<IReadOnlyList<MemberTransactionDto>> GetTransactionsAsync(
            Guid memberId, Guid customerId, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default);
    }

    /// <summary>
    /// CEE CE-2.3 (2026-12-21): Member statement — derive từ CE-1.1 (vốn) + CE-2.2
    /// (patronage + quỹ). Mọi số liệu "minh họa, chưa quyết toán" cho tới CE-3.
    /// Copy rule: LinkedNonCapital KHÔNG thấy pool phân phối (UC spec §8.1).
    /// GOV-03: phần quỹ chỉ hiển thị khi HtxProfile.PublishFinancialsToMembers = true.
    /// </summary>
    public class MemberStatementService(
        VanAnDbContext dbContext,
        ICoopCapitalLedgerService capitalLedger,
        IPatronageService patronageService,
        IHtxFundService fundService,
        ILogger<MemberStatementService> logger) : IMemberStatementService
    {
        public async Task<MemberStatementDto?> GetStatementAsync(
            Guid memberId, Guid customerId, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default)
        {
            var member = await dbContext.Members
                .IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct);
            if (member is null || member.MemberCustomerId != customerId)
                return null; // IDOR — không lộ member tồn tại

            var htxId = member.TenantId.Value;
            var isOfficial = member.MembershipType == MembershipType.OfficialMember;
            var hasCapitalLedger = member.MembershipType != MembershipType.LinkedNonCapitalMember;
            var disclaimers = new List<string>
            {
                "Số liệu minh họa — chưa quyết toán. Quyền lợi chính thức theo nghị quyết Đại hội thành viên."
            };

            // ── Vốn góp (chỉ member có sổ vốn — D6) ──
            decimal? committed = null, remaining = null;
            decimal contributed = 0m;
            if (hasCapitalLedger)
            {
                committed = member.CapitalContributionAmount;
                contributed = await capitalLedger.GetCapitalAtAsync(memberId, DateTime.UtcNow, ct);
                remaining = committed.HasValue
                    ? Math.Max(0m, committed.Value - contributed) : (decimal?)null;
            }

            // ── Patronage (chỉ OfficialMember — Đ86.3a) ──
            decimal? usage = null, labor = null, weighted = null, estimated = null;
            if (isOfficial)
            {
                var report = await patronageService.ComputeAsync(htxId, periodFrom, periodTo, ct);
                var row = report.Rows.FirstOrDefault(r => r.MemberId == memberId);
                if (row is not null)
                {
                    usage = row.UsageAmount;
                    labor = row.LaborAmount;
                    weighted = row.WeightedShare;
                    estimated = row.EstimatedAmount;
                }
                // member chưa đóng góp → phần pool vẫn hiển thị share 0? Copy rule: non-contributing
                // ẩn phần phân phối → để null (UI ẩn), disclaimers giải thích.
                if (row is null)
                    disclaimers.Add("Bạn chưa có giao dịch/thù lao đóng góp trong kỳ — chưa thuộc pool phân phối.");
            }
            else if (member.MembershipType == MembershipType.LinkedCapitalMember)
            {
                disclaimers.Add("Thành viên liên kết góp vốn nhận quyền lợi theo pool vốn (Đ86.3a) — hiển thị khi quyết toán.");
            }

            // ── Quỹ chung — GOV-03: chỉ khi HTX công khai ──
            var profile = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == member.TenantId)
                .Select(p => new { p.PublishFinancialsToMembers })
                .FirstOrDefaultAsync(ct);
            var published = profile?.PublishFinancialsToMembers ?? false;
            decimal? fundBalance = null;
            if (published)
            {
                var fundReport = await fundService.GetReportAsync(htxId, null, ct);
                fundBalance = fundReport.ClosingBalance;
            }

            // ── CE-3.2: quyết toán thật — run Paid có PaidAt trong kỳ truy vấn ──
            var settled = await (
                from d in dbContext.CoopDistributionDetails.IgnoreQueryFilters().AsNoTracking()
                join r in dbContext.CoopDistributionRuns.IgnoreQueryFilters().AsNoTracking()
                    on d.RunId equals r.Id
                where d.MemberId == memberId
                    && r.Status == CoopDistributionRunStatus.Paid
                    && r.PaidAt >= periodFrom && r.PaidAt < periodTo
                select new { d.NetAmount, r.Period })
                .ToListAsync(ct);
            decimal? settledAmount = settled.Count > 0 ? settled.Sum(s => s.NetAmount) : null;
            var settledPeriods = settled.Select(s => s.Period).Distinct().ToList();
            if (settledAmount is not null)
                disclaimers.Add($"Đã quyết toán {string.Join(", ", settledPeriods)} — số thực nhận sau khấu trừ TNCN.");

            var dto = new MemberStatementDto(
                member.Id, member.MemberNumber, member.MembershipType.ToString(),
                member.Status.ToString(), htxId,
                committed, contributed, remaining,
                usage, labor, weighted, estimated,
                published, fundBalance,
                settledAmount, settledPeriods,
                DateTime.UtcNow, disclaimers);
            logger.LogInformation("MemberStatement computed member {MemberId} HTX {HtxId}",
                memberId, htxId);
            return dto;
        }

        public async Task<IReadOnlyList<MemberTransactionDto>> GetTransactionsAsync(
            Guid memberId, Guid customerId, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default)
        {
            var member = await dbContext.Members
                .IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct);
            if (member is null || member.MemberCustomerId != customerId)
                return Array.Empty<MemberTransactionDto>(); // IDOR
            var htxVo = member.TenantId;

            // Đơn nội bộ (latest classification INTERNAL) của member trong kỳ
            var orders = await (
                from c in dbContext.TransactionClassifications.IgnoreQueryFilters().AsNoTracking()
                join o in dbContext.Orders.IgnoreQueryFilters().AsNoTracking()
                    on c.SourceId equals o.Id
                where c.TenantId == htxVo && c.IsLatest
                    && c.Label == TransactionLabel.Internal
                    && c.BuyerMemberId == memberId
                    && o.OrderDate >= periodFrom && o.OrderDate < periodTo
                select new MemberTransactionDto(o.Id, o.OrderDate, "InternalOrder", c.Amount, c.AgreementRef))
                .ToListAsync(ct);

            // Hoa hồng/thù lao member nhận (Earned/Paid trong kỳ)
            var commissions = await dbContext.CommissionLedgerEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == htxVo
                    && e.SalesmanId == customerId
                    && (e.State == CommissionLedgerState.Earned || e.State == CommissionLedgerState.Paid)
                    && e.FinalizedAt >= periodFrom && e.FinalizedAt < periodTo)
                .Select(e => new MemberTransactionDto(
                    e.Id, e.FinalizedAt!.Value, "Commission", e.GrossCommissionAmount, null))
                .ToListAsync(ct);

            return orders.Concat(commissions)
                .OrderByDescending(t => t.Date)
                .ToList();
        }
    }
}
