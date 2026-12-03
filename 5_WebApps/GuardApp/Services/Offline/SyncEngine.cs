using Microsoft.Extensions.Logging;

namespace VanAn.GuardApp.Services.Offline;

/// <summary>F4: batch sync ≤50, idempotent theo token, partial result.</summary>
public sealed class SyncEngine(
    IOfflineSessionStore sessions,
    IOfflineSyncTransport transport,
    ILogger<SyncEngine> logger)
{
    public const int MaxBatchSize = 50;

    public static TimeSpan RetryDelay(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Max(0, attempt))));

    public async Task<SyncReport> SyncAsync(CancellationToken ct = default)
    {
        var pending = await sessions.GetPendingAsync(MaxBatchSize, ct);
        if (pending.Count == 0)
            return SyncReport.Empty(await sessions.CountPendingAsync(ct));

        var items = pending.Select(ToItem).ToList();

        GuardSyncResult result;
        try
        {
            result = await transport.SyncAsync(items, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Guard sync failed for {Count} items", items.Count);
            return new SyncReport(items.Count, 0, 0, items.Count, await sessions.CountPendingAsync(ct));
        }

        var byClientId = result.Items.ToDictionary(i => i.ClientSessionId);
        var synced = 0;
        var conflicts = 0;

        foreach (var session in pending)
        {
            if (!byClientId.TryGetValue(session.ClientSessionId, out var item))
                continue;

            if (item.Status is GuardSyncItemStatus.Created or GuardSyncItemStatus.Duplicate)
            {
                session.SyncStatus = LocalSyncStatus.Synced;
                session.ServerSessionId = item.SessionId;
                synced++;
            }
            else
            {
                session.SyncStatus = LocalSyncStatus.Conflict;
                conflicts++;
            }

            await sessions.UpdateAsync(session, ct);
        }

        return new SyncReport(
            items.Count, synced, conflicts, items.Count - synced - conflicts,
            await sessions.CountPendingAsync(ct));
    }

    private static GuardSyncItem ToItem(LocalSession s) => new(
        s.ClientSessionId,
        s.TokenId ?? Guid.Empty,
        s.Token,
        s.PlateNumber,
        s.IssuedAtLocal,
        (int)s.ClockOffsetMs,
        s.Status == LocalSessionStatus.CheckedOut,
        s.CheckedOutAtLocal,
        s.Photos.Select(p => new GuardSyncPhoto(p.Slot, p.Base64Data, p.ContentType)).ToList());
}
