using System.Diagnostics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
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
/// PR1B TDD — Gateway consent enforcement service (fail-closed) + decision cache contract.
/// Card: docs/AI/tasks/vanan_priority/task_pr1b_consent_enforcement_gateway.md §7.
/// T1–T10 decision matrix, T17–T19 cache-through-service, T28 cached-path p95.
/// Uses real SQLite shared-cache via VanAnDbContextTestFactory; never EF InMemory.
/// </summary>
public class PriorityConsentEnforcementServiceTests
{
    private static readonly Guid CustomerA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("70000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("80000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("80000000-0000-0000-0000-0000000000b2");

    // ── Harness ──────────────────────────────────────────────────────────────

    private sealed class Harness : IDisposable
    {
        public required TestContextScope Scope { get; init; }
        public required CountingConsentService Consent { get; init; }
        public required CountingGrantService Grants { get; init; }
        public required MemoryCache Memory { get; init; }
        public required PriorityAccessDecisionCache Cache { get; init; }
        public required PriorityConsentEnforcementService Sut { get; init; }

        public void Dispose()
        {
            Memory.Dispose();
            Scope.Dispose();
        }
    }

    /// <summary>Delegating spy — counts CheckAsync calls for cache assertions (T1/T17).</summary>
    private sealed class CountingConsentService(IConsentService inner) : IConsentService
    {
        public int CheckCalls;

        public Task<ConsentDto> GrantAsync(GrantConsentCommand command, CancellationToken ct) => inner.GrantAsync(command, ct);
        public Task<ConsentDto> RevokeAsync(RevokeConsentCommand command, CancellationToken ct) => inner.RevokeAsync(command, ct);
        public Task<IReadOnlyList<ConsentStatusDto>> ListCurrentAsync(Guid customerId, Guid? tenantScopeId, CancellationToken ct) => inner.ListCurrentAsync(customerId, tenantScopeId, ct);

        public Task<ConsentDecision> CheckAsync(Guid customerId, ConsentPurposeKind purpose, Guid? requestingTenantId, CancellationToken ct)
        {
            CheckCalls++;
            return inner.CheckAsync(customerId, purpose, requestingTenantId, ct);
        }
    }

    /// <summary>Delegating spy — counts HasValidGrantAsync calls (T1 short-circuit).</summary>
    private sealed class CountingGrantService(ISharingGrantService inner) : ISharingGrantService
    {
        public int HasValidCalls;

        public Task<SharingGrantDto> CreateOrReactivateAsync(CreateSharingGrantCommand command, CancellationToken ct) => inner.CreateOrReactivateAsync(command, ct);
        public Task<IReadOnlyList<SharingGrantDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct) => inner.ListForCustomerAsync(customerId, ct);
        public Task<SharingGrantDto> RevokeAsync(Guid grantId, Guid customerId, CancellationToken ct) => inner.RevokeAsync(grantId, customerId, ct);

        public Task<bool> HasValidGrantAsync(Guid customerId, Guid tenantId, SharingDataCategory category, CancellationToken ct)
        {
            HasValidCalls++;
            return inner.HasValidGrantAsync(customerId, tenantId, category, ct);
        }
    }

    /// <summary>T10: consent service that fails infrastructure-style — must map to EnforcementUnavailable.</summary>
    private sealed class ThrowingConsentService : IConsentService
    {
        public int CheckCalls;

        public Task<ConsentDto> GrantAsync(GrantConsentCommand command, CancellationToken ct) => throw new NotSupportedException();
        public Task<ConsentDto> RevokeAsync(RevokeConsentCommand command, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConsentStatusDto>> ListCurrentAsync(Guid customerId, Guid? tenantScopeId, CancellationToken ct) => throw new NotSupportedException();

        public Task<ConsentDecision> CheckAsync(Guid customerId, ConsentPurposeKind purpose, Guid? requestingTenantId, CancellationToken ct)
        {
            CheckCalls++;
            throw new InvalidOperationException("simulated consent store failure");
        }
    }

