using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1A TDD — Consent engine domain/EF/service/outbox contract (T1-T7, T10-T21).
/// Uses real SQLite shared-cache in-memory through VanAnDbContextTestFactory; never EF InMemory.
/// </summary>
public class ConsentEngineTests
{
    private static readonly Guid CustomerA = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("10000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("20000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("20000000-0000-0000-0000-0000000000b2");

    private static ConsentPurpose NewPurpose(
        ConsentPurposeKind kind = ConsentPurposeKind.ProfileSharing,
        int version = 1,
        bool isActive = true,
        DateTime? effectiveTo = null)
        => ConsentPurpose.Create(
            kind,
            version,
            $"Purpose {kind}",
            "Mô tả test",
            "Consent của chủ thể dữ liệu",
            isSensitive: false,
            isRequiredForPriority: false,
            DateTime.UtcNow.AddDays(-1),
            effectiveTo,
            isActive);

    private static async Task<ConsentPurpose> SeedPurposeAsync(
        TestContextScope scope,
        ConsentPurposeKind kind = ConsentPurposeKind.ProfileSharing,
        bool isActive = true,
        DateTime? effectiveTo = null)
    {
        var purpose = NewPurpose(kind, isActive: isActive, effectiveTo: effectiveTo);
        scope.Context.ConsentPurposes.Add(purpose);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        return purpose;
    }

    private static (TestContextScope Scope, ConsentService Service) CreateService()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var outbox = new OutboxRepository(scope.Context);
        var service = new ConsentService(scope.Context, outbox, NullLogger<ConsentService>.Instance);
        return (scope, service);
    }

    private static GrantConsentCommand GrantCommand(
        Guid? customerId = null,
        ConsentPurposeKind purpose = ConsentPurposeKind.ProfileSharing,
        Guid? scopeTenantId = null,
        string? idempotencyKey = null)
        => new(
            customerId ?? CustomerA,
            purpose,
            scopeTenantId,
            ConsentSource.Api,
            EvidenceReference: "device:test evidence must never reach outbox",
            IdempotencyKey: idempotencyKey,
            CorrelationId: null);

    // ── T1-T7: domain + EF model ────────────────────────────────────────────

    [Fact(DisplayName = "T1: ConsentPurpose.Create syncs Id with business key and platform tenant")]
    public void T1_ConsentPurposeCreate_SyncsSingleIdentity()
    {
        var purpose = NewPurpose();

        purpose.Id.Should().Be(purpose.ConsentPurposeId.Value);
        purpose.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        purpose.EffectiveFrom.Kind.Should().Be(DateTimeKind.Utc);
        purpose.IsEffectiveAt(DateTime.UtcNow).Should().BeTrue();
    }

    [Fact(DisplayName = "T2: CustomerConsent grant factory syncs Id and uses PlatformTenant sentinel")]
    public void T2_CustomerConsentGrantFactory_SyncsSingleIdentity()
    {
        var purpose = NewPurpose();
        var grant = CustomerConsent.CreateGrant(
            CustomerA, purpose, TenantA, ConsentSource.Api,
            "evidence-ref", "idem-1", null, DateTime.UtcNow);

        grant.Id.Should().Be(grant.CustomerConsentId.Value);
        grant.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        grant.CustomerId.Should().Be(CustomerA);
        grant.PurposeId.Should().Be(purpose.Id);
        grant.Purpose.Should().Be(purpose.Purpose);
        grant.PurposeVersion.Should().Be(purpose.Version);
        grant.ScopeTenantId.Should().Be(TenantA);
        grant.EventType.Should().Be(ConsentLedgerEventType.Granted);
        grant.EventAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact(DisplayName = "T4: EF model ignores all three business key value objects")]
    public void T4_EfModel_IgnoresBusinessKeyValueObjects()
    {
        using var scope = VanAnDbContextTestFactory.Create();

        var purposeType = scope.Context.Model.FindEntityType(typeof(ConsentPurpose));
        var consentType = scope.Context.Model.FindEntityType(typeof(CustomerConsent));
        var grantType = scope.Context.Model.FindEntityType(typeof(SharingGrant));

        purposeType.Should().NotBeNull();
        consentType.Should().NotBeNull();
        grantType.Should().NotBeNull();
        purposeType!.GetProperties().Select(p => p.Name).Should().NotContain(nameof(ConsentPurpose.ConsentPurposeId));
        consentType!.GetProperties().Select(p => p.Name).Should().NotContain(nameof(CustomerConsent.CustomerConsentId));
        grantType!.GetProperties().Select(p => p.Name).Should().NotContain(nameof(SharingGrant.SharingGrantId));
    }

