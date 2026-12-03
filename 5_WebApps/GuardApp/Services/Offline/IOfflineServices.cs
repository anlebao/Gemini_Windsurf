namespace VanAn.GuardApp.Services.Offline;

public interface IOfflineSessionStore
{
    Task SaveAsync(LocalSession session, CancellationToken ct = default);
    Task<LocalSession?> GetAsync(Guid clientSessionId, CancellationToken ct = default);
    Task<List<LocalSession>> ListAsync(CancellationToken ct = default);
    Task<List<LocalSession>> GetPendingAsync(int max, CancellationToken ct = default);
    Task UpdateAsync(LocalSession session, CancellationToken ct = default);
    Task<int> CountPendingAsync(CancellationToken ct = default);
}

public interface ITokenBatchStore
{
    Task SaveBatchAsync(IReadOnlyList<LocalToken> tokens, CancellationToken ct = default);
    Task<LocalToken?> TakeAsync(CancellationToken ct = default);
    Task<int> RemainingAsync(CancellationToken ct = default);
}

public interface IOfflineSyncTransport
{
    Task<GuardSyncResult> SyncAsync(IReadOnlyList<GuardSyncItem> items, CancellationToken ct = default);
}

public interface IGuardClock
{
    long OffsetMs { get; }
    DateTime ToServerTime(DateTime local);
    void Update(DateTime serverUtc, DateTime localUtc);
}

public sealed class GuardClock : IGuardClock
{
    public long OffsetMs { get; private set; }

    public DateTime ToServerTime(DateTime local) => local.AddMilliseconds(-OffsetMs);

    public void Update(DateTime serverUtc, DateTime localUtc) =>
        OffsetMs = (long)(localUtc - serverUtc).TotalMilliseconds;
}
