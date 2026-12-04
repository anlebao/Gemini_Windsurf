using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services;

/// <summary>
/// CC-W4-V6-F6 (SRS_Customer_Context_Greeting_v1.0 FR-PV-5): retention 24 tháng —
/// purge cứng StoreVisitEvent cũ hơn 24 tháng (kèm ArrivalNote / PII liên quan).
/// Chạy 1 lần/ngày, fail-safe (lỗi log + retry lần sau, không crash app).
/// </summary>
public class VisitRetentionPurgeJob : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<VisitRetentionPurgeJob> _logger;
    private readonly TimeSpan _runInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(365 * 2);

    public VisitRetentionPurgeJob(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<VisitRetentionPurgeJob> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Startup grace period — tránh chạy cùng lúc với seed/migration.
        await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PurgeOldVisitsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "VisitRetentionPurgeJob: purge failed — retry next cycle");
            }

            await Task.Delay(_runInterval, stoppingToken);
        }
    }

    private async Task PurgeOldVisitsAsync(CancellationToken ct)
    {
        var tenantIdRaw = _configuration["Seed:TenantId"];
        if (!Guid.TryParse(tenantIdRaw, out var tenantId) || tenantId == Guid.Empty)
            return;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var tenant = new TenantId(tenantId);
        var cutoff = DateTime.UtcNow - Retention;

        var deleted = await db.StoreVisitEvents
            .IgnoreQueryFilters()
            .Where(v => v.TenantId == tenant && v.OccurredAt < cutoff)
            .ExecuteDeleteAsync(ct);

        if (deleted > 0)
            _logger.LogInformation("VisitRetentionPurgeJob: purged {Count} visits older than {Months} months", deleted, 24);
    }
}
