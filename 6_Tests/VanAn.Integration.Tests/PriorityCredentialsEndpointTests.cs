using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.Integration.Tests.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR5A TDD T29–T32 — Gateway integration tests for CredentialIssuersAdminController,
/// CustomerCredentialsController, and PartnerCredentialsController on real Gateway host + SQLite.
/// </summary>
[Trait("Category", "Integration")]
public class PriorityCredentialsEndpointTests
{
    private static readonly Guid AdminUserId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid StaffUserId = Guid.Parse("11111111-1111-1111-1111-111111111109");
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("50000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("60000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantHtx = Guid.Parse("60000000-0000-0000-0000-0000000000h1".Replace('h', 'c'));
    private static readonly Guid SessionA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");

    private static async Task<(CredentialsGatewayFactory Factory, Guid FrontDocId)> CreateSeededFactoryAsync(
        int verifyRateLimit = 30,
        int createRateLimit = 10)
    {
        var factory = new CredentialsGatewayFactory(verifyRateLimit, createRateLimit);
        _ = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

        db.ConsentPurposes.Add(ConsentPurpose.Create(
            ConsentPurposeKind.CredentialSharing, 1, "Chia sẻ chứng nhận", "Credential sharing", "Consent",
            isSensitive: false, isRequiredForPriority: false, DateTime.UtcNow.AddDays(-1), null, isActive: true));

        var tA = TenantEntity.CreateCompany(new TenantId(TenantA), "Partner Store A");
        var tHtx = TenantEntity.CreateCompany(new TenantId(TenantHtx), "HTX Đồng Tháp");
        tHtx.MarkAsHtx();
        db.Tenants.AddRange(tA, tHtx);

        // Verified vault docs for CustomerA
        var front = CustomerIdentityDocument.Create(CustomerA, IdentityDocumentType.IdCardFront, "vault/secret-front.enc", "sha-front-secret-001", "manual");
        front.MarkVerified(AdminUserId);
        var back = CustomerIdentityDocument.Create(CustomerA, IdentityDocumentType.IdCardBack, "vault/secret-back.enc", "sha-back-secret-002", "manual");
        back.MarkVerified(AdminUserId);
        db.CustomerIdentityDocuments.AddRange(front, back);

        await db.SaveChangesAsync();
        return (factory, front.Id);
    }

    private static HttpClient AnonClient(CredentialsGatewayFactory factory)
        => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpClient CustomerClient(CredentialsGatewayFactory factory, string token)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Customer-Token", token);
        return c;
    }

