using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services.Priority;
using VanAn.Integration.Tests.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR1B TDD T11–T16 + T25–T32 — internal shared-profile endpoint against the real Gateway
/// host with SQLite. Covers field minimization/redaction (raw JSON), auth (InternalApiKey),
/// tenant isolation, no-store headers, VisitHistory purpose contract, and legacy endpoint
/// regression (forwarding behavior must be untouched).
/// </summary>
[Trait("Category", "Integration")]
public class PrioritySharedProfileEndpointTests
{
    private const string InternalKey = "pr1b-test-internal-key";
    private const string LegacyMarker = "legacy-passthrough-ok";

    private static readonly Guid TenantA = Guid.Parse("61000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("61000000-0000-0000-0000-0000000000b2");

    // ── Harness ──────────────────────────────────────────────────────────────

    private sealed class EnforcementCallRecorder
    {
        public int BuildProfileCalls;
        public bool ForceUnavailable;
    }

    private sealed class SpyEnforcementService(IPriorityConsentEnforcementService inner, EnforcementCallRecorder recorder)
        : IPriorityConsentEnforcementService
    {
        public Task<PriorityAccessDecision> CheckAccessAsync(Guid customerId, Guid accessorTenantId, ConsentPurposeKind purpose, SharingDataCategory category, CancellationToken ct)
        {
            recorder.BuildProfileCalls++; // any service touch counts as "DB was queried" for guard tests
            return inner.CheckAccessAsync(customerId, accessorTenantId, purpose, category, ct);
        }

        public Task<SharedCustomerProfileResult> BuildSharedProfileAsync(Guid customerId, Guid accessorTenantId, IReadOnlyCollection<SharingDataCategory> requestedCategories, ConsentPurposeKind? visitHistoryPurpose, CancellationToken ct, Guid? actorUserId = null)
        {
            recorder.BuildProfileCalls++;
            if (recorder.ForceUnavailable)
            {
                return Task.FromResult(new SharedCustomerProfileResult(
                    SharedProfileStatus.Unavailable, null,
                    Array.Empty<SharingDataCategory>(), Array.Empty<SharingDataCategory>(),
                    Array.Empty<PriorityAccessDecision>()));
            }
            return inner.BuildSharedProfileAsync(customerId, accessorTenantId, requestedCategories, visitHistoryPurpose, ct, actorUserId);
        }

        public void InvalidateCustomer(Guid customerId) => inner.InvalidateCustomer(customerId);
    }

    private sealed class StubShopErpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { marker = LegacyMarker }),
                    Encoding.UTF8, "application/json")
            });
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler = new StubShopErpHandler();
        public HttpClient CreateClient(string name)
            => new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://shoperp.test") };
    }

    private sealed class SharedProfileFactory : GatewayWebApplicationFactory
    {
        public EnforcementCallRecorder Recorder { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["InternalLoyalty:ApiKey"] = InternalKey
                });
            });
            builder.ConfigureServices(services =>
            {
                // T29/T30: canned ShopERP upstream — proves legacy forwarding is untouched by PR1B.
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new StubHttpClientFactory());

                services.AddSingleton(Recorder);
                services.AddScoped<PriorityConsentEnforcementService>();
                services.RemoveAll<IPriorityConsentEnforcementService>();
                services.AddScoped<IPriorityConsentEnforcementService>(sp =>
                    new SpyEnforcementService(sp.GetRequiredService<PriorityConsentEnforcementService>(), Recorder));
            });
        }
    }

    private static HttpClient InternalClient(SharedProfileFactory factory, string? key = InternalKey)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        if (key is not null)
            client.DefaultRequestHeaders.Add("X-Internal-Api-Key", key);
        return client;
    }

    private sealed class SeedResult
    {
        public required Guid CustomerId;
        public Guid? HiddenNameCustomerId;
    }

    /// <summary>Seeds purposes, tenants, and (optionally) a customer + consent + grants.</summary>
    private static async Task<SeedResult> SeedAsync(
        SharedProfileFactory factory,
        Guid? grantTenantId = null,
        SharingDataCategory[]? grantCategories = null,
        ConsentPurposeKind[]? consentPurposes = null,
        bool withCustomer = true,
        bool displayableName = true)
    {
        _ = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var consentSvc = scope.ServiceProvider.GetRequiredService<IConsentService>();
        var grantSvc = scope.ServiceProvider.GetRequiredService<ISharingGrantService>();

        foreach (var kind in new[] { ConsentPurposeKind.ProfileSharing, ConsentPurposeKind.Presence, ConsentPurposeKind.PreferenceSharing })
        {
            db.ConsentPurposes.Add(ConsentPurpose.Create(
                kind, 1, $"Purpose {kind}", "Test purpose", "Consent",
                isSensitive: false, isRequiredForPriority: false,
                DateTime.UtcNow.AddDays(-1), effectiveTo: null, isActive: true));
        }
        db.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantA), "Priority Tenant A"));
        db.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantB), "Priority Tenant B"));

        var customer = new Customer(new TenantId(TenantA), "Lê Thị Mai", "0909888777", "mai.le@test.vn");
        if (displayableName)
            customer.SetPreferredName("Mai", "chị", CustomerNameSource.Customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var customerId = customer.Id;
        foreach (var purpose in consentPurposes ?? new[] { ConsentPurposeKind.ProfileSharing })
        {
            await consentSvc.GrantAsync(new GrantConsentCommand(
                customerId, purpose, null, ConsentSource.Api, null, $"ep-{purpose}-{Guid.NewGuid():N}", null), CancellationToken.None);
        }
        if (grantTenantId.HasValue)
        {
            foreach (var category in grantCategories ?? new[] { SharingDataCategory.BasicProfile })
            {
                await grantSvc.CreateOrReactivateAsync(new CreateSharingGrantCommand(
                    customerId, grantTenantId.Value, category, null, ConsentSource.Api, $"eg-{category}-{Guid.NewGuid():N}"), CancellationToken.None);
            }
        }
        return new SeedResult { CustomerId = customerId };
    }

    private static string SharedProfileUrl(Guid customerId, Guid tenantId, string categories, string? visitHistoryPurpose = null)
        => $"/api/internal/priority/shared-profile?customerId={customerId}&accessorTenantId={tenantId}&categories={categories}"
           + (visitHistoryPurpose is null ? "" : $"&visitHistoryPurpose={visitHistoryPurpose}");

    private static void AssertNoStore(HttpResponseMessage response)
        => response.Headers.CacheControl?.ToString().Should().Contain("no-store");

    // ── T25 / T26: auth + validation guards ─────────────────────────────────

    [Fact(DisplayName = "T25: missing/wrong internal API key → 401, no profile data")]
    public async Task T25_NoOrWrongKey_Unauthorized()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile });
        var url = SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile");

        var noKey = await InternalClient(factory, key: null).GetAsync(url);
        noKey.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await noKey.Content.ReadAsStringAsync()).Should().NotContain("Lê Thị Mai");

        var wrongKey = await InternalClient(factory, "wrong-key").GetAsync(url);
        wrongKey.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact(DisplayName = "T26: missing/malformed accessorTenantId → 400 without touching the service")]
    public async Task T26_MalformedTenant_BadRequestNoDb()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory);
        var client = InternalClient(factory);

        var missing = await client.GetAsync($"/api/internal/priority/shared-profile?customerId={seed.CustomerId}&categories=BasicProfile");
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var malformed = await client.GetAsync($"/api/internal/priority/shared-profile?customerId={seed.CustomerId}&accessorTenantId=not-a-guid&categories=BasicProfile");
        malformed.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var missingCustomer = await client.GetAsync($"/api/internal/priority/shared-profile?accessorTenantId={TenantA}&categories=BasicProfile");
        missingCustomer.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        factory.Recorder.BuildProfileCalls.Should().Be(0, "validation failures must never reach the enforcement service");
    }

    // ── T11–T16: field minimization / redaction / headers ───────────────────

    [Fact(DisplayName = "T11: BasicProfile only → name/tier visible, no phone/email; preferredName gated by CanDisplayPreferredName")]
    public async Task T11_BasicProfile_FieldMinimization()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile });
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertNoStore(response);

        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("Lê Thị Mai");
        raw.Should().Contain("Bronze");
        raw.Should().Contain("Mai", "NameSource=Customer → CanDisplayPreferredName=true");
        raw.Should().NotContain("0909888777");
        raw.Should().NotContain("mai.le@test.vn");
    }

    [Fact(DisplayName = "T11b: customer without display permission → preferredName/salutation omitted")]
    public async Task T11b_PreferredNameOmitted_WhenNotDisplayable()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile }, displayableName: false);
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("Lê Thị Mai");
        raw.Should().NotContain("preferredName");
        raw.Should().NotContain("salutation");
    }

    [Fact(DisplayName = "T12: ContactInfo granted → decrypted phone/email in payload")]
    public async Task T12_ContactInfo_PlaintextAfterEncryptionRoundtrip()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile, SharingDataCategory.ContactInfo });
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile,ContactInfo"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("0909888777");
        raw.Should().Contain("mai.le@test.vn");
    }

    [Fact(DisplayName = "T13: LoyaltySummary granted → points/tier; no contact leak")]
    public async Task T13_LoyaltySummary_NoContactLeak()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.LoyaltySummary });
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "LoyaltySummary"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("loyaltySummary");
        raw.Should().Contain("Bronze");
        raw.Should().NotContain("0909888777");
        raw.Should().NotContain("mai.le@test.vn");
    }

    [Fact(DisplayName = "T14: mixed request — denied category in redactedCategories, allowed in allowedCategories")]
    public async Task T14_PartialAccess_RedactionMetadata()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile });
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile,ContactInfo"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("allowedCategories").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(new[] { "BasicProfile" });
        json.GetProperty("redactedCategories").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(new[] { "ContactInfo" });
        (await response.Content.ReadAsStringAsync()).Should().NotContain("0909888777");
    }

    [Fact(DisplayName = "T15: all denied → generic 404 not_shared, no customerId/PII in body")]
    public async Task T15_AllDenied_Generic404()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory); // consent only — no grants
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile,ContactInfo"));
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        AssertNoStore(response);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("not_shared");
        raw.Should().NotContain(seed.CustomerId.ToString());
        raw.Should().NotContain("Lê Thị Mai");
        raw.Should().NotContain("0909888777");
    }

    [Fact(DisplayName = "T16: Cache-Control no-store on 200, 404 and 503")]
    public async Task T16_NoStoreHeader_OnEveryOutcome()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile });
        var client = InternalClient(factory);

        var ok = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile"));
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertNoStore(ok);

        var notShared = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantB, "BasicProfile"));
        notShared.StatusCode.Should().Be(HttpStatusCode.NotFound);
        AssertNoStore(notShared);

        factory.Recorder.ForceUnavailable = true;
        var unavailable = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "BasicProfile"));
        unavailable.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await unavailable.Content.ReadAsStringAsync()).Should().Contain("consent_check_unavailable");
        AssertNoStore(unavailable);
    }

    // ── T27: tenant isolation ───────────────────────────────────────────────

    [Fact(DisplayName = "T27: grant scoped to tenant A → accessor tenant B gets generic 404")]
    public async Task T27_TenantIsolation_Generic404()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(factory, TenantA, new[] { SharingDataCategory.BasicProfile });
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantB, "BasicProfile"));
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("not_shared");
        raw.Should().NotContain("Lê Thị Mai");
    }

    // ── T29 / T30: legacy regression guards ─────────────────────────────────

    [Fact(DisplayName = "T29: legacy GET /api/customer-context/me and /api/customers/me forward unchanged")]
    public async Task T29_LegacyGetEndpoints_Unchanged()
    {
        await using var factory = new SharedProfileFactory();
        await SeedAsync(factory);
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var context = await client.GetAsync("/api/customer-context/me");
        context.StatusCode.Should().Be(HttpStatusCode.OK);
        (await context.Content.ReadAsStringAsync()).Should().Contain(LegacyMarker);

        var customers = await client.GetAsync("/api/customers/me");
        customers.StatusCode.Should().Be(HttpStatusCode.OK);
        (await customers.Content.ReadAsStringAsync()).Should().Contain(LegacyMarker);
    }

    [Fact(DisplayName = "T30: legacy POST /api/customer-context/me/check-in is not blocked by enforcement")]
    public async Task T30_LegacyCheckIn_NotBlocked()
    {
        await using var factory = new SharedProfileFactory();
        await SeedAsync(factory);
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.PostAsync("/api/customer-context/me/check-in",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(LegacyMarker);
    }

    // ── T31 / T32: allowedCategories authority + VisitHistory purpose ───────

    [Fact(DisplayName = "T31: allowedCategories exact-set — no inference from payload sections")]
    public async Task T31_AllowedCategories_ExactSet()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(
            factory,
            TenantA,
            grantCategories: new[] { SharingDataCategory.BasicProfile, SharingDataCategory.VisitHistory, SharingDataCategory.LoyaltySummary },
            consentPurposes: new[] { ConsentPurposeKind.ProfileSharing, ConsentPurposeKind.Presence });
        var client = InternalClient(factory);

        var response = await client.GetAsync(SharedProfileUrl(
            seed.CustomerId, TenantA,
            "BasicProfile,Preferences,VisitHistory,LoyaltySummary",
            visitHistoryPurpose: "Presence"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("allowedCategories").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(new[] { "BasicProfile", "VisitHistory", "LoyaltySummary" });
        json.GetProperty("redactedCategories").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(new[] { "Preferences" });
        // VisitHistory allowed but has no phase-1 payload section — caller must trust metadata.
        json.TryGetProperty("visitHistory", out _).Should().BeFalse();
        json.TryGetProperty("basicProfile", out _).Should().BeTrue();
    }

    [Fact(DisplayName = "T32: VisitHistory requires explicit visitHistoryPurpose (Presence/ProfileSharing only)")]
    public async Task T32_VisitHistoryPurpose_Required()
    {
        await using var factory = new SharedProfileFactory();
        var seed = await SeedAsync(
            factory,
            TenantA,
            grantCategories: new[] { SharingDataCategory.VisitHistory },
            consentPurposes: new[] { ConsentPurposeKind.Presence, ConsentPurposeKind.ProfileSharing });
        var client = InternalClient(factory);

        var missing = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "VisitHistory"));
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var invalid = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "VisitHistory", visitHistoryPurpose: "Marketing"));
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var ok = await client.GetAsync(SharedProfileUrl(seed.CustomerId, TenantA, "VisitHistory", visitHistoryPurpose: "Presence"));
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await ok.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("allowedCategories").EnumerateArray().Select(e => e.GetString())
            .Should().Contain("VisitHistory");
    }
}
