using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C §7: DataAccessAudit retention purge. DRY-RUN BY DEFAULT — the destructive path
/// only runs when SystemSetting <see cref="EnabledKey"/> = "true" (platform scope).
/// Retention window comes from SystemSetting <see cref="RetentionDaysKey"/> (default
/// <see cref="DefaultRetentionDays"/>). PrivacyRequest rows are legal evidence and are
/// NEVER touched by this worker.
/// Pattern: IdentityDocsRetentionWorker / BizRegRetentionWorker (precedent 2026-12).
/// </summary>
public sealed class PrivacyDataRetentionWorker(
    IServiceProvider services,
    ILogger<PrivacyDataRetentionWorker> logger) : BackgroundService
{
    /// <summary>Kill-switch: destructive purge only when "true". Missing/false = dry-run.</summary>
    public const string EnabledKey = "PrivacyRetentionWorker_Enabled";

    /// <summary>Retention window in days for DataAccessAudit rows.</summary>
    public const string RetentionDaysKey = "PrivacyAuditRetentionDays";

    /// <summary>PDPD-aligned default: 2 years.</summary>
    public const int DefaultRetentionDays = 730;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(services, logger, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            { logger.LogError(ex, "PrivacyDataRetentionWorker: cycle failed — retry in 24h."); }
            await Task.Delay(Interval, stoppingToken);
        }
    }

    /// <summary>
    /// One purge cycle — internal so tests call it directly. Returns rows deleted (0 in dry-run).
    /// </summary>
    internal static async Task<int> RunOnceAsync(IServiceProvider serviceProvider, ILogger logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(logger);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();

        // PLATFORM-LEVEL: worker settings live under the platform tenant.
        var enabled = await IsEnabledAsync(db, ct);
        var retentionDays = await ReadIntSettingAsync(db, RetentionDaysKey, DefaultRetentionDays, ct);
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);

        // PLATFORM-LEVEL: purge spans every audit row (platform-scoped table) past the window.
        var expired = await db.DataAccessAudits
            .IgnoreQueryFilters()
            .Where(a => a.AccessedAt < cutoff)
            .ToListAsync(ct);

        if (expired.Count == 0)
            return 0;

        if (!enabled)
        {
            logger.LogInformation(
                "PrivacyDataRetentionWorker DRY-RUN: {Count} DataAccessAudit rows older than {Days}d (cutoff {Cutoff:u}) would be purged. Set {Key}=true to enable.",
                expired.Count, retentionDays, cutoff, EnabledKey);
            return 0;
        }

        db.DataAccessAudits.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "PrivacyDataRetentionWorker purged {Count} DataAccessAudit rows older than {Days}d (cutoff {Cutoff:u}).",
            expired.Count, retentionDays, cutoff);
        return expired.Count;
    }

    private static async Task<bool> IsEnabledAsync(IVanAnDbContext db, CancellationToken ct)
    {
        var row = await db.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == EnabledKey, ct);
        return string.Equals(row?.Value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<int> ReadIntSettingAsync(IVanAnDbContext db, string key, int defaultValue, CancellationToken ct)
    {
        var row = await db.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct);
        return int.TryParse(row?.Value?.Trim(), out var parsed) && parsed > 0 ? parsed : defaultValue;
    }
}
