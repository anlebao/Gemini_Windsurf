using Microsoft.Extensions.Caching.Memory;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>
/// PR2C §3.5: rate guard in-process cho presentation pass — customer mint
/// (per customer+tenant) và staff scan (per staff+tenant). Sliding-window counter
/// trong IMemoryCache; best-effort per-instance (single ShopERP instance per tenant).
/// </summary>
public interface IPriorityPassRateLimiter
{
    /// <summary>True = cho phép; false = quá limit trong window.</summary>
    bool TryAcquire(string partitionKey, int limit, TimeSpan window);
}

public sealed class PriorityPassRateLimiter(
    IMemoryCache cache,
    TimeProvider clock) : IPriorityPassRateLimiter
{
    private const string KeyPrefix = "prio-pass-rl:";

    public bool TryAcquire(string partitionKey, int limit, TimeSpan window)
    {
        if (limit <= 0) return false;
        var key = KeyPrefix + partitionKey;
        var bucket = cache.GetOrCreate<Counter>(key, e =>
        {
            var c = new Counter(clock.GetUtcNow().UtcDateTime + window);
            e.AbsoluteExpirationRelativeToNow = window;
            return c;
        })!;
        if (clock.GetUtcNow().UtcDateTime >= bucket.ResetAtUtc)
        {
            bucket.Reset(clock.GetUtcNow().UtcDateTime + window);
        }
        if (bucket.Count >= limit)
            return false;
        bucket.Increment();
        cache.Set(key, bucket, window);
        return true;
    }

    private sealed class Counter(DateTime resetAtUtc)
    {
        public int Count;
        public DateTime ResetAtUtc = resetAtUtc;
        public void Increment() => Count++;
        public void Reset(DateTime resetAt) { Count = 0; ResetAtUtc = resetAt; }
    }
}
