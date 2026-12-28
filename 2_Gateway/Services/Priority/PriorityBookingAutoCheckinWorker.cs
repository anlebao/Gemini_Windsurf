using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR6B CI-A (SRS v2.1 §3): zero-touch booking auto check-in.
/// Quét mỗi `Priority:AutoCheckinScanSeconds` (default 60): booking Confirmed/StaffAssigned
/// có StartAt trong window [now−15m, now+15m] + CustomerId → orchestrate priority check-in
/// method Booking qua <see cref="IPrioritySessionGatewayService.CheckInFromBookingAsync"/>.
///
/// Idempotency 2 tầng: (1) in-memory processed-set tránh re-fire trong cùng window;
/// (2) downstream key `booking-checkin:{bookingId}` là safety net (restart-safe).
/// Eligibility + consent + mechanism gate enforce trong CheckInFromBookingAsync — worker
/// chỉ scan + dispatch, không duplicate logic gate. Self-disable khi config off.
/// </summary>
public sealed class PriorityBookingAutoCheckinWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<PriorityBookingAutoCheckinWorker> logger) : BackgroundService
{
    private static readonly TimeSpan WindowBefore = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WindowAfter = TimeSpan.FromMinutes(15);

    private readonly HashSet<Guid> _processed = new();
    private int _scanCount;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Priority:AutoCheckinEnabled", true))
        {
            logger.LogInformation("Priority booking auto check-in disabled (Priority:AutoCheckinEnabled=false)");
            return;
        }
        var interval = TimeSpan.FromSeconds(Math.Max(15, config.GetValue("Priority:AutoCheckinScanSeconds", 60)));
        // Lệch nhịp khỏi boot burst.
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ScanOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Priority booking auto check-in scan failed — retry next interval");
            }
            await Task.Delay(interval, stoppingToken);
        }
    }

    private async Task ScanOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var priority = scope.ServiceProvider.GetRequiredService<IPrioritySessionGatewayService>();

        var now = DateTime.UtcNow;
        var from = now - WindowAfter;
        var to = now + WindowBefore;

        // Booking là PG-only (SRS v2.1 §3 note: worker ở Gateway vì data locality).
        var candidates = await db.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.StaffAssigned)
                && b.CustomerId != null
                && b.StartAt >= from && b.StartAt <= to)
            .Select(b => new { b.Id, b.TenantId, b.CustomerId })
            .ToListAsync(ct);

        // GC processed-set mỗi ~100 scan — tránh leak cho instance sống lâu.
        if (++_scanCount % 100 == 0)
            _processed.RemoveWhere(id => candidates.All(c => c.Id != id) && _processed.Count > 10_000);

        foreach (var b in candidates)
        {
            if (!_processed.Add(b.Id))
                continue; // đã fire trong instance lifetime này — downstream dedupe là safety net
            if (b.CustomerId is null || b.CustomerId == Guid.Empty)
                continue;

            try
            {
                await priority.CheckInFromBookingAsync(b.TenantId, b.Id, b.CustomerId.Value, ct, source: "booking-auto");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Per-booking failure không chặn các booking khác; scan sau retry
                // (remove khỏi processed để retry — trừ khi downstream đã accept).
                _processed.Remove(b.Id);
                logger.LogWarning(ex,
                    "Auto check-in dispatch failed: booking={BookingId} tenant={TenantId}", b.Id, b.TenantId);
            }
        }

        if (candidates.Count > 0)
            logger.LogInformation(
                "Priority auto check-in scan: {Count} candidates in window, {Processed} tracked",
                candidates.Count, _processed.Count);
    }
}
