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
using VanAn.Integration.Tests.Infrastructure;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR1A TDD T23-T24 — real Gateway host + SQLite relational DB + customer-token boundary.
/// The ShopERP token-validation HTTP call is isolated behind a deterministic IHttpClientFactory
/// test double; the Gateway pipeline/controller/DbContext/service remain real.
/// </summary>
[Trait("Category", "Integration")]
public class PriorityConsentEndpointTests
{
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("50000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("60000000-0000-0000-0000-0000000000a1");

    private static async Task<PriorityGatewayFactory> CreateSeededFactoryAsync(bool inactivePurpose = false)
    {
        var factory = new PriorityGatewayFactory();
        _ = factory.CreateClient(); // force host creation before seeding through the same shared connection
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

        var purpose = ConsentPurpose.Create(
            ConsentPurposeKind.ProfileSharing,
            1,
            "Chia sẻ hồ sơ",
            "Test purpose",
            "Consent",
            isSensitive: false,
            isRequiredForPriority: false,
            DateTime.UtcNow.AddDays(-1),
            effectiveTo: null,
            isActive: !inactivePurpose);
        db.ConsentPurposes.Add(purpose);
        db.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantA), "Priority Endpoint Tenant"));
        await db.SaveChangesAsync();
        return factory;
    }

    private static HttpClient CustomerClient(PriorityGatewayFactory factory, string token)
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add("X-Customer-Token", token);
        return client;
    }

    [Fact(DisplayName = "T23a: consent endpoints without X-Customer-Token return 401")]
    public async Task T23a_MissingCustomerToken_Returns401()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        (await client.GetAsync("/api/v1/priority/consents/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/priority/consents", new { purpose = "ProfileSharing" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/v1/priority/sharing/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact(DisplayName = "T23b: token customer A cannot read or revoke customer B consent")]
    public async Task T23b_CustomerTokenIsolation_Enforced()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var clientA = CustomerClient(factory, "token-a");
        var clientB = CustomerClient(factory, "token-b");

        var create = await clientA.PostAsJsonAsync("/api/v1/priority/consents", new
        {
            purpose = "ProfileSharing",
            tenantScopeId = (Guid?)null,
            source = "Api",
            evidenceReference = "endpoint evidence must not leak",
            idempotencyKey = "endpoint-g1"
        });
        create.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var consentId = created.GetProperty("consentId").GetGuid();
        consentId.Should().NotBeEmpty();
        created.GetProperty("purposeVersion").GetInt32().Should().Be(1);

        var listA = await clientA.GetAsync("/api/v1/priority/consents/me");
        listA.StatusCode.Should().Be(HttpStatusCode.OK);
        var payloadA = await listA.Content.ReadFromJsonAsync<JsonElement>();
        payloadA.GetProperty("items").EnumerateArray().Should().ContainSingle(i =>
            i.GetProperty("purpose").GetString() == nameof(ConsentPurposeKind.ProfileSharing));

        var listB = await clientB.GetAsync("/api/v1/priority/consents/me");
        listB.StatusCode.Should().Be(HttpStatusCode.OK);
        var payloadB = await listB.Content.ReadFromJsonAsync<JsonElement>();
        payloadB.GetProperty("items").GetArrayLength().Should().Be(0);

        var crossRevoke = await clientB.PostAsJsonAsync($"/api/v1/priority/consents/{consentId}/revoke", new { });
        crossRevoke.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "T24a: unknown purpose and inactive purpose return 400/409 rather than 500")]
    public async Task T24a_UnknownAndInactivePurpose_ClearErrors()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var unknown = await client.PostAsJsonAsync("/api/v1/priority/consents", new
        {
            purpose = "NotARealPurpose",
            idempotencyKey = "bad-purpose"
        });
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using var inactiveFactory = await CreateSeededFactoryAsync(inactivePurpose: true);
        var inactiveClient = CustomerClient(inactiveFactory, "token-a");
        var inactive = await inactiveClient.PostAsJsonAsync("/api/v1/priority/consents", new
        {
            purpose = "ProfileSharing",
            idempotencyKey = "inactive-purpose"
        });
        inactive.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact(DisplayName = "T24b: malformed tenant and invalid sharing expiresAt return 400/404 rather than 500")]
    public async Task T24b_MalformedInputAndInvalidExpiry_ClearErrors()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var malformed = await client.PostAsync(
            "/api/v1/priority/consents",
            new StringContent("{\"purpose\":\"ProfileSharing\",\"tenantScopeId\":\"not-a-guid\"}", Encoding.UTF8, "application/json"));
        malformed.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var pastExpiry = await client.PostAsJsonAsync("/api/v1/priority/sharing/grants", new
        {
            tenantId = TenantA,
            dataCategory = "BasicProfile",
            expiresAt = DateTime.UtcNow.AddMinutes(-5),
            idempotencyKey = "past-expiry"
        });
        pastExpiry.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Conflict);

        var unknownTenant = await client.PostAsJsonAsync("/api/v1/priority/sharing/grants", new
        {
            tenantId = Guid.NewGuid(),
            dataCategory = "BasicProfile",
            idempotencyKey = "unknown-tenant"
        });
        unknownTenant.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "Sharing endpoint lifecycle smoke: create/list/delete does not hard-delete")]
    public async Task SharingLifecycle_CreateListRevoke_PositiveData()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var client = CustomerClient(factory, "token-a");

        var create = await client.PostAsJsonAsync("/api/v1/priority/sharing/grants", new
        {
            tenantId = TenantA,
            dataCategory = "BasicProfile",
            expiresAt = DateTime.UtcNow.AddHours(2),
            idempotencyKey = "share-1"
        });
        create.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var grantId = created.GetProperty("grantId").GetGuid();

        var list = await client.GetAsync("/api/v1/priority/sharing/me");
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var listJson = await list.Content.ReadFromJsonAsync<JsonElement>();
        listJson.GetProperty("items").EnumerateArray().Should().Contain(i => i.GetProperty("grantId").GetGuid() == grantId);

        var delete = await client.DeleteAsync($"/api/v1/priority/sharing/grants/{grantId}");
        delete.StatusCode.Should().BeOneOf(HttpStatusCode.NoContent, HttpStatusCode.OK);

        var after = await client.GetAsync("/api/v1/priority/sharing/me");
        var afterJson = await after.Content.ReadFromJsonAsync<JsonElement>();
        afterJson.GetProperty("items").EnumerateArray().Should().Contain(i =>
            i.GetProperty("grantId").GetGuid() == grantId &&
            i.GetProperty("status").GetString() == nameof(SharingGrantStatus.Revoked));
    }

    /// <summary>Gateway factory with deterministic customer-token validation responses.</summary>
    private sealed class PriorityGatewayFactory : GatewayWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new PriorityTokenHttpClientFactory());
            });
        }
    }

    private sealed class PriorityTokenHttpClientFactory : IHttpClientFactory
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
