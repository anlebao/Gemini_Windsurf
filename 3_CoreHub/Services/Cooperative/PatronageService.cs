using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>Dòng báo cáo patronage per member — COMPUTED ONLY, không entity (spec §2.2).</summary>
    public sealed record PatronageRowDto(
        Guid MemberId, string MemberNumber,
        decimal UsageAmount, decimal UsageShare,
        decimal LaborAmount, decimal LaborShare,
        decimal WeightedShare, decimal? EstimatedAmount);

    public sealed record PatronageReportDto(
        Guid HtxTenantId, DateTime From, DateTime To, DateTime ComputedAt,
        decimal UsageWeight, decimal LaborWeight,
        decimal TotalUsage, decimal TotalLabor,
        bool IsEstimate, string? ResolutionRef,
        IReadOnlyList<PatronageRowDto> Rows);

    public interface IPatronageService
    {
        /// <summary>
        /// Tính patronage share live per member — Đ86.3a pool CHỈ OfficialMember.
        /// Usage = Σ INTERNAL classification (CE-2.1) · Labor = Σ GrossCommissionAmount Earned/Paid.
        /// </summary>
        Task<PatronageReportDto> ComputeAsync(
            Guid htxTenantId, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default);
    }

    /// <summary>
    /// Cooperative Economic Engine CE-2.2 (2026-12-21): Patronage compute service.
    /// COMPUTED LIVE — không persist; `ComputedAt` stamp trong report (spec Q1).
    /// Patronage pool CHỈ OfficialMember (Đ86.3a); LinkedCapital → capital pool CE-3;
    /// member không đóng góp (usage=labor=0) không xuất hiện. WeightedShare = w*Usage + (1-w)*Labor,
    /// weights từ HtxDistributionConfig (default 70/30). EstimatedAmount chỉ khi có Approved
    /// resolution hiệu lực trong kỳ — "minh họa, chưa quyết toán".
    /// </summary>
    public class PatronageService : IPatronageService
    {
        private readonly VanAnDbContext dbContext;
        private readonly IDistributionResolutionService resolutionService;
        private readonly ILogger<PatronageService> logger;

        public PatronageService(VanAnDbContext dbContext,
            IDistributionResolutionService resolutionService,
            ILogger<PatronageService> logger)
        {
            this.dbContext = dbContext;
            this.resolutionService = resolutionService;
            this.logger = logger;
        }

        public async Task<PatronageReportDto> ComputeAsync(
            Guid htxTenantId, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);

            // Official members — patronage pool (Đ86.3a). Lọc Type đủ: usage đã enforce
            // official-at-T qua classifier; labor map qua MemberCustomerId.
            var officials = await dbContext.Members
                .IgnoreQueryFilters().AsNoTracking()
                .Where(m => m.TenantId == htxVo && m.MembershipType == MembershipType.OfficialMember)
                .Select(m => new { m.Id, m.MemberNumber, m.MemberCustomerId })
                .ToListAsync(ct);
            var byId = officials.ToDictionary(m => m.Id);
            var byCustomer = officials
                .Where(m => m.MemberCustomerId.HasValue)
                .GroupBy(m => m.MemberCustomerId!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            // Usage: Σ INTERNAL classification (latest) trên order trong kỳ của tenant HTX
            var usageRows = await (
                from c in dbContext.TransactionClassifications.IgnoreQueryFilters().AsNoTracking()
                join o in dbContext.Orders.IgnoreQueryFilters().AsNoTracking()
                    on c.SourceId equals o.Id
                where c.TenantId == htxVo && c.IsLatest
                    && c.Label == TransactionLabel.Internal
                    && o.OrderDate >= periodFrom && o.OrderDate < periodTo
                select new { c.BuyerMemberId, c.BuyerCustomerId, c.Amount, c.InternalAmount })
                .ToListAsync(ct);

            var usageByMember = new Dictionary<Guid, decimal>();
            foreach (var r in usageRows)
            {
                var memberId = r.BuyerMemberId
                    ?? (r.BuyerCustomerId.HasValue && byCustomer.TryGetValue(r.BuyerCustomerId.Value, out var m)
                        ? m.Id : (Guid?)null);
                if (memberId is null || !byId.ContainsKey(memberId.Value))
                    continue; // linked/unknown → không vào pool (Đ86.3a)
                var amt = r.InternalAmount > 0 ? r.InternalAmount : r.Amount;
                usageByMember[memberId.Value] = usageByMember.GetValueOrDefault(memberId.Value) + amt;
            }

            // Labor: Σ GrossCommissionAmount Earned/Paid trong kỳ (Đ4.10 — thù lao/tiền công)
            var laborRows = await dbContext.CommissionLedgerEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == htxVo
                    && (e.State == CommissionLedgerState.Earned || e.State == CommissionLedgerState.Paid)
                    && e.FinalizedAt >= periodFrom && e.FinalizedAt < periodTo)
                .Select(e => new { e.SalesmanId, e.GrossCommissionAmount })
                .ToListAsync(ct);

            var laborByMember = new Dictionary<Guid, decimal>();
            foreach (var r in laborRows)
            {
                if (!byCustomer.TryGetValue(r.SalesmanId, out var m))
                    continue; // CTV không phải official member → ngoài pool
                laborByMember[m.Id] = laborByMember.GetValueOrDefault(m.Id) + r.GrossCommissionAmount;
            }

            // Config weights tại cuối kỳ
            var config = await resolutionService.GetConfigAsync(htxTenantId, periodTo, ct);

            // Resolution approved trong kỳ → minh họa quyền lợi (Q2: chỉ hiển thị tiền khi có NQ)
            var resolution = await dbContext.DistributionResolutions
                .IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.TenantId == htxVo
                    && r.Status == DistributionResolutionStatus.Approved
                    && r.EffectiveDate >= periodFrom && r.EffectiveDate <= periodTo)
                .OrderByDescending(r => r.ApprovedAt)
                .FirstOrDefaultAsync(ct);
            decimal? patronagePool = resolution is null ? null
                : resolution.TotalDistributable
                    * (1m - resolution.FundAllocationPct - resolution.OtherFundPct)
                    * resolution.PatronagePoolPct;

            // Rows: chỉ member có đóng góp (usage>0 || labor>0)
            var memberIds = usageByMember.Keys.Union(laborByMember.Keys).ToList();
            decimal totalUsage = memberIds.Sum(id => usageByMember.GetValueOrDefault(id));
            decimal totalLabor = memberIds.Sum(id => laborByMember.GetValueOrDefault(id));

            var rows = memberIds
                .Select(id =>
                {
                    var usage = usageByMember.GetValueOrDefault(id);
                    var labor = laborByMember.GetValueOrDefault(id);
                    var usageShare = totalUsage > 0 ? usage / totalUsage : 0m;
                    var laborShare = totalLabor > 0 ? labor / totalLabor : 0m;
                    var weighted = config.UsageWeight * usageShare + config.LaborWeight * laborShare;
                    var est = patronagePool.HasValue ? weighted * patronagePool.Value : (decimal?)null;
                    return new PatronageRowDto(id, byId[id].MemberNumber,
                        usage, usageShare, labor, laborShare, weighted, est);
                })
                .OrderByDescending(r => r.WeightedShare)
                .ToList();

            var report = new PatronageReportDto(
                htxTenantId, periodFrom, periodTo, DateTime.UtcNow,
                config.UsageWeight, config.LaborWeight,
                totalUsage, totalLabor,
                IsEstimate: patronagePool.HasValue,
                ResolutionRef: resolution?.ResolutionRef,
                rows);
            logger.LogInformation(
                "Patronage computed HTX {HtxId} period {From}-{To}: {Rows} rows, usage {U}, labor {L}",
                htxTenantId, periodFrom, periodTo, rows.Count, totalUsage, totalLabor);
            return report;
        }
    }
}
