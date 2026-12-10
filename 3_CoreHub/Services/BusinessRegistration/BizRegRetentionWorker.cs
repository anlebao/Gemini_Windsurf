using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.BusinessRegistration
{
    /// <summary>
    /// BR-6 [G4] retention: case Completed +90d → xóa CaseDocument rows + R2 keys
    /// (ảnh giấy tờ/CCCD — PII minimization); GIỮ CccdNumber trong member (cần
    /// cho amendment sau). DRY-RUN MẶC ĐỊNH — chỉ log; destructive khi
    /// SystemSetting BizReg.Retention.Enabled = "true" (confirm trước khi bật).
    /// </summary>
    public sealed class BizRegRetentionWorker(
        IServiceProvider services,
        ILogger<BizRegRetentionWorker> logger) : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
        private const int RetentionDays = 90;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RunOnceAsync(services, logger, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex)
                { logger.LogError(ex, "BizRegRetentionWorker: cycle lỗi — retry sau 24h."); }
                await Task.Delay(Interval, stoppingToken);
            }
        }

        /// <summary>Một vòng retention — internal để test gọi trực tiếp.</summary>
        internal static async Task<int> RunOnceAsync(IServiceProvider sp,
            ILogger logger, CancellationToken ct)
        {
            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>();
            var r2 = scope.ServiceProvider.GetService<IR2StorageService>();

            var enabled = (await db.SystemSettings.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == "BizReg.Retention.Enabled", ct))?.Value == "true";

            var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
            var docs = await db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
                .Where(d => !d.IsDeleted && d.CreatedAt < cutoff)
                .Join(db.BusinessRegistrationCases.IgnoreQueryFilters()
                        .Where(c => c.Status == VanAn.Shared.Domain.Aggregates
                            .BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus.Completed
                            && !c.IsDeleted),
                    d => d.CaseId, c => c.Id, (d, c) => d)
                .ToListAsync(ct);

            if (docs.Count == 0) return 0;
            logger.LogInformation(
                "BizReg retention [{Mode}]: {Count} CaseDocument thuộc case Completed +{Days}d.",
                enabled ? "DESTRUCTIVE" : "DRY-RUN", docs.Count, RetentionDays);

            if (!enabled) return 0; // dry-run — chỉ log, không xóa

            foreach (var d in docs)
            {
                try
                {
                    if (r2 != null)
                        await r2.DeleteObjectsAsync(new[] { d.R2Key }, ct);
                    d.SoftDelete();
                }
                catch (Exception ex)
                { logger.LogWarning(ex, "Retention: xóa doc {DocId} lỗi — bỏ qua.", d.Id); }
            }
            await db.SaveChangesAsync(ct);
            return docs.Count;
        }
    }
}
