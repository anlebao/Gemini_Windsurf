using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR3B: renewal job — chạy mỗi giờ, ủy toàn bộ business logic cho
/// <see cref="PrioritySubscriptionRenewalService"/>. Registered ở Gateway Program.cs
/// (PG là source of truth cho subscription — OQ-2 chốt). Toggle qua
/// BackgroundServiceToggleService ("PrioritySubscriptionRenewalJob") + kill-switch
/// config PrioritySubscription:RenewalJobEnabled (lớp thứ hai trong service).
/// </summary>
public class PrioritySubscriptionRenewalJob : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<PrioritySubscriptionRenewalJob> _logger;
    private readonly IBackgroundServiceToggleService _toggleService;

    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public PrioritySubscriptionRenewalJob(
        IServiceProvider serviceProvider,
        ILogger<PrioritySubscriptionRenewalJob> logger,
        IBackgroundServiceToggleService toggleService)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _toggleService = toggleService;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PrioritySubscriptionRenewalJob started — hourly renewal cycle");
        try { await Task.Delay(InitialDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await _toggleService.IsEnabledAsync("PrioritySubscriptionRenewalJob", stoppingToken))
                {
                    using var scope = _serviceProvider.CreateScope();
                    var svc = scope.ServiceProvider.GetRequiredService<PrioritySubscriptionRenewalService>();
                    var result = await svc.RunCycleAsync(ct: stoppingToken);
                    if (result == RenewalCycleResult.Ran)
                        _logger.LogDebug("PrioritySubscriptionRenewalJob cycle ran");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PrioritySubscriptionRenewalJob cycle failed — retry next tick");
            }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
