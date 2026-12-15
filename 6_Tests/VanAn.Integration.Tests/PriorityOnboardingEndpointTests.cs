using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.Integration.Tests.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR1D TDD T35–T38 — customer-facing priority onboarding endpoints on the real
/// Gateway host + SQLite relational DB. X-Customer-Token boundary is the only
/// identity source; customerId can never come from body/path.
/// </summary>
[Trait("Category", "Integration")]
public class PriorityOnboardingEndpointTests
{
    private static readonly Guid TenantA = Guid.Parse("62000000-0000-0000-0000-0000000000a1");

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

    private sealed class OnboardingFactory : GatewayWebApplicationFactory
    {
        /// <summary>token → customerId map driven by each test's seeded customer rows.</summary>
        public ConcurrentDictionary<string, Guid> TokenCustomers { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new TokenHttpClientFactory(TokenCustomers));
            });
        }
    }

    private sealed class TokenHttpClientFactory(ConcurrentDictionary<string, Guid> tokenMap) : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler = new TokenValidationHandler(tokenMap);
        public HttpClient CreateClient(string name)
            => new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://shoperp.test") };
    }

    private sealed class TokenValidationHandler(ConcurrentDictionary<string, Guid> tokenMap) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = request.Headers.TryGetValues("X-Customer-Token", out var values)
                ? values.FirstOrDefault()
                : null;

            if (token is null || !tokenMap.TryGetValue(token, out var customerId) || customerId == Guid.Empty)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { customerId }),
                    Encoding.UTF8,
                    "application/json")
            });
        }
    }

    private static async Task<Guid> SeedAsync(OnboardingFactory factory, bool featureEnabled = true)
    {
        _ = factory.CreateClient(); // force host + schema
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

        foreach (var (kind, required, sensitive) in Catalog)
        {
            db.ConsentPurposes.Add(ConsentPurpose.Create(
                kind, 1, $"Purpose {kind}", "Test purpose", "Consent",
                isSensitive: sensitive, isRequiredForPriority: required,
                DateTime.UtcNow.AddDays(-1), effectiveTo: null, isActive: true));
        }
        db.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantA), "Priority Endpoint Tenant"));

        var settings = new ShopFeatureSettingsEntity(new TenantId(TenantA));
        settings.UpdateToggles(
            qrTableNumber: false, kitchenWorkflow: true, voiceNote: false,
            loyaltyProgram: true, accountingSync: true, einvoiceAutoExport: false,
            priorityEnabled: featureEnabled);
        db.ShopFeatureSettings.Add(settings);

        var customer = new Customer(new TenantId(TenantA), "Endpoint Priority", "0900000003");
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private static HttpClient CustomerClient(OnboardingFactory factory, string token)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add("X-Customer-Token", token);
        return client;
    }

    // ── T35: token boundary ──────────────────────────────────────────────────

    [Fact(DisplayName = "T35: missing/invalid X-Customer-Token → 401 on all four endpoints")]
    public async Task T35_NoToken_401OnAllEndpoints()
    {
        await using var factory = new OnboardingFactory();
        await SeedAsync(factory);
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        (await client.GetAsync($"/api/v1/priority/me?tenantId={TenantA}"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/priority/opt-in", new { tenantId = TenantA }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/priority/opt-out", new { }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/priority/mode", new { tenantId = TenantA, enabled = false }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var bad = CustomerClient(factory, "unknown-token");
        (await bad.GetAsync($"/api/v1/priority/me?tenantId={TenantA}"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── T36: customerId from token only ──────────────────────────────────────

    [Fact(DisplayName = "T36: consent rows are written only for the token's customer — never body-supplied ids")]
    public async Task T36_CustomerIdFromToken_OnlyTokenCustomerAffected()
    {
        await using var factory = new OnboardingFactory();
        var customerId = await SeedAsync(factory);
        factory.TokenCustomers["token-a"] = customerId;
        factory.TokenCustomers["token-b"] = Guid.NewGuid(); // a different (unseeded) customer

        var clientA = CustomerClient(factory, "token-a");
        var response = await clientA.PostAsJsonAsync("/api/v1/priority/opt-in", new
        {
            tenantId = TenantA,
            customerId = Guid.NewGuid(), // must be ignored — identity comes from the token
            grants = new[]
            {
                new { purpose = "IdentityProcessing", accepted = true },
                new { purpose = "Presence", accepted = true },
                new { purpose = "ProfileSharing", accepted = true },
            },
            idempotencyKey = "ep-opt-in-1"
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("customerId").GetGuid().Should().Be(customerId);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var rows = await db.CustomerConsents.IgnoreQueryFilters().ToListAsync();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(r => r.CustomerId == customerId);
    }

    // ── T37: tenantId validation ─────────────────────────────────────────────

    [Fact(DisplayName = "T37: missing/malformed tenantId → 400 on status/opt-in/mode")]
    public async Task T37_TenantIdValidation_400()
    {
        await using var factory = new OnboardingFactory();
        var customerId = await SeedAsync(factory);
        factory.TokenCustomers["token-a"] = customerId;
        var client = CustomerClient(factory, "token-a");

        (await client.GetAsync("/api/v1/priority/me"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/v1/priority/me?tenantId=not-a-guid"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/api/v1/priority/me?tenantId={Guid.Empty}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await client.PostAsJsonAsync("/api/v1/priority/opt-in", new { grants = Array.Empty<object>() }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/v1/priority/mode", new { enabled = true }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── T38: status positive data ────────────────────────────────────────────

    [Fact(DisplayName = "T38: GET /me returns featureEnabled + missingRequiredPurposes positive data")]
    public async Task T38_GetStatus_PositiveData()
    {
        await using var factory = new OnboardingFactory();
        var customerId = await SeedAsync(factory);
        factory.TokenCustomers["token-a"] = customerId;
        var client = CustomerClient(factory, "token-a");

        var response = await client.GetAsync($"/api/v1/priority/me?tenantId={TenantA}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("featureEnabled").GetBoolean().Should().BeTrue();
        json.GetProperty("customerId").GetGuid().Should().Be(customerId);
        json.GetProperty("priorityEnabled").GetBoolean().Should().BeFalse();
        json.GetProperty("purposes").GetArrayLength().Should().Be(9);
        json.GetProperty("missingRequiredPurposes").GetArrayLength().Should().Be(3);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().NotContain("0900000003", "no contact PII in the status payload");
    }

    [Fact(DisplayName = "T38b: feature OFF → status featureEnabled=false; opt-in rejected without writes")]
    public async Task T38b_FeatureOff_StatusAndReject()
    {
        await using var factory = new OnboardingFactory();
        var customerId = await SeedAsync(factory, featureEnabled: false);
        factory.TokenCustomers["token-a"] = customerId;
        var client = CustomerClient(factory, "token-a");

        var status = await client.GetAsync($"/api/v1/priority/me?tenantId={TenantA}");
        status.StatusCode.Should().Be(HttpStatusCode.OK);
        (await status.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("featureEnabled").GetBoolean().Should().BeFalse();

        var optIn = await client.PostAsJsonAsync("/api/v1/priority/opt-in", new
        {
            tenantId = TenantA,
            grants = new[]
            {
                new { purpose = "IdentityProcessing", accepted = true },
                new { purpose = "Presence", accepted = true },
                new { purpose = "ProfileSharing", accepted = true },
            }
        });
        optIn.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Conflict);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        (await db.CustomerConsents.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "T38c: opt-in happy path via endpoint → flags on; opt-out → flags off, identity kept")]
    public async Task T38c_OptInOut_EndpointFlow()
    {
        await using var factory = new OnboardingFactory();
        var customerId = await SeedAsync(factory);
        factory.TokenCustomers["token-a"] = customerId;
        var client = CustomerClient(factory, "token-a");

        var optIn = await client.PostAsJsonAsync("/api/v1/priority/opt-in", new
        {
            tenantId = TenantA,
            grants = new[]
            {
                new { purpose = "IdentityProcessing", accepted = true },
                new { purpose = "Presence", accepted = true },
                new { purpose = "ProfileSharing", accepted = true },
                new { purpose = "Marketing", accepted = true },
            },
            idempotencyKey = "ep-flow-1"
        });
        optIn.StatusCode.Should().Be(HttpStatusCode.OK);
        var optInJson = await optIn.Content.ReadFromJsonAsync<JsonElement>();
        optInJson.GetProperty("priorityEnabled").GetBoolean().Should().BeTrue();
        optInJson.GetProperty("priorityMode").GetBoolean().Should().BeTrue();

        var optOut = await client.PostAsJsonAsync("/api/v1/priority/opt-out", new
        {
            tenantId = TenantA,
            idempotencyKey = "ep-out-1"
        });
        optOut.StatusCode.Should().Be(HttpStatusCode.OK);
        var optOutJson = await optOut.Content.ReadFromJsonAsync<JsonElement>();
        optOutJson.GetProperty("priorityEnabled").GetBoolean().Should().BeFalse();
        optOutJson.GetProperty("priorityMode").GetBoolean().Should().BeFalse();

        // IdentityProcessing consent survives opt-out; marketing is revoked.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
        var rows = await db.CustomerConsents.IgnoreQueryFilters()
            .Where(c => c.CustomerId == customerId).ToListAsync();
        rows.Where(r => r.Purpose == ConsentPurposeKind.IdentityProcessing)
            .Should().OnlyContain(r => r.EventType == ConsentLedgerEventType.Granted);
        rows.Should().Contain(r => r.Purpose == ConsentPurposeKind.Marketing
            && r.EventType == ConsentLedgerEventType.Revoked);
    }
}