    private static Harness CreateHarness(TimeSpan? positiveTtl = null, TimeSpan? negativeTtl = null)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var outbox = new OutboxRepository(scope.Context);
        var consent = new CountingConsentService(new ConsentService(scope.Context, outbox, NullLogger<ConsentService>.Instance));
        var grants = new CountingGrantService(new SharingGrantService(scope.Context, outbox, NullLogger<SharingGrantService>.Instance));
        var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PriorityAccessDecisionCache(memory, positiveTtl, negativeTtl);
        var sut = new PriorityConsentEnforcementService(
            consent,
            grants,
            scope.Context,
            cache,
            NullLogger<PriorityConsentEnforcementService>.Instance,
            new NullMinorRestrictionPolicy());
        return new Harness { Scope = scope, Consent = consent, Grants = grants, Memory = memory, Cache = cache, Sut = sut };
    }

    private static ConsentPurpose NewPurpose(ConsentPurposeKind kind, bool isActive = true, DateTime? effectiveTo = null)
        => ConsentPurpose.Create(
            kind,
            version: 1,
            $"Purpose {kind}",
            "Mô tả test",
            "Consent của chủ thể dữ liệu",
            isSensitive: false,
            isRequiredForPriority: false,
            DateTime.UtcNow.AddDays(-1),
            effectiveTo,
            isActive);

