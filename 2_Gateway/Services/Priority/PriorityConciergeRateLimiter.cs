using System.Collections.Concurrent;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR4A §4.3: in-process sliding-window limiter cho concierge intents.
/// Customer: 5/10min + 20/day; escalation ≥1: 2/hour. Staff: 30/hour.
/// Precedent PriorityPassRateLimiter (ShopERP) — per-instance best-effort, Gateway đơn instance.
/// </summary>
public sealed class PriorityConciergeRateLimiter
{
    private sealed record Window(DateTimeOffset ResetAt, int Count);

    private readonly ConcurrentDictionary<string, Window> _windows = new();

    /// <summary>Customer intent cap — gọi trước khi service chạy. true = được phép.</summary>
    public bool TryAcquireCustomer(Guid customerId, int escalationLevel, DateTimeOffset now)
    {
        if (!Try($"c10:{customerId}", 5, TimeSpan.FromMinutes(10), now)
            || !Try($"cd:{customerId}", 20, TimeSpan.FromDays(1), now))
            return false;
        if (escalationLevel >= 1
            && !Try($"ce:{customerId}", 2, TimeSpan.FromHours(1), now))
            return false;
        return true;
    }

    public bool TryAcquireStaff(Guid staffUserId, DateTimeOffset now)
        => Try($"s:{staffUserId}", 30, TimeSpan.FromHours(1), now);

    private bool Try(string key, int limit, TimeSpan window, DateTimeOffset now)
    {
        var w = _windows.AddOrUpdate(key,
            _ => new Window(now + window, 1),
            (_, cur) => cur.ResetAt <= now ? new Window(now + window, 1) : cur with { Count = cur.Count + 1 });
        return w.Count <= limit;
    }
}
