using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;

namespace VanAn.CoreHub.Services;

/// <summary>
/// LIVESTREAM W4 (SRS FR-C8 — watchdog): phiên Live > 3h mà mediamtx chưa gọi
/// unpublish (crash/network loss) → tự End + chốt live.minutes (anti-leak billing).
/// Không watchdog thì seller mất kết nối giữa chừng → session treo Live vĩnh viễn,
/// badge storefront sai + không chốt phí.
/// Chạy 5 phút/lần, scope-per-tick (DbContext scoped). IgnoreQueryFilters vì webhook
/// context không có tenant provider.
/// </summary>
public class LivestreamWatchdogService(
    IServiceScopeFactory scopeFactory,
    ILogger<LivestreamWatchdogService> logger) : BackgroundService
{
    /// <summary>Ngưỡng auto-end — khớp SRS: 3 giờ.</summary>
    public static readonly TimeSpan MaxLiveDuration = TimeSpan.FromHours(3);
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await SweepAsync(stoppingToken);
                await timer.WaitForNextTickAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* graceful shutdown */ }
    }

    internal async Task SweepAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
            var svc = scope.ServiceProvider.GetRequiredService<ILivestreamService>();

            var cutoff = DateTime.UtcNow - MaxLiveDuration;
            var stale = await db.LivestreamSessions.IgnoreQueryFilters()
                .Where(x => x.Status == LivestreamSessionEntity.StatusLive
                            && x.PublishedAt != null
                            && x.PublishedAt < cutoff)
                .ToListAsync(ct);
            if (stale.Count == 0) return;

            foreach (var s in stale)
            {
                s.MarkEnded(DateTime.UtcNow);
                logger.LogWarning("Livestream {Id} auto-ENDED by watchdog (live > {Hours}h, no unpublish)", s.Id, MaxLiveDuration.TotalHours);
            }
            await db.SaveChangesAsync(ct);
            // Accrue qua service (có metering) — path OnUnpublish đi trực tiếp db nên
            // chốt phí gọi riêng từng session.
            foreach (var s in stale)
            {
                try
                {
                    if (svc is LivestreamService impl)
                        await impl.AccrueMinutesAsync(s, ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "watchdog accrual failed session {Id}", s.Id);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "LivestreamWatchdog sweep failed — retry next tick");
        }
    }
}