    private static async Task SeedPurposeAsync(TestContextScope scope, ConsentPurposeKind kind, bool isActive = true)
    {
        scope.Context.ConsentPurposes.Add(NewPurpose(kind, isActive));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task SeedTenantAsync(TestContextScope scope, Guid tenantId)
    {
        scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantId), $"Tenant {tenantId:N}"));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    /// <summary>Seeds a Customer row; caller uses the generated single-identity <c>customer.Id</c>.</summary>
    private static async Task<Customer> SeedCustomerAsync(TestContextScope scope, Action<Customer>? configure = null)
    {
        var customer = new Customer(new TenantId(TenantA), "Nguyễn Văn Test", "0909111222", "priority.test@example.vn");
        configure?.Invoke(customer);
        scope.Context.Customers.Add(customer);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        return customer;
    }

    private static Task<ConsentDto> GrantConsentAsync(Harness h, Guid customerId, ConsentPurposeKind purpose, Guid? scopeTenantId = null)
        => h.Consent.GrantAsync(new GrantConsentCommand(
            customerId, purpose, scopeTenantId, ConsentSource.Api, null, $"g-{Guid.NewGuid():N}", null), CancellationToken.None);

    private static Task<SharingGrantDto> CreateGrantAsync(Harness h, Guid customerId, Guid tenantId, SharingDataCategory category, DateTime? expiresAt = null)
        => h.Grants.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            customerId, tenantId, category, expiresAt, ConsentSource.Api, $"sg-{Guid.NewGuid():N}"), CancellationToken.None);

    /// <summary>Seeds the happy-path state: active purpose + global consent + active grant for tenant A.</summary>
    private static async Task SeedAllowedAsync(Harness h, Guid customerId, Guid tenantId, SharingDataCategory category, ConsentPurposeKind purpose = ConsentPurposeKind.ProfileSharing)
    {
        await SeedPurposeAsync(h.Scope, purpose);
        await SeedTenantAsync(h.Scope, tenantId);
        await GrantConsentAsync(h, customerId, purpose, scopeTenantId: null);
        await CreateGrantAsync(h, customerId, tenantId, category);
        h.Scope.Context.ChangeTracker.Clear();
    }

    // ── T1–T10: decision algorithm ───────────────────────────────────────────

    [Fact(DisplayName = "T1: no consent → deny NoConsent and sharing grant is never queried")]
    public async Task T1_NoConsent_DeniesWithoutGrantQuery()
    {
        using var h = CreateHarness();
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.NoConsent);
        h.Grants.HasValidCalls.Should().Be(0, "consent deny must short-circuit before the grant query");
    }

    [Fact(DisplayName = "T2: global consent + active grant for same tenant → allow")]
    public async Task T2_ConsentAndGrant_Allow()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeTrue();
        decision.Reason.Should().Be(PriorityAccessDenyReason.None);
        decision.CustomerId.Should().Be(CustomerA);
        decision.AccessorTenantId.Should().Be(TenantA);
        decision.Category.Should().Be(SharingDataCategory.BasicProfile);
        decision.EvaluatedAtUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact(DisplayName = "T3: consent granted but no sharing grant → deny NoSharingGrant")]
    public async Task T3_ConsentNoGrant_DeniesNoSharingGrant()
    {
        using var h = CreateHarness();
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        await GrantConsentAsync(h, CustomerA, ConsentPurposeKind.ProfileSharing);

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.NoSharingGrant);
    }

    [Fact(DisplayName = "T4: grant active but consent revoked → deny ConsentRevoked")]
    public async Task T4_GrantActiveConsentRevoked_Denies()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        await h.Consent.RevokeAsync(new RevokeConsentCommand(
            CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: null, IdempotencyKey: $"r-{Guid.NewGuid():N}"), CancellationToken.None);
        h.Cache.InvalidateCustomer(CustomerA); // simulate invalidation event delivery

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.ConsentRevoked);
        h.Grants.HasValidCalls.Should().Be(0, "consent deny must short-circuit before the grant query");
    }

    [Fact(DisplayName = "T5: sharing grant expired → deny SharingGrantExpired")]
    public async Task T5_GrantExpired_DeniesExpired()
    {
        using var h = CreateHarness();
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        await GrantConsentAsync(h, CustomerA, ConsentPurposeKind.ProfileSharing);
        // Domain validates ExpiresAt must be future — grant with a short window then let it lapse.
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile, DateTime.UtcNow.AddSeconds(1.5));

        await Task.Delay(2500); // grant lapses naturally — no raw-SQL timestamp juggling

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.SharingGrantExpired);
    }

    [Fact(DisplayName = "T6: sharing grant revoked → deny SharingGrantRevoked")]
    public async Task T6_GrantRevoked_DeniesRevoked()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        var grants = await h.Grants.ListForCustomerAsync(CustomerA, CancellationToken.None);
        await h.Grants.RevokeAsync(grants[0].GrantId, CustomerA, CancellationToken.None);
        h.Cache.InvalidateCustomer(CustomerA);

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.SharingGrantRevoked);
    }

    [Fact(DisplayName = "T7: tenant A grant does not apply to accessor tenant B → deny")]
    public async Task T7_GrantForTenantA_AccessorTenantBDenied()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        await SeedTenantAsync(h.Scope, TenantB);

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantB, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.NoSharingGrant);
    }

    [Fact(DisplayName = "T8: inactive purpose in catalog → deny PurposeInactive")]
    public async Task T8_PurposeInactive_Denies()
    {
        using var h = CreateHarness();
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing, isActive: false);
        await SeedTenantAsync(h.Scope, TenantA);
        await CreateGrantAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        var decision = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        decision.Allowed.Should().BeFalse();
        decision.Reason.Should().Be(PriorityAccessDenyReason.PurposeInactive);
        h.Grants.HasValidCalls.Should().Be(0);
    }

    [Fact(DisplayName = "T9: customer not found → profile result NotShared (generic, same as deny)")]
    public async Task T9_CustomerMissing_ProfileNotShared()
    {
        using var h = CreateHarness();
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);

        var result = await h.Sut.BuildSharedProfileAsync(
            Guid.NewGuid(), TenantA,
            new[] { SharingDataCategory.BasicProfile },
            visitHistoryPurpose: null,
            CancellationToken.None);

        result.Status.Should().Be(SharedProfileStatus.NotShared);
        result.Profile.Should().BeNull();
    }

    [Fact(DisplayName = "T10: consent service throws → deny EnforcementUnavailable, never cached")]
    public async Task T10_ConsentServiceThrows_EnforcementUnavailableNotCached()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var throwing = new ThrowingConsentService();
            var outbox = new OutboxRepository(scope.Context);
            var grants = new SharingGrantService(scope.Context, outbox, NullLogger<SharingGrantService>.Instance);
            using var memory = new MemoryCache(new MemoryCacheOptions());
            var cache = new PriorityAccessDecisionCache(memory);
            var sut = new PriorityConsentEnforcementService(
                throwing, grants, scope.Context, cache,
                NullLogger<PriorityConsentEnforcementService>.Instance,
                new NullMinorRestrictionPolicy());

            var first = await sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
            var second = await sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

            first.Allowed.Should().BeFalse();
            first.Reason.Should().Be(PriorityAccessDenyReason.EnforcementUnavailable);
            second.Reason.Should().Be(PriorityAccessDenyReason.EnforcementUnavailable);
            second.FromCache.Should().BeFalse("EnforcementUnavailable must never be cached (fail-open caching would mask recovery)");
            throwing.CheckCalls.Should().Be(2);
        }
    }

    // ── T11–T14: profile builder service-level ───────────────────────────────

    [Fact(DisplayName = "T11(svc): only BasicProfile allowed → profile has basicProfile only")]
    public async Task T11_OnlyBasicProfile_ProfileContainsBasicOnly()
    {
        using var h = CreateHarness();
        var customer = await SeedCustomerAsync(h.Scope, c => c.SetPreferredName("Hùng", "anh", CustomerNameSource.Customer));
        var customerId = customer.Id;
        await SeedAllowedAsync(h, customerId, TenantA, SharingDataCategory.BasicProfile);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.BasicProfile }, null, CancellationToken.None);

        result.Status.Should().Be(SharedProfileStatus.Shared);
        result.Profile.Should().NotBeNull();
        result.Profile!.CustomerId.Should().Be(customerId);
        result.Profile.BasicProfile.Should().NotBeNull();
        result.Profile.BasicProfile!.FullName.Should().Be("Nguyễn Văn Test");
        result.Profile.BasicProfile.CustomerTier.Should().Be("Bronze");
        result.Profile.BasicProfile.PreferredName.Should().Be("Hùng", "CanDisplayPreferredName=true (NameSource=Customer)");
        result.Profile.BasicProfile.Salutation.Should().Be("anh");
        result.Profile.ContactInfo.Should().BeNull();
        result.Profile.LoyaltySummary.Should().BeNull();
    }

    [Fact(DisplayName = "T11b(svc): PreferredName without display permission is omitted")]
    public async Task T11b_PreferredNameHidden_WhenCannotDisplay()
    {
        using var h = CreateHarness();
        var customer = await SeedCustomerAsync(h.Scope, c => c.SetPreferredName("Hùng", "anh", CustomerNameSource.Imported));
        var customerId = customer.Id;
        await SeedAllowedAsync(h, customerId, TenantA, SharingDataCategory.BasicProfile);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.BasicProfile }, null, CancellationToken.None);

        result.Profile!.BasicProfile!.PreferredName.Should().BeNull("CanDisplayPreferredName=false for NameSource=Imported");
        result.Profile.BasicProfile.Salutation.Should().BeNull();
    }

    [Fact(DisplayName = "T12(svc): ContactInfo granted → decrypted phone/email roundtrip")]
    public async Task T12_ContactInfo_DecryptedRoundTrip()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedAllowedAsync(h, customerId, TenantA, SharingDataCategory.ContactInfo);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.ContactInfo }, null, CancellationToken.None);

        result.Profile!.ContactInfo.Should().NotBeNull();
        result.Profile.ContactInfo!.PhoneNumber.Should().Be("0909111222");
        result.Profile.ContactInfo.Email.Should().Be("priority.test@example.vn");
    }

    [Fact(DisplayName = "T13(svc): LoyaltySummary granted → points+tier, no contact fields")]
    public async Task T13_LoyaltySummary_NoContactLeak()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedAllowedAsync(h, customerId, TenantA, SharingDataCategory.LoyaltySummary);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.LoyaltySummary }, null, CancellationToken.None);

        result.Profile!.LoyaltySummary.Should().NotBeNull();
        result.Profile.LoyaltySummary!.Tier.Should().Be("Bronze");
        result.Profile.ContactInfo.Should().BeNull();
        result.Profile.BasicProfile.Should().BeNull();
    }

    [Fact(DisplayName = "T14(svc): mixed allow/deny → denied lands in redactedCategories, allowed includes no-payload categories")]
    public async Task T14_MixedCategories_RedactionMetadata()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.PreferenceSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        // Consent + grant for BasicProfile only; Preferences consented but NOT granted → deny.
        await GrantConsentAsync(h, customerId, ConsentPurposeKind.ProfileSharing);
        await GrantConsentAsync(h, customerId, ConsentPurposeKind.PreferenceSharing);
        await CreateGrantAsync(h, customerId, TenantA, SharingDataCategory.BasicProfile);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA,
            new[] { SharingDataCategory.BasicProfile, SharingDataCategory.Preferences },
            null, CancellationToken.None);

        result.Status.Should().Be(SharedProfileStatus.Shared);
        result.AllowedCategories.Should().BeEquivalentTo(new[] { SharingDataCategory.BasicProfile });
        result.RedactedCategories.Should().BeEquivalentTo(new[] { SharingDataCategory.Preferences });
        result.Profile!.BasicProfile.Should().NotBeNull();
        result.Decisions.Should().HaveCount(2);
    }

    [Fact(DisplayName = "T15(svc): all categories denied → NotShared, no profile")]
    public async Task T15_AllDenied_NotShared()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        // consent granted but NO sharing grants at all

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA,
            new[] { SharingDataCategory.BasicProfile, SharingDataCategory.ContactInfo },
            null, CancellationToken.None);

        result.Status.Should().Be(SharedProfileStatus.NotShared);
        result.Profile.Should().BeNull();
        result.RedactedCategories.Should().BeEquivalentTo(
            new[] { SharingDataCategory.BasicProfile, SharingDataCategory.ContactInfo });
    }

    // ── T17–T19: cache-through-service ──────────────────────────────────────

    [Fact(DisplayName = "T17: second identical check is a cache hit — consent service queried once")]
    public async Task T17_SecondCheck_CacheHit()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        var first = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        var second = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        first.FromCache.Should().BeFalse();
        second.FromCache.Should().BeTrue();
        h.Consent.CheckCalls.Should().Be(1);
        h.Grants.HasValidCalls.Should().Be(1);
    }

    [Fact(DisplayName = "T18: positive entry past TTL → re-evaluates against service")]
    public async Task T18_PositiveTtlExpiry_Requeries()
    {
        using var h = CreateHarness(positiveTtl: TimeSpan.FromMilliseconds(80));
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);

        await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        await Task.Delay(250);
        var after = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        after.FromCache.Should().BeFalse();
        after.Allowed.Should().BeTrue();
        h.Consent.CheckCalls.Should().Be(2);
    }

    [Fact(DisplayName = "T19: negative entry past TTL → re-evaluates against service")]
    public async Task T19_NegativeTtlExpiry_Requeries()
    {
        using var h = CreateHarness(negativeTtl: TimeSpan.FromMilliseconds(80));
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);

        await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        await Task.Delay(250);
        var after = await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        after.FromCache.Should().BeFalse();
        h.Consent.CheckCalls.Should().Be(2);
    }

    // ── T28: cached path performance budget ─────────────────────────────────

    [Fact(DisplayName = "T28: 100 cached checks — p95 local < 150ms")]
    public async Task T28_CachedChecks_P95Under150Ms()
    {
        using var h = CreateHarness();
        await SeedAllowedAsync(h, CustomerA, TenantA, SharingDataCategory.BasicProfile);
        await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);

        var samples = new long[100];
        for (var i = 0; i < samples.Length; i++)
        {
            var start = Stopwatch.GetTimestamp();
            await h.Sut.CheckAccessAsync(CustomerA, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
            samples[i] = Stopwatch.GetElapsedTime(start).Ticks * 1000 / Stopwatch.Frequency * 1000; // µs
        }

        Array.Sort(samples);
        var p95Micros = samples[(int)Math.Ceiling(samples.Length * 0.95) - 1];
        p95Micros.Should().BeLessThan(150_000, $"p95 cached enforcement must stay <150ms (measured {p95Micros / 1000.0:F2}ms)");
    }

    // ── T32 (service-level): VisitHistory requires explicit purpose ─────────

    [Fact(DisplayName = "T32(svc): VisitHistory without explicit purpose → ArgumentException")]
    public async Task T32_VisitHistoryNoPurpose_Throws()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;

        var act = () => h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.VisitHistory }, null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact(DisplayName = "T32b(svc): VisitHistory with explicit Presence purpose evaluates Presence consent")]
    public async Task T32b_VisitHistoryPresence_UsesPresenceConsent()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.Presence);
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        // Grant ProfileSharing consent + VisitHistory sharing grant — but NO Presence consent.
        await GrantConsentAsync(h, customerId, ConsentPurposeKind.ProfileSharing);
        await CreateGrantAsync(h, customerId, TenantA, SharingDataCategory.VisitHistory);

        var denied = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.VisitHistory }, ConsentPurposeKind.Presence, CancellationToken.None);

        denied.RedactedCategories.Should().Contain(SharingDataCategory.VisitHistory,
            "VisitHistory must check Presence consent, not fall back to ProfileSharing");
        denied.Decisions.Should().ContainSingle(d =>
            d.Category == SharingDataCategory.VisitHistory && d.Purpose == ConsentPurposeKind.Presence);

        await GrantConsentAsync(h, customerId, ConsentPurposeKind.Presence);
        h.Cache.InvalidateCustomer(customerId); // simulate the consent.granted invalidation event
        var allowed = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.VisitHistory }, ConsentPurposeKind.Presence, CancellationToken.None);

        allowed.AllowedCategories.Should().Contain(SharingDataCategory.VisitHistory);
        // Phase 2: VisitHistory has no canonical payload — decision-only, no section.
        allowed.Profile.Should().NotBeNull();
    }

    // ── T31 (service-level): allowedCategories is authoritative metadata ────

    [Fact(DisplayName = "T31(svc): allowedCategories exact set incl. no-payload categories")]
    public async Task T31_AllowedCategories_ExactSet()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.Presence);
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.PreferenceSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        await GrantConsentAsync(h, customerId, ConsentPurposeKind.ProfileSharing);
        await GrantConsentAsync(h, customerId, ConsentPurposeKind.Presence);
        // PreferenceSharing consent intentionally missing.
        await CreateGrantAsync(h, customerId, TenantA, SharingDataCategory.BasicProfile);
        await CreateGrantAsync(h, customerId, TenantA, SharingDataCategory.VisitHistory);
        await CreateGrantAsync(h, customerId, TenantA, SharingDataCategory.LoyaltySummary);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA,
            new[]
            {
                SharingDataCategory.BasicProfile, SharingDataCategory.Preferences,
                SharingDataCategory.VisitHistory, SharingDataCategory.LoyaltySummary
            },
            ConsentPurposeKind.Presence,
            CancellationToken.None);

        result.AllowedCategories.Should().BeEquivalentTo(new[]
        {
            SharingDataCategory.BasicProfile,
            SharingDataCategory.VisitHistory,
            SharingDataCategory.LoyaltySummary
        });
        result.RedactedCategories.Should().BeEquivalentTo(new[] { SharingDataCategory.Preferences });
        // Payload sections only where a phase-1 canonical payload exists.
        result.Profile!.BasicProfile.Should().NotBeNull();
        result.Profile.LoyaltySummary.Should().NotBeNull();
        result.Profile.ContactInfo.Should().BeNull();
    }

    // ── TenantMismatch / CustomerNotFound hardening ─────────────────────────

    [Fact(DisplayName = "Hard-stop: empty accessor tenant → deny TenantMismatch; empty customer → deny")]
    public async Task EmptyIds_FailClosed()
    {
        using var h = CreateHarness();

        var noTenant = await h.Sut.CheckAccessAsync(CustomerA, Guid.Empty, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        noTenant.Allowed.Should().BeFalse();
        noTenant.Reason.Should().Be(PriorityAccessDenyReason.TenantMismatch);

        var noCustomer = await h.Sut.CheckAccessAsync(Guid.Empty, TenantA, ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        noCustomer.Allowed.Should().BeFalse();

        // Unknown accessor tenant id (not seeded) → TenantMismatch, not a silent NoSharingGrant.
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.ProfileSharing);
        await GrantConsentAsync(h, CustomerA, ConsentPurposeKind.ProfileSharing);
        var ghostTenant = await h.Sut.CheckAccessAsync(CustomerA, Guid.NewGuid(), ConsentPurposeKind.ProfileSharing, SharingDataCategory.BasicProfile, CancellationToken.None);
        ghostTenant.Allowed.Should().BeFalse();
        ghostTenant.Reason.Should().Be(PriorityAccessDenyReason.TenantMismatch);
    }

    // ── C6 (QC 2026-12-28): grant create → mapped consent auto-grant ────────

    [Fact(DisplayName = "C6: tạo grant Preferences → PreferenceSharing consent tự ghi (tenant-scoped) → shared-profile allow")]
    public async Task C6_GrantCreate_RecordsMappedConsent_PreferencesShared()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.PreferenceSharing);
        await SeedTenantAsync(h.Scope, TenantA);
        // Consent PreferenceSharing KHÔNG được grant trước — grant create phải tự ghi.

        var outbox = new OutboxRepository(h.Scope.Context);
        var grantSvc = new SharingGrantService(h.Scope.Context, outbox,
            NullLogger<SharingGrantService>.Instance, h.Consent);
        var grant = await grantSvc.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            customerId, TenantA, SharingDataCategory.Preferences, null, ConsentSource.Api,
            $"sg-{Guid.NewGuid():N}"), CancellationToken.None);
        grant.Status.Should().Be(SharingGrantStatus.Active);

        var result = await h.Sut.BuildSharedProfileAsync(
            customerId, TenantA, new[] { SharingDataCategory.Preferences }, null, CancellationToken.None);

        result.Status.Should().Be(SharedProfileStatus.Shared);
        result.AllowedCategories.Should().Contain(SharingDataCategory.Preferences,
            "grant tạo xong phải effective ngay — audit fieldsAccessed ghi đúng category được share");
    }

    [Fact(DisplayName = "C6b: grant service không có consent wiring → giữ behavior cũ (grant tạo, không consent)")]
    public async Task C6b_GrantCreate_WithoutConsentService_Unchanged()
    {
        using var h = CreateHarness();
        var customerId = (await SeedCustomerAsync(h.Scope)).Id;
        await SeedPurposeAsync(h.Scope, ConsentPurposeKind.PreferenceSharing);
        await SeedTenantAsync(h.Scope, TenantA);

        var grant = await h.Grants.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            customerId, TenantA, SharingDataCategory.Preferences, null, ConsentSource.Api,
            $"sg-{Guid.NewGuid():N}"), CancellationToken.None);
        grant.Status.Should().Be(SharingGrantStatus.Active);

        var consents = await h.Consent.ListCurrentAsync(customerId, TenantA, CancellationToken.None);
        consents.Should().BeEmpty("grant service không wire consent → không ghi consent (compat)");
    }
}
