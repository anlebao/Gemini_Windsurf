using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1B TDD — PriorityAccessDecisionCache: TTL split, never-cache-unavailable,
/// per-customer invalidation, and the track-before-set race guard (card §4.1/§4.3).
/// </summary>
public class PriorityAccessDecisionCacheTests
{
    private static readonly Guid CustomerA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("70000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("80000000-0000-0000-0000-0000000000a1");

    private static PriorityAccessDecision Allow(Guid customerId, ConsentPurposeKind purpose = ConsentPurposeKind.ProfileSharing, SharingDataCategory category = SharingDataCategory.BasicProfile)
        => new(true, PriorityAccessDenyReason.None, customerId, TenantA, purpose, category, DateTime.UtcNow, FromCache: false);

    private static PriorityAccessDecision Deny(Guid customerId, PriorityAccessDenyReason reason)
        => new(false, reason, customerId, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, DateTime.UtcNow, FromCache: false);

    [Fact(DisplayName = "Cache: set/get roundtrip — hit returns decision marked FromCache")]
    public void SetGet_Roundtrip()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory);

        cache.Set(Allow(CustomerA));

        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out var hit)
            .Should().BeTrue();
        hit!.Allowed.Should().BeTrue();
        hit.FromCache.Should().BeTrue();
    }

    [Fact(DisplayName = "Cache: EnforcementUnavailable decision is never stored")]
    public void EnforcementUnavailable_NeverCached()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory);

        cache.Set(Deny(CustomerA, PriorityAccessDenyReason.EnforcementUnavailable));

        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out _)
            .Should().BeFalse("infra failures must not be cached — the next call must re-evaluate");
    }

    [Fact(DisplayName = "T20: InvalidateCustomer removes only that customer's keys")]
    public void T20_InvalidateCustomer_ScopedToCustomer()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory);
        cache.Set(Allow(CustomerA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile));
        cache.Set(Allow(CustomerA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.ContactInfo));
        cache.Set(Allow(CustomerA, ConsentPurposeKind.Presence, SharingDataCategory.VisitHistory));
        cache.Set(Allow(CustomerB, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile));

        cache.InvalidateCustomer(CustomerA);

        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out _).Should().BeFalse();
        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.ContactInfo, out _).Should().BeFalse();
        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.Presence, SharingDataCategory.VisitHistory, out _).Should().BeFalse();
        cache.TryGet(CustomerB, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out var other)
            .Should().BeTrue("customer B keys must survive customer A invalidation");
        other!.CustomerId.Should().Be(CustomerB);
    }

    [Fact(DisplayName = "T16: invalidate landing between track and set cannot leave a stale entry")]
    public void T16_InvalidateDuringSet_NoStaleEntry()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory);
        // Controlled ordering: invalidate lands mid-Set (after key tracking, before the write).
        cache.BeforeEntrySetHook = () => cache.InvalidateCustomer(CustomerA);

        cache.Set(Allow(CustomerA));

        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out _)
            .Should().BeFalse("a decision written concurrently with revocation must not become visible");
    }

    [Fact(DisplayName = "T18(cache): positive entry expires after positive TTL")]
    public async Task T18_PositiveTtl_Expires()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory, positiveTtl: TimeSpan.FromMilliseconds(80));
        cache.Set(Allow(CustomerA));

        await Task.Delay(250);

        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out _)
            .Should().BeFalse();
    }

    [Fact(DisplayName = "T19(cache): negative entry expires after negative TTL")]
    public async Task T19_NegativeTtl_Expires()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory, negativeTtl: TimeSpan.FromMilliseconds(80));
        cache.Set(Deny(CustomerA, PriorityAccessDenyReason.NoConsent));

        await Task.Delay(250);

        cache.TryGet(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, out _)
            .Should().BeFalse();
    }

    [Fact(DisplayName = "Cache: invalidate on never-cached customer is a safe no-op")]
    public void Invalidate_UnknownCustomer_NoThrow()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory);

        var act = () => cache.InvalidateCustomer(Guid.NewGuid());
        act.Should().NotThrow();
    }
}
