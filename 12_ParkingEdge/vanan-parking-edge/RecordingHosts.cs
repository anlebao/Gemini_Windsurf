namespace VanAn.ParkingEdge;

/// <summary>
/// D2: host chạy SegmentRecorder — StartAll lúc boot, watchdog tick theo
/// RecorderOptions.WatchdogSeconds respawn ffmpeg chết.
/// </summary>
public sealed class SegmentRecorderHost(
    SegmentRecorder recorder, RecorderOptions options,
    ILogger<SegmentRecorderHost> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        recorder.StartAll();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.WatchdogSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                recorder.WatchdogTick(DateTime.UtcNow);
        }
        catch (OperationCanceledException) { /* shutdown */ }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Stopping segment recorders");
        recorder.StopAll();
        return base.StopAsync(cancellationToken);
    }
}

/// <summary>
/// D2: host dọn ring buffer định kỳ — tạo RingBufferJanitor mới mỗi sweep
/// (now=UtcNow) theo Edge:RetentionHours/MaxStorageMb.
/// </summary>
public sealed class RingBufferJanitorHost(
    ISegmentStore store, CameraMap map, RecorderOptions options,
    ILoggerFactory loggerFactory, ILogger<RingBufferJanitorHost> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.JanitorSweepMinutes));
        try
        {
            // Sweep ngay 1 lần lúc boot rồi mới định kỳ — box restart dồn file cũ.
            await SweepAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await SweepAsync(stoppingToken);
        }
        catch (OperationCanceledException) { /* shutdown */ }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        try
        {
            var janitor = new RingBufferJanitor(
                store, loggerFactory.CreateLogger<RingBufferJanitor>(),
                options.RetentionHours, options.MaxStorageMb, DateTime.UtcNow);
            await janitor.SweepAsync(
                map.Cameras.Where(c => c.Record).Select(c => c.CameraId), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ring buffer janitor sweep failed");
        }
    }
}
