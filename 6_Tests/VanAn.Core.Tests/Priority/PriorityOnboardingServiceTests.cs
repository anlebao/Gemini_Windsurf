using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1D TDD — Priority onboarding service (T21–T34).
/// Feature-flag gate, granular required consents, minor protection, convergence
/// on retry, privacy-protective opt-out, and mode semantics.
/// </summary>
public class PriorityOnboardingServiceTests
{
    private static readonly Guid TenantA = Guid.Parse("80000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("80000000-0000-0000-0000-0000000000b2");

    private static readonly ConsentPurposeKind[] RequiredPurposes =
    {
        ConsentPurposeKind.IdentityProcessing,
        ConsentPurposeKind.Presence,
        ConsentPurposeKind.ProfileSharing
    };

    private static readonly (ConsentPurposeKind Kind, bool Required, bool Sensitive)[] Catalog =
    {
        (ConsentPurposeKind.IdentityProcessing, true, false),
        (ConsentPurposeKind.Presence, true, true),
        (ConsentPurposeKind.ProfileSharing, true, false),
        (ConsentPurposeKind.PreferenceSharing, false, true),
        (ConsentPurposeKind.CredentialSharing, false, true),
        (ConsentPurposeKind.Personalization, false, false),
        (ConsentPurposeKind.ProactiveCommunications, false, false),
        (ConsentPurposeKind.Marketing, false, false),
        (ConsentPurposeKind.Recording, false, true),
    };

    private sealed record Fixture(
        TestContextScope Scope,
        ConsentService Consents,
        SharingGrantService Sharing,
        ShopFeatureSettingsService FeatureSettings,
        PriorityOnboardingService Sut);

    private static Fixture CreateFixture()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var outbox = new OutboxRepository(scope.Context);
        var consents = new ConsentService(scope.Context, outbox, NullLogger<ConsentService>.Instance);
        var sharing = new SharingGrantService(scope.Context, outbox, NullLogger<SharingGrantService>.Instance);
        var features = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var sut = new PriorityOnboardingService(
            scope.Context, consents, sharing, features, outbox,
            NullLogger<PriorityOnboardingService>.Instance);
        return new Fixture(scope, consents, sharing, features, sut);
    }

    private static async Task SeedCatalogAsync(Fixture f)
    {
        foreach (var (kind, required, sensitive) in Catalog)
        {
            f.Scope.Context.ConsentPurposes.Add(ConsentPurpose.Create(
                kind, 1, $"Purpose {kind}", "Mô tả test", "Consent của chủ thể dữ liệu",
                isSensitive: sensitive, isRequiredForPriority: required,
                DateTime.UtcNow.AddDays(-1), effectiveTo: null, isActive: true));
        }
        await f.Scope.Context.SaveChangesAsync();
    }

    private static async Task EnableFeatureAsync(Fixture f, Guid tenantId)
    {
        var entity = new ShopFeatureSettingsEntity(new TenantId(tenantId));
        entity.UpdateToggles(
            qrTableNumber: false, kitchenWorkflow: true, voiceNote: false,
            loyaltyProgram: true, accountingSync: true, einvoiceAutoExport: false,
            priorityEnabled: true);
        f.Scope.Context.ShopFeatureSettings.Add(entity);
        await f.Scope.Context.SaveChangesAsync();
    }

