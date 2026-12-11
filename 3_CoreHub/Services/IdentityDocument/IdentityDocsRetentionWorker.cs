using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;

namespace VanAn.CoreHub.Services.IdentityDocument
{
    /// <summary>
    /// DV-1 Phase 3 (NĐ 13/2023 — PII nhạy cảm): retention/purge cho Customer
    /// Document Vault. Doc Rejected/Superseded/soft-deleted +30d → xóa object
    /// trên R2 + SoftDelete row (giữ metadata audit: ai upload, flow nào,
    /// review note — file thô không còn).
    ///
    /// DRY-RUN MẶC ĐỊNH — chỉ log; destructive khi SystemSetting
    /// IdentityDocs.Retention.Enabled = "true" (confirm trước khi bật).
    /// Pattern: BizRegRetentionWorker (precedent 2026-12).
    /// </summary>
    public sealed class IdentityDocsRetentionWorker(
        IServiceProvider services,
        ILogger<IdentityDocsRetentionWorker> logger) : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
        private const int RetentionDays = 30;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RunOnceAsync(services, logger, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex)
                { logger.LogError(ex, "IdentityDocsRetentionWorker: cycle lỗi — retry sau 24h."); }
                await Task.Delay(Interval, stoppingToken);
            }
        }

        /// <summary>Một vòng retention — internal để test gọi trực tiếp. Trả về số doc purge (0 khi dry-run).</summary>
        internal static async Task<int> RunOnceAsync(IServiceProvider sp,
            ILogger logger, CancellationToken ct)
        {
            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>();
            var r2 = scope.ServiceProvider.GetService<IR2StorageService>();

            var enabled = (await db.SystemSettings.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == "IdentityDocs.Retention.Enabled", ct))?.Value == "true";

            var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
            var docs = await db.CustomerIdentityDocuments.IgnoreQueryFilters()
                .Where(d => d.UpdatedAt < cutoff
                    && (d.IsDeleted
                        || d.Status == IdentityDocumentStatus.Rejected
                        || d.Status == IdentityDocumentStatus.Superseded))
                .ToListAsync(ct);

            if (docs.Count == 0) return 0;
            logger.LogInformation(
                "IdentityDocs retention [{Mode}]: {Count} vault doc terminal/deleted +{Days}d.",
                enabled ? "DESTRUCTIVE" : "DRY-RUN", docs.Count, RetentionDays);

            if (!enabled) return 0; // dry-run — chỉ log, không xóa

            foreach (var d in docs)
            {
                try
                {
                    if (r2 != null)
                        await r2.DeleteObjectsAsync(new[] { d.R2Key }, ct);
                    if (!d.IsDeleted) d.SoftDelete();
                }
                catch (Exception ex)
                { logger.LogWarning(ex, "Retention: purge vault doc {DocId} lỗi — bỏ qua.", d.Id); }
            }
            await db.SaveChangesAsync(ct);
            return docs.Count;
        }
    }
}
