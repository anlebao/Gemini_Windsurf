using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VanAn.CoreHub.Infrastructure;
using VanAn.Integration.Tests.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR1C TDD T36–T38 — real Gateway host + SQLite relational DB for the
/// /api/v1/priority/privacy/* customer endpoints and /api/internal/priority/privacy/*
/// internal workflow endpoints. Customer-token validation is isolated behind a
/// deterministic IHttpClientFactory double; pipeline/controller/service are real.
/// </summary>
[Trait("Category", "Integration")]
public class PriorityPrivacyEndpointTests
{
    private const string InternalKey = "pr1c-test-internal-key";

    private static readonly Guid CustomerA = Guid.Parse("74000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("74000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("75000000-0000-0000-0000-0000000000a1");

    private sealed class PrivacyGatewayFactory : GatewayWebApplicationFactory
    {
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
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new PrivacyTokenHttpClientFactory());
            });
        }
    }

    private static async Task<PrivacyGatewayFactory> CreateSeededFactoryAsync()
    {
        var factory = new PrivacyGatewayFactory();
        _ = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

        db.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantA), "Privacy Tenant A"));
        db.Customers.Add(SeedCustomer("Lê Thị Riêng Tư", "0907778888", "riengtu@test.vn", CustomerA));
        db.Customers.Add(SeedCustomer("Khách B", "0909990000", "b@test.vn", CustomerB));
        await db.SaveChangesAsync();
        return factory;
    }

    /// <summary>Seeds a customer with a FIXED Id matching the token-stub mapping (token-a/b).</summary>
    private static Customer SeedCustomer(string name, string phone, string email, Guid id)
    {
        var customer = new Customer(new TenantId(TenantA), name, phone, email);
        typeof(Customer).GetProperty(nameof(BaseEntity.Id))!.SetValue(customer, id);
        typeof(Customer).GetProperty(nameof(Customer.CustomerId))!.SetValue(customer, new CustomerId(id));
        return customer;
    }

    private static HttpClient CustomerClient(PrivacyGatewayFactory factory, string token)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add("X-Customer-Token", token);
        return client;
    }

    private static HttpClient InternalClient(PrivacyGatewayFactory factory, string? key = InternalKey)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        if (key is not null)
            client.DefaultRequestHeaders.Add("X-Internal-Api-Key", key);
        return client;
    }

    // ── T36: customer-token boundary ─────────────────────────────────────────

    [Fact(DisplayName = "T36a: missing customer token → 401 on every customer endpoint")]
    public async Task T36a_MissingToken_401Everywhere()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        (await client.GetAsync("/api/v1/priority/privacy/access-history")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/priority/privacy/requests", new { type = "Access" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/v1/priority/privacy/requests")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync($"/api/v1/priority/privacy/requests/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/v1/priority/privacy/export")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/v1/priority/privacy/settings")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PutAsJsonAsync("/api/v1/priority/privacy/settings", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var badToken = CustomerClient(factory, "bad-token");
        (await badToken.GetAsync("/api/v1/priority/privacy/settings")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact(DisplayName = "T36b: token A cannot read/cancel customer B request")]
    public async Task T36b_TokenIsolation()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var clientA = CustomerClient(factory, "token-a");
        var clientB = CustomerClient(factory, "token-b");

        var create = await clientB.PostAsJsonAsync("/api/v1/priority/privacy/requests", new
        {
            type = "Access",
            idempotencyKey = "b-req-1"
        });
        create.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var requestId = created.GetProperty("requestId").GetGuid();

        (await clientA.GetAsync($"/api/v1/priority/privacy/requests/{requestId}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await clientA.PostAsJsonAsync($"/api/v1/priority/privacy/requests/{requestId}/cancel", new { }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var listA = await clientA.GetAsync("/api/v1/priority/privacy/requests");
        var listJsonA = await listA.Content.ReadFromJsonAsync<JsonElement>();
        listJsonA.GetProperty("items").EnumerateArray()
            .Should().NotContain(i => i.GetProperty("requestId").GetGuid() == requestId);
    }

    // ── T37: internal endpoint auth ──────────────────────────────────────────

    [Fact(DisplayName = "T37: internal privacy endpoints missing/wrong key → 401")]
    public async Task T37_InternalEndpoints_KeyAuth()
    {
        await using var factory = await CreateSeededFactoryAsync();

        var noKey = InternalClient(factory, key: null);
        (await noKey.GetAsync("/api/internal/priority/privacy/requests")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var wrongKey = InternalClient(factory, "wrong-key");
        (await wrongKey.GetAsync("/api/internal/priority/privacy/requests")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var ok = InternalClient(factory);
        var list = await ok.GetAsync("/api/internal/priority/privacy/requests");
        list.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── T38: validation — 400, never 500 ─────────────────────────────────────

    [Fact(DisplayName = "T38: unknown type / oversized note / invalid page → 400 not 500")]
    public async Task T38_ValidationErrors_400()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var unknownType = await client.PostAsJsonAsync("/api/v1/priority/privacy/requests", new
        {
            type = "NotARealType"
        });
        unknownType.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var longNote = await client.PostAsJsonAsync("/api/v1/priority/privacy/requests", new
        {
            type = "Access",
            customerNote = new string('x', 1001)
        });
        longNote.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var badPage = await client.GetAsync("/api/v1/priority/privacy/access-history?page=0&pageSize=-5");
        badPage.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var badComplete = await InternalClient(factory).PostAsJsonAsync(
            $"/api/internal/priority/privacy/requests/{Guid.NewGuid()}/complete", new { outcome = "Fulfilled" });
        badComplete.StatusCode.Should().Be(HttpStatusCode.NotFound, "unknown request id → 404, not 500");
    }

    // ── Positive workflow smoke (positive-data asserts per T4 rule) ──────────

    [Fact(DisplayName = "PR1C: submit → list → internal review → complete lifecycle over real endpoints")]
    public async Task Workflow_SubmitReviewComplete()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var create = await client.PostAsJsonAsync("/api/v1/priority/privacy/requests", new
        {
            type = "Restriction",
            customerNote = "hạn chế xử lý",
            idempotencyKey = "wf-1"
        });
        create.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var requestId = created.GetProperty("requestId").GetGuid();
        created.GetProperty("dueAtUtc").GetDateTime().Should()
            .BeCloseTo(DateTime.UtcNow.AddHours(72), TimeSpan.FromMinutes(5));

        var duplicate = await client.PostAsJsonAsync("/api/v1/priority/privacy/requests", new
        {
            type = "Restriction",
            idempotencyKey = "wf-2"
        });
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var internalClient = InternalClient(factory);
        var start = await internalClient.PostAsJsonAsync(
            $"/api/internal/priority/privacy/requests/{requestId}/start-review",
            new { actorUserId = Guid.NewGuid() });
        start.StatusCode.Should().Be(HttpStatusCode.OK);

        var complete = await internalClient.PostAsJsonAsync(
            $"/api/internal/priority/privacy/requests/{requestId}/complete",
            new { outcome = "Fulfilled", resolutionNotes = "done" });
        complete.StatusCode.Should().Be(HttpStatusCode.OK);

        var detail = await client.GetAsync($"/api/v1/priority/privacy/requests/{requestId}");
        detail.StatusCode.Should().Be(HttpStatusCode.OK);
        var detailJson = await detail.Content.ReadFromJsonAsync<JsonElement>();
        detailJson.GetProperty("status").GetString().Should().Be(nameof(PrivacyRequestStatus.Completed));
    }

    [Fact(DisplayName = "PR1C: settings GET auto-creates + PUT persists; access-history has positive rows")]
    public async Task Settings_And_AccessHistory_Positive()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var get = await client.GetAsync("/api/v1/priority/privacy/settings");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        var settings = await get.Content.ReadFromJsonAsync<JsonElement>();
        settings.GetProperty("hideBasicProfileFromTenants").GetBoolean().Should().BeFalse();
        settings.GetProperty("minorRestricted").GetBoolean().Should().BeFalse();

        var put = await client.PutAsJsonAsync("/api/v1/priority/privacy/settings", new
        {
            hideBasicProfileFromTenants = true,
            hideContactInfoFromTenants = true,
            hidePreferencesFromTenants = false,
            hideCredentialsFromTenants = false,
            hideLoyaltySummaryFromTenants = false,
            hidePresenceHistoryFromTenants = false
        });
        put.StatusCode.Should().Be(HttpStatusCode.OK);

        var reget = await client.GetAsync("/api/v1/priority/privacy/settings");
        var regetJson = await reget.Content.ReadFromJsonAsync<JsonElement>();
        regetJson.GetProperty("hideBasicProfileFromTenants").GetBoolean().Should().BeTrue();

        var history = await client.GetAsync("/api/v1/priority/privacy/access-history");
        history.StatusCode.Should().Be(HttpStatusCode.OK);
        var historyJson = await history.Content.ReadFromJsonAsync<JsonElement>();
        historyJson.GetProperty("items").GetArrayLength().Should().BeGreaterThan(0,
            "settings update/view recorded audit rows — positive data assert");
    }

    [Fact(DisplayName = "PR1C: export returns JSON attachment with schemaVersion + customer positive data + no-store")]
    public async Task Export_HeadersAndSchema()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var export = await client.GetAsync("/api/v1/priority/privacy/export");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        export.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        export.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        export.Content.Headers.ContentDisposition.FileName!.Should().Contain("vanan-privacy-export-");
        export.Headers.CacheControl!.ToString().Should().Contain("no-store");

        var body = await export.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("schemaVersion").GetString().Should().Be("1.0");
        body.GetProperty("customer").GetProperty("customerId").GetGuid().Should().Be(CustomerA);
        body.GetProperty("customer").GetProperty("fullName").GetString().Should().Be("Lê Thị Riêng Tư");

        // The export itself records an ExportData audit row — visible via access-history.
        var history = await client.GetAsync("/api/v1/priority/privacy/access-history");
        var historyJson = await history.Content.ReadFromJsonAsync<JsonElement>();
        historyJson.GetProperty("items").EnumerateArray().Should().Contain(
            i => i.GetProperty("action").GetString() == nameof(DataAccessAction.ExportData),
            "export must record a DataAccessAudit ExportData row");
    }

    // ── Token stub ───────────────────────────────────────────────────────────

    private sealed class PrivacyTokenHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler = new TokenValidationHandler();
        public HttpClient CreateClient(string name)
            => new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://shoperp.test") };
    }

    private sealed class TokenValidationHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = request.Headers.TryGetValues("X-Customer-Token", out var values)
                ? values.FirstOrDefault()
                : null;
            var customerId = token switch
            {
                "token-a" => CustomerA,
                "token-b" => CustomerB,
                _ => Guid.Empty
            };

            if (customerId == Guid.Empty)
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
}
