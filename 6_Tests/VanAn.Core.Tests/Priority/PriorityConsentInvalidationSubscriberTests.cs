using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1B TDD — PriorityConsentInvalidationSubscriber (card §4.2, tests T21–T24).
/// Feeds NATS-shaped payloads into the internal handler; asserts idempotent invalidation,
/// invalid-payload drop (no poison loop) and that subsequent checks no longer serve stale cache.
/// </summary>
public class PriorityConsentInvalidationSubscriberTests
{
    private static readonly Guid CustomerA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantA = Guid.Parse("80000000-0000-0000-0000-0000000000a1");

    private sealed class Harness : IDisposable
    {
        public required TestContextScope Scope { get; init; }
        public required ConsentService Consent { get; init; }
        public required SharingGrantService Grants { get; init; }
        public required MemoryCache Memory { get; init; }
        public required PriorityAccessDecisionCache Cache { get; init; }
        public required PriorityConsentEnforcementService Enforcement { get; init; }
        public required PriorityConsentInvalidationSubscriber Subscriber { get; init; }

        public void Dispose()
        {
            Memory.Dispose();
            Scope.Dispose();
        }
    }

    private static Harness CreateHarness()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var outbox = new OutboxRepository(scope.Context);
        var consent = new ConsentService(scope.Context, outbox, NullLogger<ConsentService>.Instance);
        var grants = new SharingGrantService(scope.Context, outbox, NullLogger<SharingGrantService>.Instance);
        var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory);
        var enforcement = new PriorityConsentEnforcementService(
            consent, grants, scope.Context, cache,
            NullLogger<PriorityConsentEnforcementService>.Instance,
            new NullMinorRestrictionPolicy());
        var subscriber = new PriorityConsentInvalidationSubscriber(
            cache,
            new ConfigurationBuilder().Build(),
            NullLogger<PriorityConsentInvalidationSubscriber>.Instance);
        return new Harness
        {
            Scope = scope, Consent = consent, Grants = grants, Memory = memory,
            Cache = cache, Enforcement = enforcement, Subscriber = subscriber
        };
    }

    private static async Task SeedAllowedAsync(Harness h)
    {
        h.Scope.Context.ConsentPurposes.Add(ConsentPurpose.Create(
            ConsentPurposeKind.ProfileSharing, 1, "Chia sẻ hồ sơ", "Mô tả", "Consent",
            isSensitive: false, isRequiredForPriority: false,
            DateTime.UtcNow.AddDays(-1), effectiveTo: null, isActive: true));
        h.Scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantA), "Subscriber Test Tenant"));
        await h.Scope.Context.SaveChangesAsync();
        await h.Consent.GrantAsync(new GrantConsentCommand(
            CustomerA, ConsentPurposeKind.ProfileSharing, null, ConsentSource.Api, null, $"g-{Guid.NewGuid():N}", null), CancellationToken.None);
        await h.Grants.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            CustomerA, TenantA, SharingDataCategory.BasicProfile, null, ConsentSource.Api, $"sg-{Guid.NewGuid():N}"), CancellationToken.None);
        h.Scope.Context.ChangeTracker.Clear();
    }

    private static byte[] ConsentEvent(Guid customerId)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId,
            purpose = nameof(ConsentPurposeKind.ProfileSharing),
            purposeVersion = 1,
            scopeTenantId = (Guid?)null,
            occurredAtUtc = DateTime.UtcNow,
            correlationId = (Guid?)null
        }));

    private static byte[] SharingGrantEvent(Guid customerId)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            grantId = Guid.NewGuid(),
            customerId,
            tenantId = TenantA,
            dataCategory = nameof(SharingDataCategory.BasicProfile),
            expiresAtUtc = (DateTime?)null,
            occurredAtUtc = DateTime.UtcNow
        }));

    [Fact(DisplayName = "T21: ConsentRevoked event → invalidates cache → next check denies (not FromCache)")]
    public async Task T21_ConsentRevoked_InvalidatesStaleAllow()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h);

        var warm = await h.Enforcement.CheckAccessAsync(
            CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        warm.Allowed.Should().BeTrue("positive-data precondition: cache must hold an allow before revoke");

        await h.Consent.RevokeAsync(new RevokeConsentCommand(
            CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: null,
            IdempotencyKey: $"r-{Guid.NewGuid():N}"), CancellationToken.None);

        var result = await h.Subscriber.HandleMessageAsync(ConsentEvent(CustomerA), "vanan.cloud.consent.revoked", CancellationToken.None);
        result.Should().Be(PriorityInvalidationResult.Invalidated);

        var after = await h.Enforcement.CheckAccessAsync(
            CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        after.Allowed.Should().BeFalse();
        after.Reason.Should().Be(PriorityAccessDenyReason.ConsentRevoked);
        after.FromCache.Should().BeFalse("the stale allow entry must have been evicted by the invalidation event");
    }

    [Fact(DisplayName = "T22: SharingGrantRevoked event → invalidates cache → next check denies")]
    public async Task T22_GrantRevoked_InvalidatesStaleAllow()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h);

        var warm = await h.Enforcement.CheckAccessAsync(
            CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        warm.Allowed.Should().BeTrue();

        var grants = await h.Grants.ListForCustomerAsync(CustomerA, CancellationToken.None);
        await h.Grants.RevokeAsync(grants[0].GrantId, CustomerA, CancellationToken.None);

        var result = await h.Subscriber.HandleMessageAsync(SharingGrantEvent(CustomerA), "vanan.cloud.sharing.grant.revoked", CancellationToken.None);
        result.Should().Be(PriorityInvalidationResult.Invalidated);

        var after = await h.Enforcement.CheckAccessAsync(
            CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        after.Allowed.Should().BeFalse();
        after.Reason.Should().Be(PriorityAccessDenyReason.SharingGrantRevoked);
        after.FromCache.Should().BeFalse();
    }

    [Fact(DisplayName = "T23: duplicate invalidation events are idempotent — no throw")]
    public async Task T23_DuplicateEvent_Idempotent()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h);
        var payload = ConsentEvent(CustomerA);

        var first = await h.Subscriber.HandleMessageAsync(payload, "vanan.cloud.consent.revoked", CancellationToken.None);
        var second = await h.Subscriber.HandleMessageAsync(payload, "vanan.cloud.consent.revoked", CancellationToken.None);

        first.Should().Be(PriorityInvalidationResult.Invalidated);
        second.Should().Be(PriorityInvalidationResult.Invalidated, "invalidate is idempotent — duplicate delivery must not throw");
    }

    [Theory(DisplayName = "T24: invalid payloads are dropped (ACK) — no crash, no poison loop")]
    [InlineData("vanan.cloud.consent.granted")]
    [InlineData("vanan.cloud.sharing.grant.created")]
    public async Task T24_InvalidPayload_DroppedNotPoisoned(string subject)
    {
        using var h = CreateHarness();

        (await h.Subscriber.HandleMessageAsync(Encoding.UTF8.GetBytes("{\"foo\":1}"), subject, CancellationToken.None))
            .Should().Be(PriorityInvalidationResult.DroppedInvalidPayload);
        (await h.Subscriber.HandleMessageAsync(Encoding.UTF8.GetBytes("{\"customerId\":\"not-a-guid\"}"), subject, CancellationToken.None))
            .Should().Be(PriorityInvalidationResult.DroppedInvalidPayload);
        (await h.Subscriber.HandleMessageAsync(Encoding.UTF8.GetBytes("not json at all <<<"), subject, CancellationToken.None))
            .Should().Be(PriorityInvalidationResult.DroppedInvalidPayload);
        (await h.Subscriber.HandleMessageAsync(Encoding.UTF8.GetBytes("{\"customerId\":\"00000000-0000-0000-0000-000000000000\"}"), subject, CancellationToken.None))
            .Should().Be(PriorityInvalidationResult.DroppedInvalidPayload);
    }
}