    [Fact(DisplayName = "T5: EvidenceReference round-trips through encrypted EF converter")]
    public async Task T5_EvidenceReference_EncryptedRoundTrip()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var purpose = await SeedPurposeAsync(scope);
        const string plaintext = "ip/device/signature evidence 123";

        var grant = CustomerConsent.CreateGrant(
            CustomerA, purpose, null, ConsentSource.Api,
            plaintext, "enc-test", null, DateTime.UtcNow);
        scope.Context.CustomerConsents.Add(grant);
        await scope.Context.SaveChangesAsync();
        var id = grant.Id;
        scope.Context.ChangeTracker.Clear();

        var loaded = await scope.Context.CustomerConsents
            .IgnoreQueryFilters()
            .FirstAsync(c => c.Id == id);
        loaded.EvidenceReference.Should().Be(plaintext);

        await using var command = scope.Context.Database.GetDbConnection().CreateCommand();
        if (command.Connection!.State != System.Data.ConnectionState.Open)
            await command.Connection.OpenAsync();
        command.CommandText = "SELECT EvidenceReference FROM CustomerConsents WHERE Id = $id";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "$id";
        parameter.Value = id;
        command.Parameters.Add(parameter);
        var raw = (string?)await command.ExecuteScalarAsync();
        raw.Should().NotBeNull();
        raw.Should().NotBe(plaintext);
    }

    [Fact(DisplayName = "T6: ConsentPurpose unique index rejects duplicate (Purpose,Version)")]
    public async Task T6_ConsentPurpose_UniquePurposeVersion()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.Context.ConsentPurposes.Add(NewPurpose(ConsentPurposeKind.ProfileSharing, version: 1));
        await scope.Context.SaveChangesAsync();

        scope.Context.ConsentPurposes.Add(NewPurpose(ConsentPurposeKind.ProfileSharing, version: 1));
        var act = () => scope.Context.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact(DisplayName = "T7: consent ledger is append-only — grant plus revoke are two rows")]
    public async Task T7_Ledger_GrantAndRevoke_AreTwoRows()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var purpose = await SeedPurposeAsync(scope);
        var grant = CustomerConsent.CreateGrant(
            CustomerA, purpose, null, ConsentSource.Api,
            null, "grant-key", null, DateTime.UtcNow);
        var revoke = CustomerConsent.CreateRevoke(
            CustomerA, purpose, null, ConsentSource.Api,
            "revoke-key", null, grant.Id, DateTime.UtcNow.AddSeconds(1));

        scope.Context.CustomerConsents.AddRange(grant, revoke);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        var rows = await scope.Context.CustomerConsents.IgnoreQueryFilters()
            .Where(c => c.CustomerId == CustomerA)
            .OrderBy(c => c.EventAt)
            .ToListAsync();
        rows.Should().HaveCount(2);
        rows[0].EventType.Should().Be(ConsentLedgerEventType.Granted);
        rows[1].EventType.Should().Be(ConsentLedgerEventType.Revoked);
        rows[1].RevokedConsentId.Should().Be(grant.Id);
        rows[0].EventType.Should().Be(ConsentLedgerEventType.Granted, "the grant row must not be mutated by revocation");
    }

    // ── T10-T20: ConsentService semantics ───────────────────────────────────

    [Fact(DisplayName = "T10: no consent row denies with NO_CONSENT")]
    public async Task T10_Check_NoRows_DeniesNoConsent()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);

            var decision = await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None);

            decision.Allowed.Should().BeFalse();
            decision.ReasonCode.Should().Be("NO_CONSENT");
        }
    }

    [Fact(DisplayName = "T11: global grant allows tenant A and tenant B")]
    public async Task T11_GrantGlobal_AllowsEveryTenant()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            await sut.GrantAsync(GrantCommand(scopeTenantId: null), CancellationToken.None);

            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None)).Allowed.Should().BeTrue();
            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantB, CancellationToken.None)).Allowed.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "T12: tenant A grant allows A and denies B")]
    public async Task T12_GrantTenantA_ScopeIsolation()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            await sut.GrantAsync(GrantCommand(scopeTenantId: TenantA), CancellationToken.None);

            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None)).Allowed.Should().BeTrue();
            var denied = await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantB, CancellationToken.None);
            denied.Allowed.Should().BeFalse();
            denied.ReasonCode.Should().Be("NO_CONSENT");

            var mine = await sut.ListCurrentAsync(CustomerA, tenantScopeId: null, CancellationToken.None);
            mine.Should().ContainSingle(i =>
                i.ScopeTenantId == TenantA && i.Status == "Granted",
                "an unfiltered customer consent list must include tenant-scoped rows as well as global rows");
        }
    }

    [Fact(DisplayName = "T13: newer global revoke denies every tenant")]
    public async Task T13_GrantGlobalThenRevokeGlobal_DeniesAll()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            await sut.GrantAsync(GrantCommand(scopeTenantId: null), CancellationToken.None);
            await sut.RevokeAsync(new RevokeConsentCommand(CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: null), CancellationToken.None);

            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None)).Allowed.Should().BeFalse();
            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantB, CancellationToken.None)).Allowed.Should().BeFalse();
        }
    }

    [Fact(DisplayName = "T14: tenant A grant after global revoke allows only tenant A")]
    public async Task T14_RevokeGlobalThenGrantTenantA_AllowsOnlyA()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            await sut.GrantAsync(GrantCommand(scopeTenantId: null), CancellationToken.None);
            await sut.RevokeAsync(new RevokeConsentCommand(CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: null), CancellationToken.None);
            await Task.Delay(5);
            await sut.GrantAsync(GrantCommand(scopeTenantId: TenantA), CancellationToken.None);

            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None)).Allowed.Should().BeTrue();
            (await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantB, CancellationToken.None)).Allowed.Should().BeFalse();
        }
    }

    [Fact(DisplayName = "T15: tied EventAt ordering is deterministic and never flaky")]
    public async Task T15_TiedEventAt_DeterministicTieBreaker()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var purpose = await SeedPurposeAsync(scope);
            var sameInstant = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var grant = CustomerConsent.CreateGrant(CustomerA, purpose, TenantA, ConsentSource.Api, null, null, null, sameInstant);
            var revoke = CustomerConsent.CreateRevoke(CustomerA, purpose, TenantA, ConsentSource.Api, null, null, grant.Id, sameInstant);
            scope.Context.CustomerConsents.AddRange(grant, revoke);
            await scope.Context.SaveChangesAsync();

            // Force a deterministic CreatedAt tie-break: revoke is newer even though EventAt ties.
            await scope.Context.Database.ExecuteSqlRawAsync(
                $"UPDATE CustomerConsents SET CreatedAt = '2026-01-01T12:00:00Z' WHERE Id = '{grant.Id}';" +
                $"UPDATE CustomerConsents SET CreatedAt = '2026-01-01T12:00:01Z' WHERE Id = '{revoke.Id}';");
            scope.Context.ChangeTracker.Clear();

            var first = await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None);
            var second = await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None);

            first.Allowed.Should().BeFalse();
            second.Allowed.Should().Be(first.Allowed);
            second.ConsentId.Should().Be(first.ConsentId);
        }
    }

    [Fact(DisplayName = "T16: inactive/expired purpose denies PURPOSE_INACTIVE even with old grant")]
    public async Task T16_InactivePurpose_DeniesEvenWithOldGrant()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var purpose = await SeedPurposeAsync(scope, isActive: true);
            await sut.GrantAsync(GrantCommand(), CancellationToken.None);

            // Replace catalog with inactive same version state as lifecycle closure.
            var loaded = await scope.Context.ConsentPurposes.IgnoreQueryFilters().FirstAsync(p => p.Id == purpose.Id);
            loaded.Deactivate();
            await scope.Context.SaveChangesAsync();

            var decision = await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None);

            decision.Allowed.Should().BeFalse();
            decision.ReasonCode.Should().Be("PURPOSE_INACTIVE");
        }
    }

    [Fact(DisplayName = "T17: duplicate grant with same idempotency key does not append")]
    public async Task T17_DuplicateGrantSameKey_Idempotent()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            var first = await sut.GrantAsync(GrantCommand(idempotencyKey: "same-key"), CancellationToken.None);
            var second = await sut.GrantAsync(GrantCommand(idempotencyKey: "same-key"), CancellationToken.None);

            second.ConsentId.Should().Be(first.ConsentId);
            (await scope.Context.CustomerConsents.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        }
    }

    [Fact(DisplayName = "T18: duplicate revoke same key does not append; never-granted revoke is a no-op")]
    public async Task T18_RevokeIdempotencyAndNoop()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            var missing = await sut.RevokeAsync(
                new RevokeConsentCommand(CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: TenantA, IdempotencyKey: "noop-key"),
                CancellationToken.None);
            missing.EventType.Should().Be(ConsentLedgerEventType.Revoked);
            missing.IsPersisted.Should().BeFalse();
            (await scope.Context.CustomerConsents.IgnoreQueryFilters().CountAsync()).Should().Be(0);

            await sut.GrantAsync(GrantCommand(scopeTenantId: TenantA, idempotencyKey: "g1"), CancellationToken.None);
            var revoke1 = await sut.RevokeAsync(
                new RevokeConsentCommand(CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: TenantA, IdempotencyKey: "r1"),
                CancellationToken.None);
            var revoke2 = await sut.RevokeAsync(
                new RevokeConsentCommand(CustomerA, Purpose: ConsentPurposeKind.ProfileSharing, TenantScopeId: TenantA, IdempotencyKey: "r1"),
                CancellationToken.None);

            revoke2.ConsentId.Should().Be(revoke1.ConsentId);
            (await scope.Context.CustomerConsents.IgnoreQueryFilters().CountAsync()).Should().Be(2);
        }
    }

    [Fact(DisplayName = "T19: racing duplicate grants with same key produce one row and equivalent results")]
    public async Task T19_RacingGrantsSameKey_OneWriteWins()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            var command = GrantCommand(scopeTenantId: TenantA, idempotencyKey: "race-key");

            var results = await Task.WhenAll(
                sut.GrantAsync(command, CancellationToken.None),
                sut.GrantAsync(command, CancellationToken.None));

            results[0].ConsentId.Should().Be(results[1].ConsentId);
            (await scope.Context.CustomerConsents.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        }
    }

    [Fact(DisplayName = "T20: CheckAsync always filters CustomerId — other customer's grant never leaks")]
    public async Task T20_CustomerIsolation_OtherCustomerGrantDoesNotApply()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            await sut.GrantAsync(GrantCommand(customerId: CustomerB, scopeTenantId: null), CancellationToken.None);

            var decision = await sut.CheckAsync(CustomerA, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None);

            decision.Allowed.Should().BeFalse();
            decision.ReasonCode.Should().Be("NO_CONSENT");
        }
    }

    [Fact(DisplayName = "T21: grant and revoke enqueue exactly one outbox event each without evidence/PII")]
    public async Task T21_ConsentOutboxEvents_SameUnitOfWorkAndNoPii()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await SeedPurposeAsync(scope);
            var granted = await sut.GrantAsync(GrantCommand(idempotencyKey: "outbox-g"), CancellationToken.None);
            await sut.RevokeAsync(new RevokeConsentCommand(
                CustomerA,
                ConsentId: granted.ConsentId,
                IdempotencyKey: "outbox-r"), CancellationToken.None);

            var events = await scope.Context.OutboxMessages.IgnoreQueryFilters()
                .Where(m => m.EventType == EventTypes.ConsentGranted || m.EventType == EventTypes.ConsentRevoked)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync();

            events.Should().HaveCount(2);
            events[0].EventType.Should().Be(EventTypes.ConsentGranted);
            events[1].EventType.Should().Be(EventTypes.ConsentRevoked);
            foreach (var evt in events)
            {
                evt.EventData.Should().NotContain("device:test evidence");
                evt.EventData.Should().NotContain("evidenceReference");
                using var doc = JsonDocument.Parse(evt.EventData);
                doc.RootElement.GetProperty("customerId").GetGuid().Should().Be(CustomerA);
                doc.RootElement.GetProperty("purpose").GetString().Should().Be(nameof(ConsentPurposeKind.ProfileSharing));
                doc.RootElement.GetProperty("purposeVersion").GetInt32().Should().Be(1);
            }
        }
    }
}
