using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    public sealed record FundEntryDto(
        Guid Id, string Period, string Source, decimal Amount,
        string? Basis, string? DocumentRef, DateTime CreatedAt);

    /// <summary>Tổng theo NGUỒN hình thành (Đ87.1) — chỉ inflow, Usage là outflow riêng.</summary>
    public sealed record FundSourceTotalDto(string Source, decimal Total);

    public sealed record FundReportDto(
        Guid HtxTenantId, string? Period,
        decimal OpeningBalance, decimal ClosingBalance,
        string? DissolutionDisposition, bool PublishFinancials,
        IReadOnlyList<FundSourceTotalDto> BySource,
        IReadOnlyList<FundEntryDto> Entries);

    public interface IHtxFundService
    {
        /// <summary>Ghi 1 entry quỹ — idempotent per (Fund, Period, Source, Amount, DocumentRef).</summary>
        Task<FundEntryDto> RecordEntryAsync(Guid htxTenantId, string period,
            FundEntrySource source, decimal amount, string? basis, string? documentRef,
            Guid recordedByUserId, CancellationToken ct = default);

        /// <summary>Báo cáo quỹ — BySource chỉ inflow theo nguồn (Đ87.1); period null = từ đầu.</summary>
        Task<FundReportDto> GetReportAsync(Guid htxTenantId, string? period, CancellationToken ct = default);

        Task SetDissolutionDispositionAsync(Guid htxTenantId, string disposition,
            Guid userId, CancellationToken ct = default);

        /// <summary>UC-GOV-03: cờ công khai BCTC cho thành viên (member statement CE-2.3 đọc).</summary>
        Task<bool> GetPublishFinancialsAsync(Guid htxTenantId, CancellationToken ct = default);
        Task SetPublishFinancialsAsync(Guid htxTenantId, bool publish, CancellationToken ct = default);
    }

    /// <summary>
    /// Cooperative Economic Engine CE-2.2 (2026-12-21): Quỹ chung HTX (Đ84/Đ87/Đ101).
    /// Fund = ledger append-only, TÁCH BIỆT platform wallet — tiền chạy ngoài (bank/cash).
    /// Get-or-create singleton per HTX; entries manual (Q3 — CE-3 sẽ generate từ resolution).
    /// </summary>
    public class HtxFundService : IHtxFundService
    {
        private readonly VanAnDbContext dbContext;
        private readonly ILogger<HtxFundService> logger;

        public HtxFundService(VanAnDbContext dbContext, ILogger<HtxFundService> logger)
        {
            this.dbContext = dbContext;
            this.logger = logger;
        }

        public async Task<FundEntryDto> RecordEntryAsync(Guid htxTenantId, string period,
            FundEntrySource source, decimal amount, string? basis, string? documentRef,
            Guid recordedByUserId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var isHtx = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(p => p.TenantId == htxVo, ct);
            if (!isHtx)
                throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");

            var fund = await GetOrCreateFundAsync(htxVo, ct);
            var docRef = string.IsNullOrWhiteSpace(documentRef) ? null : documentRef.Trim();

            // Idempotent: cùng (fund, period, source, amount, docRef) → trả entry cũ
            var existing = await dbContext.FundEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.FundId == fund.Id && e.Period == period.Trim()
                    && e.Source == source && e.Amount == amount && e.DocumentRef == docRef)
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
                return ToDto(existing);

            var entry = fund.AddEntry(period, source, amount, basis, docRef, recordedByUserId);
            dbContext.FundEntries.Add(entry);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "FundEntry {Source} {Amount} recorded for HTX {HtxId} period {Period} by {UserId}",
                source, amount, htxTenantId, period, recordedByUserId);
            return ToDto(entry);
        }

        public async Task<FundReportDto> GetReportAsync(
            Guid htxTenantId, string? period, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var fund = await dbContext.HtxCommonFunds
                .IgnoreQueryFilters().AsNoTracking()
                .Where(f => f.TenantId == htxVo)
                .FirstOrDefaultAsync(ct);
            var profile = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == htxVo)
                .Select(p => new { p.PublishFinancialsToMembers })
                .FirstOrDefaultAsync(ct);

            var entries = fund is null ? new List<FundEntry>()
                : await dbContext.FundEntries
                    .IgnoreQueryFilters().AsNoTracking()
                    .Where(e => e.FundId == fund.Id)
                    .OrderBy(e => e.CreatedAt)
                    .ToListAsync(ct);

            var p = string.IsNullOrWhiteSpace(period) ? null : period.Trim();
            var periodEntries = p is null ? entries : entries.Where(e => e.Period == p).ToList();
            decimal opening = p is null ? 0m
                : entries.Where(e => string.CompareOrdinal(e.Period, p) < 0).Sum(e => e.Amount);
            decimal closing = entries.Sum(e => e.Amount);

            // Đ87.1: tổng theo NGUỒN hình thành — chỉ inflow; Usage (outflow) không phải nguồn.
            var bySource = periodEntries
                .Where(e => e.Source != FundEntrySource.Usage)
                .GroupBy(e => e.Source)
                .Select(g => new FundSourceTotalDto(g.Key.ToString(), g.Sum(e => e.Amount)))
                .OrderBy(s => s.Source)
                .ToList();

            return new FundReportDto(htxTenantId, p, opening, closing,
                fund?.DissolutionDisposition, profile?.PublishFinancialsToMembers ?? false,
                bySource, periodEntries.Select(ToDto).ToList());
        }

        public async Task SetDissolutionDispositionAsync(Guid htxTenantId, string disposition,
            Guid userId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var fund = await GetOrCreateFundAsync(htxVo, ct);
            fund.SetDissolutionDisposition(disposition);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Fund dissolution disposition set for HTX {HtxId} by {UserId}",
                htxTenantId, userId);
        }

        public async Task<bool> GetPublishFinancialsAsync(Guid htxTenantId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var profile = await dbContext.HtxProfiles
                .IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == htxVo)
                .Select(p => p.PublishFinancialsToMembers)
                .FirstOrDefaultAsync(ct);
            return profile;
        }

        public async Task SetPublishFinancialsAsync(Guid htxTenantId, bool publish, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var profile = await dbContext.HtxProfiles
                .IgnoreQueryFilters()
                .Where(p => p.TenantId == htxVo)
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX (no HtxProfile).");
            profile.SetPublishFinancials(publish);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("PublishFinancialsToMembers={Publish} for HTX {HtxId}",
                publish, htxTenantId);
        }

        private async Task<HtxCommonFund> GetOrCreateFundAsync(TenantId htxVo, CancellationToken ct)
        {
            var fund = await dbContext.HtxCommonFunds
                .IgnoreQueryFilters()
                .Where(f => f.TenantId == htxVo)
                .FirstOrDefaultAsync(ct);
            if (fund is not null)
                return fund;
            fund = HtxCommonFund.Create(htxVo);
            dbContext.HtxCommonFunds.Add(fund);
            return fund; // SaveChanges gọi cùng entry bên dưới — 1 transaction
        }

        private static FundEntryDto ToDto(FundEntry e) => new(
            e.Id, e.Period, e.Source.ToString(), e.Amount,
            e.Basis, e.DocumentRef, e.CreatedAt);
    }
}
