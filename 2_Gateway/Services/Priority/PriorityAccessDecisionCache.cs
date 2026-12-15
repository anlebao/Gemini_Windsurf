using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR1B (card §4.1/§4.3): IMemoryCache wrapper for access decisions.
///
/// - Key: <c>priority:access:{customerId:N}:{tenantId:N}:{purpose}:{category}</c> (canonical lowercase).
/// - Positive TTL 30s, negative TTL 10s (configurable for tests).
/// - <see cref="PriorityAccessDenyReason.EnforcementUnavailable"/> is NEVER cached.
/// - Per-customer key index (<see cref="ConcurrentDictionary{TKey,TValue}"/>) because
///   MemoryCache cannot enumerate — powers <see cref="InvalidateCustomer"/>.
///
/// Race guard (card §4.3): keys are tracked BEFORE the cache write, each customer index
/// carries a generation <see cref="CustomerIndex.Version"/> bumped on invalidation, and
/// Set re-checks the version after writing. An invalidate that lands anywhere during a
/// concurrent Set leaves no readable stale entry. A decision computed before revocation
/// is still bounded by the remaining TTL — the accepted eventual-consistency window.
/// </summary>
public sealed class PriorityAccessDecisionCache
{
    public static readonly TimeSpan DefaultPositiveTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultNegativeTtl = TimeSpan.FromSeconds(10);

    private const string KeyPrefix = "priority:access:";

    private readonly IMemoryCache _cache;
    private readonly TimeSpan _positiveTtl;
    private readonly TimeSpan _negativeTtl;
    private readonly ConcurrentDictionary<Guid, CustomerIndex> _index = new();

    public PriorityAccessDecisionCache(IMemoryCache cache, TimeSpan? positiveTtl = null, TimeSpan? negativeTtl = null)
    {
        _cache = cache;
        _positiveTtl = positiveTtl ?? DefaultPositiveTtl;
        _negativeTtl = negativeTtl ?? DefaultNegativeTtl;
    }

    /// <summary>Test hook (T16): invoked inside Set after key tracking, before the cache write.</summary>
    internal Action? BeforeEntrySetHook { get; set; }

    public bool TryGet(
        Guid customerId,
        Guid accessorTenantId,
        ConsentPurposeKind purpose,
        SharingDataCategory category,
        out PriorityAccessDecision? decision)
    {
        decision = null;
        var key = BuildKey(customerId, accessorTenantId, purpose, category);
        if (!_cache.TryGetValue(key, out CachedEntry? entry) || entry is null)
            return false;

        // Generation check: entries written before the last invalidation are stale even if
        // the physical remove raced them (track-before-set cannot stop a concurrent write).
        if (_index.TryGetValue(customerId, out var index)
            && entry.Version != Interlocked.Read(ref index.Version))
        {
            _cache.Remove(key);
            index.Keys.TryRemove(key, out _);
            return false;
        }

        decision = entry.Decision with { FromCache = true };
        return true;
    }

    public void Set(PriorityAccessDecision decision)
    {
        // Fail-closed hygiene: infra failures are re-evaluated on every call, never cached.
        if (decision.Reason == PriorityAccessDenyReason.EnforcementUnavailable)
            return;

        var key = BuildKey(decision.CustomerId, decision.AccessorTenantId, decision.Purpose, decision.Category);
        var index = _index.GetOrAdd(decision.CustomerId, _ => new CustomerIndex());
        var version = Interlocked.Read(ref index.Version);

        index.Keys.TryAdd(key, 0); // track BEFORE set — narrows the invalidate/write race window
        BeforeEntrySetHook?.Invoke();

        var ttl = decision.Allowed ? _positiveTtl : _negativeTtl;
        _cache.Set(key, new CachedEntry(decision, version), ttl);

        // If an invalidation ran concurrently (version bumped after our read), drop what we wrote.
        if (Interlocked.Read(ref index.Version) != version)
            _cache.Remove(key);
    }

    /// <summary>Evicts all tracked keys for the customer and bumps the generation. Idempotent.</summary>
    public void InvalidateCustomer(Guid customerId)
    {
        if (!_index.TryGetValue(customerId, out var index))
            return;

        Interlocked.Increment(ref index.Version);
        foreach (var key in index.Keys.Keys)
            _cache.Remove(key);
        index.Keys.Clear();
    }

    private static string BuildKey(Guid customerId, Guid accessorTenantId, ConsentPurposeKind purpose, SharingDataCategory category)
        => $"{KeyPrefix}{customerId:N}:{accessorTenantId:N}:{purpose}:{category}".ToLowerInvariant();

    private sealed record CachedEntry(PriorityAccessDecision Decision, long Version);

    private sealed class CustomerIndex
    {
        public long Version;
        public readonly ConcurrentDictionary<string, byte> Keys = new();
    }
}
