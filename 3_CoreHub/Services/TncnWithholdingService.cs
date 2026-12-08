using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Aggregates.WalletAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// A1 TNCN WITHHOLDING (task_p1_tncn_withholding — TT 111/2013 sửa TT 92/2015):
    /// chi trả cá nhân ≥ threshold → khấu trừ rate% tại nguồn.
    /// Config per-tenant qua SystemSetting (default OFF — tenant hiện hữu không bị ảnh hưởng).
    /// Khoản khấu trừ là liability record riêng (TncnWithholding, append-only) — KHÔNG
    /// phải WalletTransaction của owner: ví trừ gross, owner nhận net, withheld là nghĩa vụ
    /// của bên chi trả với ngân sách nhà nước.
    /// </summary>
    public interface ITncnWithholdingService
    {
        /// <summary>Tính khấu trừ (pure — không persist). tenantId = tenant của bên chi trả
        /// (config theo tenant đó); null → tenant hiện tại của provider.</summary>
        Task<WithholdingComputation> ComputeAsync(Guid payeeCustomerId, decimal grossAmount, Guid? tenantId = null, CancellationToken ct = default);

        /// <summary>
        /// Ghi entry khấu trừ khi payout (idempotent per WithdrawalRequestId — gọi trong
        /// cùng tx với MarkWithdrawalPaidAsync). Trả null khi không cần khấu trừ.
        /// </summary>
        Task<TncnWithholding?> RecordForPayoutAsync(WithdrawalRequest request, CancellationToken ct = default);

        /// <summary>Report kỳ cho kê khai — filter tenant (explicit, platform admin chọn) + payee.</summary>
        Task<TncnWithholdingReport> GetReportAsync(Guid tenantId, DateTime from, DateTime to, Guid? payeeId = null, CancellationToken ct = default);

        Task<TncnWithholdingConfig> GetConfigAsync(Guid tenantId, CancellationToken ct = default);
        Task SaveConfigAsync(Guid tenantId, TncnWithholdingConfig config, CancellationToken ct = default);
    }

    public sealed record TncnWithholdingConfig(bool Enabled, decimal Rate, decimal Threshold);

    public sealed record WithholdingComputation(decimal Withheld, decimal Net, string Reason);

    public sealed class TncnWithholdingReport
    {
        public List<TncnWithholdingItem> Items { get; init; } = new();
        public decimal TotalGross { get; init; }
        public decimal TotalWithheld { get; init; }
        public decimal TotalNet { get; init; }
    }

    public sealed class TncnWithholdingItem
    {
        public Guid Id { get; init; }
        public Guid WithdrawalRequestId { get; init; }
        public Guid PayeeCustomerId { get; init; }
        public string? PayeeName { get; init; }
        public decimal GrossAmount { get; init; }
        public decimal WithheldAmount { get; init; }
        public decimal NetAmount { get; init; }
        public decimal Rate { get; init; }
        public DateTime CreatedAt { get; init; }
    }

    public class TncnWithholdingService(
        VanAnDbContext dbContext,
        ITenantProvider tenantProvider,
        ILogger<TncnWithholdingService> logger) : ITncnWithholdingService
    {
        private const string KeyEnabled = "TncnWithholding.Enabled";
        private const string KeyRate = "TncnWithholding.Rate";
        private const string KeyThreshold = "TncnWithholding.Threshold";

        private static readonly TncnWithholdingConfig DefaultConfig = new(false, 0.10m, 2_000_000m);

        public async Task<TncnWithholdingConfig> GetConfigAsync(Guid tenantId, CancellationToken ct = default)
        {
            var keys = new[] { KeyEnabled, KeyRate, KeyThreshold };
            var rows = await dbContext.SystemSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => keys.Contains(s.Key) && s.TenantId == new TenantId(tenantId))
                .ToListAsync(ct);

            var dict = rows.ToDictionary(s => s.Key, s => s.Value);
            return new TncnWithholdingConfig(
                Enabled: dict.TryGetValue(KeyEnabled, out var e) && e == "true",
                Rate: dict.TryGetValue(KeyRate, out var r) && decimal.TryParse(r, out var rv) ? rv : DefaultConfig.Rate,
                Threshold: dict.TryGetValue(KeyThreshold, out var t) && decimal.TryParse(t, out var tv) ? tv : DefaultConfig.Threshold);
        }

        public async Task SaveConfigAsync(Guid tenantId, TncnWithholdingConfig config, CancellationToken ct = default)
        {
            if (config.Rate <= 0 || config.Rate > 1)
                throw new ArgumentOutOfRangeException(nameof(config), "Rate must be in (0, 1]");
            if (config.Threshold < 0)
                throw new ArgumentOutOfRangeException(nameof(config), "Threshold cannot be negative");

            var keys = new[] { KeyEnabled, KeyRate, KeyThreshold };
            var rows = await dbContext.SystemSettings
                .IgnoreQueryFilters()
                .Where(s => keys.Contains(s.Key) && s.TenantId == new TenantId(tenantId))
                .ToListAsync(ct);
            var dict = rows.ToDictionary(s => s.Key, s => s);

            void Upsert(string key, string value)
            {
                if (dict.TryGetValue(key, out var row)) row.Update(value);
                else dbContext.SystemSettings.Add(new SystemSetting(new TenantId(tenantId), key, value));
            }

            Upsert(KeyEnabled, config.Enabled ? "true" : "false");
            Upsert(KeyRate, config.Rate.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Upsert(KeyThreshold, config.Threshold.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await dbContext.SaveChangesAsync(ct);
        }

        public async Task<WithholdingComputation> ComputeAsync(Guid payeeCustomerId, decimal grossAmount, Guid? tenantId = null, CancellationToken ct = default)
        {
            var config = await GetConfigAsync(tenantId ?? tenantProvider.TenantId, ct);
            if (!config.Enabled)
                return new WithholdingComputation(0m, grossAmount, "Disabled");

            if (grossAmount < config.Threshold)
                return new WithholdingComputation(0m, grossAmount, "BelowThreshold");

            // Payee có MST → HKD/pháp nhân tự kê khai (TT 111/2013)
            var hasTaxCode = await dbContext.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.Id == payeeCustomerId)
                .Select(c => c.TaxCode != null)
                .FirstOrDefaultAsync(ct);
            if (hasTaxCode)
                return new WithholdingComputation(0m, grossAmount, "BusinessEntity");

            var withheld = Math.Round(grossAmount * config.Rate, 0, MidpointRounding.AwayFromZero);
            return new WithholdingComputation(withheld, grossAmount - withheld, "Withheld");
        }

        public async Task<TncnWithholding?> RecordForPayoutAsync(WithdrawalRequest request, CancellationToken ct = default)
        {
            // Idempotent per request — pay-status guard bảo đảm chỉ gọi 1 lần,
            // nhưng service tự phòng thủ (safe under retry/re-run).
            var existing = await dbContext.TncnWithholdings
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(w => w.WithdrawalRequestId == request.Id, ct);
            if (existing is not null)
            {
                logger.LogInformation("TNCN entry already exists for request {RequestId} — idempotent skip", request.Id);
                return existing;
            }

            var config = await GetConfigAsync(request.TenantId.Value, ct);
            var computation = await ComputeAsync(request.OwnerId, request.Amount, request.TenantId.Value, ct);
            if (computation.Withheld <= 0)
            {
                logger.LogInformation("No TNCN withholding for request {RequestId} — reason={Reason}",
                    request.Id, computation.Reason);
                return null;
            }

            var entry = new TncnWithholding(
                request.TenantId, request.Id, request.OwnerId,
                request.Amount, computation.Withheld, computation.Net, config.Rate);
            dbContext.TncnWithholdings.Add(entry);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "TNCN withheld: Request={RequestId} Payee={PayeeId} Gross={Gross} Withheld={Withheld} Net={Net} Rate={Rate}",
                request.Id, request.OwnerId, request.Amount, computation.Withheld, computation.Net, entry.Rate);
            return entry;
        }

        public async Task<TncnWithholdingReport> GetReportAsync(Guid tenantId, DateTime from, DateTime to,
            Guid? payeeId = null, CancellationToken ct = default)
        {
            var query = dbContext.TncnWithholdings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == new TenantId(tenantId) && w.CreatedAt >= from && w.CreatedAt < to);
            if (payeeId is not null)
                query = query.Where(w => w.PayeeCustomerId == payeeId.Value);

            var rows = await query.OrderByDescending(w => w.CreatedAt).ToListAsync(ct);

            // Payee names — best-effort join (client-side; sổ nhỏ bounded)
            var payeeIds = rows.Select(r => r.PayeeCustomerId).Distinct().ToList();
            var names = await dbContext.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => payeeIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.FullName, ct);

            var items = rows.Select(r => new TncnWithholdingItem
            {
                Id = r.Id,
                WithdrawalRequestId = r.WithdrawalRequestId,
                PayeeCustomerId = r.PayeeCustomerId,
                PayeeName = names.GetValueOrDefault(r.PayeeCustomerId),
                GrossAmount = r.GrossAmount,
                WithheldAmount = r.WithheldAmount,
                NetAmount = r.NetAmount,
                Rate = r.Rate,
                CreatedAt = r.CreatedAt
            }).ToList();

            return new TncnWithholdingReport
            {
                Items = items,
                TotalGross = items.Sum(i => i.GrossAmount),
                TotalWithheld = items.Sum(i => i.WithheldAmount),
                TotalNet = items.Sum(i => i.NetAmount)
            };
        }
    }
}