    private static async Task<Customer> SeedCustomerAsync(Fixture f, Guid? tenantId = null)
    {
        var customer = new Customer(new TenantId(tenantId ?? TenantA), "Priority Onboarding", "0900000002");
        f.Scope.Context.Customers.Add(customer);
        f.Scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantId ?? TenantA), "Priority Tenant"));
        await f.Scope.Context.SaveChangesAsync();
        return customer;
    }

    private static PriorityOptInCommand OptInCommand(Guid customerId, Guid tenantId,
        IEnumerable<ConsentPurposeKind> accepted, string? key = "k1")
        => new(customerId, tenantId,
            accepted.Select(p => new PriorityConsentGrantRequest(p, Accepted: true)).ToList(),
            IdempotencyKey: key, EvidenceReference: "priority-optin-ui:v1");

    private static async Task<int> ConsentRowCount(Fixture f, Guid customerId)
        => await f.Scope.Context.CustomerConsents.IgnoreQueryFilters()
            .CountAsync(c => c.CustomerId == customerId);

    // ── T21–T24: feature gate + required purposes ────────────────────────────

    [Fact(DisplayName = "T21: feature OFF opt-in rejects, no consent rows, flags stay null")]
    public async Task T21_FeatureOff_OptInRejected()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            var customer = await SeedCustomerAsync(f); // feature flag NOT enabled

            var act = () => f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);

            var ex = await act.Should().ThrowAsync<PriorityOnboardingException>();
            ex.Which.Code.Should().Be("priority_feature_disabled");

            (await ConsentRowCount(f, customer.Id)).Should().Be(0);
            var reloaded = await f.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
            reloaded.PriorityEnabled.Should().NotBe(true);
        }
    }

    [Fact(DisplayName = "T22: feature ON + all required toggles → opt-in grants consents and sets flags")]
    public async Task T22_FeatureOn_OptInSuccess()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            var status = await f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes.Concat(new[] { ConsentPurposeKind.Personalization })),
                CancellationToken.None);

            status.PriorityEnabled.Should().BeTrue();
            status.PriorityMode.Should().BeTrue();

            var rows = await f.Scope.Context.CustomerConsents.IgnoreQueryFilters()
                .Where(c => c.CustomerId == customer.Id).ToListAsync();
            rows.Should().HaveCount(4);
            rows.Select(r => r.Purpose).Should().BeEquivalentTo(
                RequiredPurposes.Concat(new[] { ConsentPurposeKind.Personalization }));
            rows.Should().OnlyContain(r => r.EventType == ConsentLedgerEventType.Granted
                && r.ScopeTenantId == null
                && r.Source == ConsentSource.PriorityOptIn
                && r.PurposeVersion == 1);

            var reloaded = await f.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
            reloaded.PriorityEnabled.Should().BeTrue();
            reloaded.PriorityMode.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "T23: pre-existing required consents are not duplicated on opt-in")]
    public async Task T23_PreGrantedConsents_NotDuplicated()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            // Customer already granted all required purposes earlier (e.g. via consent endpoint).
            foreach (var p in RequiredPurposes)
                await f.Consents.GrantAsync(new GrantConsentCommand(customer.Id, p), CancellationToken.None);
            var before = await ConsentRowCount(f, customer.Id);

            var status = await f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, Enumerable.Empty<ConsentPurposeKind>()),
                CancellationToken.None);

            status.PriorityEnabled.Should().BeTrue("existing required consents satisfy opt-in");
            (await ConsentRowCount(f, customer.Id)).Should().Be(before, "no duplicate consent rows");
        }
    }

    [Fact(DisplayName = "T24: missing one required toggle → missing_required_consents, nothing written")]
    public async Task T24_MissingRequired_NoWrites()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            var act = () => f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA,
                    new[] { ConsentPurposeKind.IdentityProcessing, ConsentPurposeKind.Presence }), // missing ProfileSharing
                CancellationToken.None);

            var ex = await act.Should().ThrowAsync<PriorityOnboardingException>();
            ex.Which.Code.Should().Be("missing_required_consents");
            ex.Which.MissingPurposes.Should().Contain(nameof(ConsentPurposeKind.ProfileSharing));

            (await ConsentRowCount(f, customer.Id)).Should().Be(0);
            (await f.Scope.Context.OutboxMessages.IgnoreQueryFilters().CountAsync()).Should().Be(0);
            var reloaded = await f.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
            reloaded.PriorityEnabled.Should().NotBe(true);
        }
    }

    [Fact(DisplayName = "T25: Marketing/Recording are never implicitly granted")]
    public async Task T25_NoImplicitMarketingGrant()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            await f.Sut.OptInAsync(OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);

            var rows = await f.Scope.Context.CustomerConsents.IgnoreQueryFilters()
                .Where(c => c.CustomerId == customer.Id).ToListAsync();
            rows.Select(r => r.Purpose).Should().NotContain(ConsentPurposeKind.Marketing);
            rows.Select(r => r.Purpose).Should().NotContain(ConsentPurposeKind.Recording);

            var check = await f.Consents.CheckAsync(customer.Id, ConsentPurposeKind.Marketing, TenantA, CancellationToken.None);
            check.Allowed.Should().BeFalse();
        }
    }

    // ── T26–T28: minor protection + convergence ─────────────────────────────

    [Fact(DisplayName = "T26: MinorRestricted customer cannot opt-in or turn mode ON")]
    public async Task T26_MinorRestricted_Blocked()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            customer.ApplyMinorRestriction();
            await f.Scope.Context.SaveChangesAsync();

            var optIn = () => f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);
            (await optIn.Should().ThrowAsync<PriorityOnboardingException>())
                .Which.Code.Should().Be("minor_restricted");

            var mode = () => f.Sut.SetModeAsync(customer.Id, TenantA, true, null, CancellationToken.None);
            (await mode.Should().ThrowAsync<PriorityOnboardingException>())
                .Which.Code.Should().Be("minor_restricted");
        }
    }

    [Fact(DisplayName = "T27: birthday <16 is evaluated at opt-in even when flag was never backfilled")]
    public async Task T27_BirthdayMinor_EvaluatedAtOptIn()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            customer.SetBirthday(DateTime.UtcNow.Date.AddYears(-14)); // triggers ApplyMinorRestriction in domain
            await f.Scope.Context.SaveChangesAsync();
            // Simulate a legacy row whose flag was never backfilled: reset column to NULL directly.
            await f.Scope.Context.Database.ExecuteSqlRawAsync(
                "UPDATE Customers SET MinorRestricted = NULL WHERE Id = {0}", customer.Id);
            f.Scope.Context.ChangeTracker.Clear();

            var act = () => f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);
            (await act.Should().ThrowAsync<PriorityOnboardingException>())
                .Which.Code.Should().Be("minor_restricted");

            var reloaded = await f.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
            reloaded.MinorRestricted.Should().BeTrue("opt-in evaluation must persist the protection");
            reloaded.PriorityEnabled.Should().NotBe(true);
        }
    }

    [Fact(DisplayName = "T28: retry opt-in with same idempotency key converges without duplicate consents")]
    public async Task T28_RetrySameKey_Converges()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            // Simulate partial first attempt: required consents already written with
            // derived keys "{key}:{purpose}" before the crash.
            foreach (var p in RequiredPurposes)
                await f.Consents.GrantAsync(new GrantConsentCommand(
                    customer.Id, p, Source: ConsentSource.PriorityOptIn,
                    IdempotencyKey: $"retry-1:{p}"), CancellationToken.None);

            var status = await f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes, key: "retry-1"),
                CancellationToken.None);

            status.PriorityEnabled.Should().BeTrue();
            (await ConsentRowCount(f, customer.Id)).Should().Be(3, "derived keys replay — no duplicates");

            // Full retry after success also converges.
            var again = await f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes, key: "retry-1"),
                CancellationToken.None);
            again.PriorityEnabled.Should().BeTrue();
            (await ConsentRowCount(f, customer.Id)).Should().Be(3);
        }
    }

    // ── T29–T30: mode semantics ─────────────────────────────────────────────

    [Fact(DisplayName = "T29: mode OFF→ON requires PriorityEnabled; OFF is always idempotent")]
    public async Task T29_ModeToggle_RequiresEnabled()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            // Mode ON before opt-in → reject.
            var early = () => f.Sut.SetModeAsync(customer.Id, TenantA, true, null, CancellationToken.None);
            (await early.Should().ThrowAsync<PriorityOnboardingException>())
                .Which.Code.Should().Be("priority_not_enabled");

            var status = await f.Sut.OptInAsync(
                OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);
            status.PriorityMode.Should().BeTrue();

            var off = await f.Sut.SetModeAsync(customer.Id, TenantA, false, "m-off", CancellationToken.None);
            off.PriorityMode.Should().BeFalse();
            off.PriorityEnabled.Should().BeTrue("mode pause does NOT withdraw program consent");

            var on = await f.Sut.SetModeAsync(customer.Id, TenantA, true, "m-on", CancellationToken.None);
            on.PriorityMode.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "T30: mode ON after revoking a required consent is rejected")]
    public async Task T30_ModeOn_RevokedConsent_Rejected()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            await f.Sut.OptInAsync(OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);
            await f.Sut.SetModeAsync(customer.Id, TenantA, false, null, CancellationToken.None);

            await f.Consents.RevokeAsync(new RevokeConsentCommand(
                customer.Id, Purpose: ConsentPurposeKind.Presence, TenantScopeId: null), CancellationToken.None);

            var act = () => f.Sut.SetModeAsync(customer.Id, TenantA, true, null, CancellationToken.None);
            (await act.Should().ThrowAsync<PriorityOnboardingException>())
                .Which.Code.Should().Be("missing_required_consents");
        }
    }

    // ── T31–T34: opt-out semantics ──────────────────────────────────────────

    [Fact(DisplayName = "T31: opt-out disables flags immediately, revokes active sharing grants and non-identity purpose consents")]
    public async Task T31_OptOut_RevokesAll()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            await f.Sut.OptInAsync(OptInCommand(
                customer.Id, TenantA,
                RequiredPurposes.Concat(new[] { ConsentPurposeKind.Marketing })), CancellationToken.None);

            f.Scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantB), "Priority Tenant B"));
            await f.Scope.Context.SaveChangesAsync();
            var grant = await f.Sharing.CreateOrReactivateAsync(new CreateSharingGrantCommand(
                customer.Id, TenantB, SharingDataCategory.BasicProfile), CancellationToken.None);

            var status = await f.Sut.OptOutAsync(
                new PriorityOptOutCommand(customer.Id, TenantA, Reason: "test", IdempotencyKey: "out-1"),
                CancellationToken.None);

            status.PriorityEnabled.Should().BeFalse();
            status.PriorityMode.Should().BeFalse();

            var grants = await f.Sharing.ListForCustomerAsync(customer.Id, CancellationToken.None);
            grants.Should().OnlyContain(g => g.Status == SharingGrantStatus.Revoked);

            // Non-identity purposes got append-only revoke rows.
            var marketing = await f.Consents.CheckAsync(customer.Id, ConsentPurposeKind.Marketing, TenantA, CancellationToken.None);
            marketing.Allowed.Should().BeFalse();
            var profile = await f.Consents.CheckAsync(customer.Id, ConsentPurposeKind.ProfileSharing, TenantA, CancellationToken.None);
            profile.Allowed.Should().BeFalse();
        }
    }

    [Fact(DisplayName = "T32: opt-out never revokes IdentityProcessing")]
    public async Task T32_OptOut_KeepsIdentityProcessing()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            await f.Sut.OptInAsync(OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);

            await f.Sut.OptOutAsync(new PriorityOptOutCommand(customer.Id, TenantA), CancellationToken.None);

            var identity = await f.Consents.CheckAsync(customer.Id, ConsentPurposeKind.IdentityProcessing, TenantA, CancellationToken.None);
            identity.Allowed.Should().BeTrue("IdentityProcessing is a legal basis — never revoked by opt-out");
        }
    }

    [Fact(DisplayName = "T33: opt-out is idempotent across retries with the same key")]
    public async Task T33_OptOut_Idempotent()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            await f.Sut.OptInAsync(OptInCommand(
                customer.Id, TenantA,
                RequiredPurposes.Concat(new[] { ConsentPurposeKind.Marketing })), CancellationToken.None);
            var afterOptIn = await ConsentRowCount(f, customer.Id);

            await f.Sut.OptOutAsync(new PriorityOptOutCommand(customer.Id, TenantA, IdempotencyKey: "idem-out"), CancellationToken.None);
            var afterFirst = await ConsentRowCount(f, customer.Id);
            afterFirst.Should().BeGreaterThan(afterOptIn, "revoke rows appended");

            await f.Sut.OptOutAsync(new PriorityOptOutCommand(customer.Id, TenantA, IdempotencyKey: "idem-out"), CancellationToken.None);
            (await ConsentRowCount(f, customer.Id)).Should().Be(afterFirst, "second call with same key appends nothing");
        }
    }

    [Fact(DisplayName = "T34: opt-out and mode OFF still work while the tenant feature flag is OFF")]
    public async Task T34_FeatureOff_OptOutAllowed()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            var customer = await SeedCustomerAsync(f); // flag never enabled for TenantA

            var optOut = await f.Sut.OptOutAsync(
                new PriorityOptOutCommand(customer.Id, TenantA), CancellationToken.None);
            optOut.PriorityEnabled.Should().BeFalse();

            var mode = await f.Sut.SetModeAsync(customer.Id, TenantA, false, null, CancellationToken.None);
            mode.PriorityMode.Should().BeFalse();
        }
    }

    [Fact(DisplayName = "T22b: GetStatus reports featureEnabled + purposes + missingRequiredPurposes")]
    public async Task T22b_GetStatus_PositiveData()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);

            var status = await f.Sut.GetStatusAsync(customer.Id, TenantA, CancellationToken.None);

            status.FeatureEnabled.Should().BeTrue();
            status.CustomerId.Should().Be(customer.Id);
            status.Purposes.Should().HaveCount(9);
            status.Purposes.Should().Contain(p => p.Purpose == nameof(ConsentPurposeKind.Presence) && p.Required && p.Sensitive);
            status.MissingRequiredPurposes.Should().BeEquivalentTo(
                RequiredPurposes.Select(p => p.ToString()));
        }
    }

    [Fact(DisplayName = "T21b: feature OFF status still returns with featureEnabled=false (no throw)")]
    public async Task T21b_FeatureOff_StatusNoThrow()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            var customer = await SeedCustomerAsync(f);

            var status = await f.Sut.GetStatusAsync(customer.Id, TenantA, CancellationToken.None);

            status.FeatureEnabled.Should().BeFalse();
            status.PriorityEnabled.Should().BeFalse();
        }
    }

    // ── PR2F (SRS AC-04/§7.3): mode OFF → PriorityModeOff outbox event ───────

    [Fact(DisplayName = "PR2F-T8: SetModeAsync(false) enqueues PriorityModeOff outbox event with customerId+tenantId")]
    public async Task PR2F_T8_ModeOff_Enqueues_PriorityModeOff()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            await f.Sut.OptInAsync(OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);

            var before = await f.Scope.Context.OutboxMessages.IgnoreQueryFilters()
                .CountAsync(m => m.EventType == EventTypes.PriorityModeOff);

            var status = await f.Sut.SetModeAsync(customer.Id, TenantA, false, null, CancellationToken.None);
            status.PriorityMode.Should().BeFalse();

            var rows = await f.Scope.Context.OutboxMessages.IgnoreQueryFilters()
                .Where(m => m.EventType == EventTypes.PriorityModeOff).ToListAsync();
            rows.Should().HaveCount(before + 1);
            var payload = System.Text.Json.JsonDocument.Parse(rows.Last().EventData).RootElement;
            payload.GetProperty("customerId").GetGuid().Should().Be(customer.Id);
            payload.GetProperty("tenantId").GetGuid().Should().Be(TenantA);
        }
    }

    [Fact(DisplayName = "PR2F-T9: SetModeAsync(true) does NOT enqueue PriorityModeOff")]
    public async Task PR2F_T9_ModeOn_No_Event()
    {
        var f = CreateFixture();
        using (f.Scope)
        {
            await SeedCatalogAsync(f);
            await EnableFeatureAsync(f, TenantA);
            var customer = await SeedCustomerAsync(f);
            await f.Sut.OptInAsync(OptInCommand(customer.Id, TenantA, RequiredPurposes), CancellationToken.None);
            await f.Sut.SetModeAsync(customer.Id, TenantA, false, null, CancellationToken.None);
            await f.Sut.SetModeAsync(customer.Id, TenantA, true, null, CancellationToken.None);

            var rows = await f.Scope.Context.OutboxMessages.IgnoreQueryFilters()
                .Where(m => m.EventType == EventTypes.PriorityModeOff).ToListAsync();
            rows.Should().HaveCount(1, "only the mode-OFF call enqueues the session-close trigger");
        }
    }
}