    private static HttpClient AdminClient(CredentialsGatewayFactory factory)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Test-Auth", "SystemAdmin");
        c.DefaultRequestHeaders.Add("X-Test-UserId", AdminUserId.ToString());
        return c;
    }

    private static HttpClient StaffClient(CredentialsGatewayFactory factory, Guid tenantId)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Test-Auth", "Staff");
        c.DefaultRequestHeaders.Add("X-Test-UserId", StaffUserId.ToString());
        c.DefaultRequestHeaders.Add("X-Test-TenantId", tenantId.ToString());
        return c;
    }

    [Fact(DisplayName = "T29: Auth matrix enforced across admin, customer, and partner endpoints")]
    public async Task T29_AuthMatrix_Enforced()
    {
        var (factory, _) = await CreateSeededFactoryAsync();
        await using var _ = factory;

        var anon = AnonClient(factory);
        var staff = StaffClient(factory, TenantA);
        var admin = AdminClient(factory);
        var custA = CustomerClient(factory, "token-a");
        var custB = CustomerClient(factory, "token-b");

        // Admin endpoints: anon -> 401, staff -> 403, admin -> 201
        (await anon.PostAsJsonAsync("/api/v1/admin/credential-issuers", new
        {
            issuerType = "Platform",
            displayName = "Vạn An Platform"
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await staff.PostAsJsonAsync("/api/v1/admin/credential-issuers", new
        {
            issuerType = "Platform",
            displayName = "Vạn An Platform"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var createIssuer = await admin.PostAsJsonAsync("/api/v1/admin/credential-issuers", new
        {
            issuerType = "Platform",
            displayName = "Vạn An Platform"
        });
        createIssuer.StatusCode.Should().Be(HttpStatusCode.Created);
        var issuerJson = await createIssuer.Content.ReadFromJsonAsync<JsonElement>();
        var issuerId = issuerJson.GetProperty("id").GetGuid();

        var activate = await admin.PostAsJsonAsync($"/api/v1/admin/credential-issuers/{issuerId}/activate", new { note = "ok" });
        activate.StatusCode.Should().Be(HttpStatusCode.OK);

        // Customer endpoints: missing token -> 401
        (await anon.GetAsync("/api/v1/credentials/my")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("/api/v1/credentials/presentations", new
        {
            targetTenantId = TenantA,
            credentialIds = new[] { Guid.NewGuid() }
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Partner endpoints: anon -> 401
        (await anon.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new { rawCode = "VPC-test" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.GetAsync($"/api/v1/partner/credentials/by-session/{SessionA}"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Issue credential for Customer A as Admin, then verify Customer B cannot create presentation with it
        var issueResp = await admin.PostAsJsonAsync("/api/v1/admin/credentials/issue", new
        {
            customerId = CustomerA,
            credentialType = "IdentityVerified"
        });
        issueResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var credId = (await issueResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var custBAttempt = await custB.PostAsJsonAsync("/api/v1/credentials/presentations", new
        {
            targetTenantId = TenantA,
            credentialIds = new[] { credId }
        });
        custBAttempt.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Forbidden, HttpStatusCode.Conflict);

        // Customer A succeeds
        var custAOk = await custA.GetAsync("/api/v1/credentials/my");
        custAOk.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "T30: Verify & by-session JSON responses strictly enforce minimum disclosure (zero vault/PII fields)")]
    public async Task T30_ResponseSerialization_MinimumDisclosure_ZeroForbiddenFields()
    {
        var (factory, _) = await CreateSeededFactoryAsync();
        await using var _ = factory;

        var admin = AdminClient(factory);
        var custA = CustomerClient(factory, "token-a");
        var staffA = StaffClient(factory, TenantA);

        // Setup active platform issuer + issue IdentityVerified credential
        var issuerId = (await (await admin.PostAsJsonAsync("/api/v1/admin/credential-issuers", new
        {
            issuerType = "Platform",
            displayName = "Vạn An Platform"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync($"/api/v1/admin/credential-issuers/{issuerId}/activate", new { note = "ok" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var credId = (await (await admin.PostAsJsonAsync("/api/v1/admin/credentials/issue", new
        {
            customerId = CustomerA,
            credentialType = "IdentityVerified"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Create presentation
        var presResp = await custA.PostAsJsonAsync("/api/v1/credentials/presentations", new
        {
            targetTenantId = TenantA,
            credentialIds = new[] { credId },
            consentNoticeVersion = "v1"
        });
        presResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var presJson = await presResp.Content.ReadFromJsonAsync<JsonElement>();
        var rawCode = presJson.GetProperty("rawCode").GetString()!;

        // Partner verifies presentation
        var verifyResp = await staffA.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new
        {
            rawCode
        });
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var verifyRaw = await verifyResp.Content.ReadAsStringAsync();

        var forbiddenTerms = new[]
        {
            "r2Key", "fileUrl", "sha256", "customerId", "memberNumber",
            "phone", "email", "fullName", "codeHash", "consentEvidenceReference",
            "vault/secret-front.enc", "sha-front-secret-001"
        };
        foreach (var term in forbiddenTerms)
        {
            verifyRaw.Should().NotContain(term, because: $"verify response must never expose '{term}'");
        }

        // Also check persistent sharing + by-session response
        var shareResp = await custA.PostAsJsonAsync($"/api/v1/credentials/{credId}/sharing", new
        {
            tenantId = TenantA
        });
        shareResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var bySessionResp = await staffA.GetAsync($"/api/v1/partner/credentials/by-session/{SessionA}");
        bySessionResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var bySessionRaw = await bySessionResp.Content.ReadAsStringAsync();
        bySessionRaw.Should().Contain("IdentityVerified");
        foreach (var term in forbiddenTerms)
        {
            bySessionRaw.Should().NotContain(term, because: $"by-session response must never expose '{term}'");
        }
    }

    [Fact(DisplayName = "T31: Rate limits enforce 429 on verify-presentation and presentation creation")]
    public async Task T31_RateLimits_Return429()
    {
        var (factory, _) = await CreateSeededFactoryAsync(verifyRateLimit: 2, createRateLimit: 2);
        await using var _ = factory;

        var staffA = StaffClient(factory, TenantA);
        var r1 = await staffA.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new { rawCode = "VPC-invalid1" });
        var r2 = await staffA.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new { rawCode = "VPC-invalid2" });
        var r3 = await staffA.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new { rawCode = "VPC-invalid3" });

        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        r3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact(DisplayName = "T32: Verifying a presentation does NOT grant vault document download permission")]
    public async Task T32_VerifyPresentation_DoesNotGrantVaultDownloadPermission()
    {
        var (factory, frontDocId) = await CreateSeededFactoryAsync();
        await using var _ = factory;

        var admin = AdminClient(factory);
        var custA = CustomerClient(factory, "token-a");
        var staffA = StaffClient(factory, TenantA);

        var issuerId = (await (await admin.PostAsJsonAsync("/api/v1/admin/credential-issuers", new
        {
            issuerType = "Platform",
            displayName = "Vạn An Platform"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync($"/api/v1/admin/credential-issuers/{issuerId}/activate", new { note = "ok" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var credId = (await (await admin.PostAsJsonAsync("/api/v1/admin/credentials/issue", new
        {
            customerId = CustomerA,
            credentialType = "IdentityVerified"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var presJson = await (await custA.PostAsJsonAsync("/api/v1/credentials/presentations", new
        {
            targetTenantId = TenantA,
            credentialIds = new[] { credId }
        })).Content.ReadFromJsonAsync<JsonElement>();
        var rawCode = presJson.GetProperty("rawCode").GetString()!;

        // Partner verifies presentation successfully
        var verifyResp = await staffA.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new { rawCode });
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Partner staff STILL cannot download vault documents
        var adminDownload = await staffA.GetAsync($"/api/v1/admin/identity-docs/{frontDocId}/download");
        adminDownload.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var officerDownload = await staffA.GetAsync($"/api/v1/identity-docs/{frontDocId}/officer-download");
        officerDownload.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── Test Factory & Auth Handler ──────────────────────────────────────────

    private sealed class CredentialsGatewayFactory(int verifyRateLimit, int createRateLimit) : GatewayWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Priority:CredentialVerifyRateLimitPerMin"] = verifyRateLimit.ToString(),
                    ["Priority:CredentialPresentationRateLimitPerMin"] = createRateLimit.ToString()
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new CustomerTokenHttpClientFactory());

                services.RemoveAll<IShopFeatureSettingsService>();
                var feat = new Mock<IShopFeatureSettingsService>();
                feat.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), nameof(ShopFeatureSettingsDto.Priority_Enabled), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true);
                services.AddSingleton(feat.Object);

                services.RemoveAll<IPriorityShopInternalClient>();
                var shop = new Mock<IPriorityShopInternalClient>();
                shop.Setup(s => s.ResolveRouteAsync(TenantA, SessionA, null, It.IsAny<Guid?>(), 0, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ConciergeRouteResult(Found: true, Active: true, CustomerId: CustomerA, TargetStaffUserId: null, RouteReason: null, IsManagerEscalation: false, StaffEligible: true));
                services.AddSingleton(shop.Object);

                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            });
        }
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestHeaderAuth";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Auth", out var roleValues))
                return Task.FromResult(AuthenticateResult.NoResult());

            var role = roleValues.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(role))
                return Task.FromResult(AuthenticateResult.NoResult());

            var userId = Request.Headers.TryGetValue("X-Test-UserId", out var u) ? u.FirstOrDefault() : Guid.NewGuid().ToString();
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, userId ?? Guid.NewGuid().ToString()),
                new("sub", userId ?? Guid.NewGuid().ToString()),
                new(ClaimTypes.Role, role),
                new("role", role)
            };

            if (Request.Headers.TryGetValue("X-Test-TenantId", out var t) && !string.IsNullOrWhiteSpace(t.FirstOrDefault()))
            {
                claims.Add(new Claim("tenant_id", t.First()!));
            }

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }

    private sealed class CustomerTokenHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler = new TokenHandler();
        public HttpClient CreateClient(string name)
            => new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://shoperp.test") };
    }

    private sealed class TokenHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = request.Headers.TryGetValues("X-Customer-Token", out var vals) ? vals.FirstOrDefault() : null;
            var customerId = token switch
            {
                "token-a" => CustomerA,
                "token-b" => CustomerB,
                _ => Guid.Empty
            };
            if (customerId == Guid.Empty)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { customerId }), Encoding.UTF8, "application/json")
            });
        }
    }
}
