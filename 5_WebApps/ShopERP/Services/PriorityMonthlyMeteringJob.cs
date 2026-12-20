using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// PR3A (task_pr3a §4.2 + §6 T10/T11): monthly ingest cho tenant SaaS billing.
    /// Chạy ngày 1 hàng tháng 00:30 UTC (sau monthly jobs khác, tránh rush 00:00):
    ///   - `priority.membership` — 1 module-month / tenant đang bật Priority_Enabled,
    ///     key `priority:membership:{tenantId}:{yyyy-MM}` (dedupe monthly, replay safe).
    ///   - `priority.platform` — phí nền tảng B2B tính từ check-in volume THÁNG TRƯỚC,
    ///     key `priority:platform:{tenantId}:{yyyy-MM}`; tenant 0 usage → skip (T11).
    /// Ingest qua <see cref="IPriorityUsageMeteringService"/> — fail-open tuyệt đối:
    /// metering down → job log warning, nghiệp vụ không ảnh hưởng.
    /// Toggle: BackgroundServices:EnablePriorityMonthlyMeteringJob (KnownServices, ON)
    /// + Metering:PriorityEnabled=false → no-op (rollback card §8).
    /// </summary>
    public class PriorityMonthlyMeteringJob : BackgroundService
    {
        public const string ServiceName = "PriorityMonthlyMeteringJob";

        private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(10);

        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<PriorityMonthlyMeteringJob> _logger;
        private readonly IBackgroundServiceToggleService _toggleService;

        public PriorityMonthlyMeteringJob(
            IServiceProvider serviceProvider,
            ILogger<PriorityMonthlyMeteringJob> logger,
            IBackgroundServiceToggleService toggleService)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            _toggleService = toggleService;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("PriorityMonthlyMeteringJob started — day-1 monthly sweep (00:30 UTC)");
            try { await Task.Delay(InitialDelay, stoppingToken); }
            catch (OperationCanceledException) { return; }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (await _toggleService.IsEnabledAsync(ServiceName, stoppingToken))
                        await RunMonthlySweepAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "PriorityMonthlyMeteringJob sweep failed");
                }

                // Ngủ tới ngày 1 tháng sau 00:30 UTC.
                var nowUtc = DateTime.UtcNow;
                var nextRun = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 30, 0, DateTimeKind.Utc);
                if (nextRun <= nowUtc) nextRun = nextRun.AddMonths(1);
                try { await Task.Delay(nextRun - nowUtc, stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }

        /// <summary>Sweep logic — public-for-test: billing month = tháng hiện tại, platform = tháng trước.</summary>
        internal async Task RunMonthlySweepAsync(CancellationToken ct)
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
            var metering = scope.ServiceProvider.GetService<IPriorityUsageMeteringService>();
            if (metering is null)
            {
                _logger.LogWarning("PriorityMonthlyMeteringJob: IPriorityUsageMeteringService not registered — skip");
                return;
            }

            var now = DateTime.UtcNow;
            var billingMonthKey = $"{now.Year:D4}-{now.Month:D2}";
            var prevMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
            var prevMonthKey = $"{prevMonth.Year:D4}-{prevMonth.Month:D2}";
            var prevEnd = prevMonth.AddMonths(1);

            // Tenants đang bật Priority (tenant-scoped rows — IgnoreQueryFilters để quét toàn instance).
            var enabledTenantIds = await db.ShopFeatureSettings
                .IgnoreQueryFilters()
                .Where(s => s.Priority_Enabled == true && !s.IsDeleted)
                .Select(s => s.TenantId.Value)
                .Distinct()
                .ToListAsync(ct);

            // Check-in volume tháng trước group theo tenant.
            var volumeByTenant = await db.PriorityVisitSessions
                .IgnoreQueryFilters()
                .Where(s => s.CheckedInAt >= prevMonth && s.CheckedInAt < prevEnd && !s.IsDeleted)
                .GroupBy(s => s.TenantId)
                .Select(g => new { TenantId = g.Key, Count = g.Count() })
                .ToListAsync(ct);

            int membership = 0, platform = 0;
            foreach (var tenantId in enabledTenantIds)
            {
                ct.ThrowIfCancellationRequested();
                var tid = new TenantId(tenantId);
                await metering.RecordMembershipMonthAsync(tid, billingMonthKey, ct);
                membership++;

                var count = volumeByTenant.FirstOrDefault(v => v.TenantId == tid)?.Count ?? 0;
                if (count > 0)
                {
                    await metering.RecordPlatformVolumeAsync(tid, count, prevMonthKey, ct);
                    platform++;
                }
            }

            _logger.LogInformation(
                $"PriorityMonthlyMeteringJob: membership ingested={membership} platform ingested={platform} (tenants={enabledTenantIds.Count}, billing={billingMonthKey}, platformMonth={prevMonthKey})");
        }
    }
}
