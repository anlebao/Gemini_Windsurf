using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.PartnerNetworks;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Services.Registrations;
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
/// PR5B TDD T28–T30 — Gateway integration tests for public registration partner fields,
/// PartnerNetworksAdminController / PartnerOnboardingAdminController SystemAdmin auth & validation,
/// and PR5A verify-presentation acceptance metadata + fail-safe policy fallback.
/// </summary>
[Trait("Category", "Integration")]
public class PartnerNetworkEndpointTests
{
    private static readonly Guid AdminUserId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid StaffUserId = Guid.Parse("11111111-1111-1111-1111-111111111109");
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantA = Guid.Parse("60000000-0000-0000-0000-0000000000a1");

    private static async Task<PartnerGatewayFactory> CreateSeededFactoryAsync(bool throwOnTrustResolve = false)
    {
        var factory = new PartnerGatewayFactory(throwOnTrustResolve);
        _ = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

        db.ConsentPurposes.Add(ConsentPurpose.Create(
            ConsentPurposeKind.CredentialSharing, 1, "Chia sẻ chứng nhận", "Credential sharing", "Consent",
            isSensitive: false, isRequiredForPriority: false, DateTime.UtcNow.AddDays(-1), null, isActive: true));

        var tA = TenantEntity.CreateCompany(new TenantId(TenantA), "Partner Store A");
        db.Tenants.Add(tA);

        var front = CustomerIdentityDocument.Create(CustomerA, IdentityDocumentType.IdCardFront, "vault/f.enc", "sha-f-1", "manual");
        front.MarkVerified(AdminUserId);
        var back = CustomerIdentityDocument.Create(CustomerA, IdentityDocumentType.IdCardBack, "vault/b.enc", "sha-b-2", "manual");
        back.MarkVerified(AdminUserId);
        db.CustomerIdentityDocuments.AddRange(front, back);

        await db.SaveChangesAsync();
        return factory;
    }

    private static HttpClient AnonClient(PartnerGatewayFactory factory)
        => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpClient AdminClient(PartnerGatewayFactory factory)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Test-Auth", "SystemAdmin");
        c.DefaultRequestHeaders.Add("X-Test-UserId", AdminUserId.ToString());
        return c;
    }

    private static HttpClient StaffClient(PartnerGatewayFactory factory, Guid tenantId)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Test-Auth", "Owner");
        c.DefaultRequestHeaders.Add("X-Test-UserId", StaffUserId.ToString());
        c.DefaultRequestHeaders.Add("X-Test-TenantId", tenantId.ToString());
        return c;
    }

    private static HttpClient CustomerClient(PartnerGatewayFactory factory, string token)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Customer-Token", token);
        return c;
    }

    [Fact(DisplayName = "T28: Public submit registration is backward compatible, persists optional partner fields, rejects invalid enum/network with 400, keeps honeypot")]
    public async Task T28_PublicSubmitRegistration_BackwardCompatibleAndPartnerFields()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var anon = AnonClient(factory);
        var admin = AdminClient(factory);

        // 1. Legacy payload (no partner fields) -> 200 OK, defaults to StandardMerchant
        var legacyResp = await anon.PostAsJsonAsync("/api/v1/tenant-registrations", new
        {
            shopName = "Tiệm Phở Cũ",
            contactName = "Nguyễn A",
            contactPhone = "0901234567",
            source = "direct",
            turnstileToken = "ok"
        });
        legacyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var legacyJson = await legacyResp.Content.ReadFromJsonAsync<JsonElement>();
        var legacyId = legacyJson.GetProperty("registrationId").GetGuid();

        var legacyDto = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/tenant-registrations/{legacyId}");
        legacyDto.GetProperty("partnerType").GetString().Should().Be("StandardMerchant");

        // 2. Partner payload -> persists partnerType, regionCode, desiredNetworkCode (lowercased)
        var partnerResp = await anon.PostAsJsonAsync("/api/v1/tenant-registrations", new
        {
            shopName = "Cửa hàng Đối tác",
            contactName = "Trần B",
            contactPhone = "0902222222",
            source = "direct",
            turnstileToken = "ok",
            partnerType = "networkPartner",
            regionCode = "mekong-west",
            desiredNetworkCode = "HTX-An-Giang"
        });
        partnerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var partnerId = (await partnerResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("registrationId").GetGuid();

        var partnerDto = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/tenant-registrations/{partnerId}");
        partnerDto.GetProperty("partnerType").GetString().Should().Be("NetworkPartner");
        partnerDto.GetProperty("regionCode").GetString().Should().Be("mekong-west");
        partnerDto.GetProperty("desiredNetworkCode").GetString().Should().Be("htx-an-giang");

        // 3. Invalid partnerType enum -> 400
        var badEnumResp = await anon.PostAsJsonAsync("/api/v1/tenant-registrations", new
        {
            shopName = "Bad Enum",
            contactName = "C",
            contactPhone = "0903333333",
            source = "direct",
            turnstileToken = "ok",
            partnerType = "invalidPartnerType"
        });
        badEnumResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Invalid desiredNetworkCode format -> 400
        var badSlugResp = await anon.PostAsJsonAsync("/api/v1/tenant-registrations", new
        {
            shopName = "Bad Slug",
            contactName = "D",
            contactPhone = "0904444444",
            source = "direct",
            turnstileToken = "ok",
            partnerType = "networkPartner",
            desiredNetworkCode = "bad slug!!"
        });
        badSlugResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Honeypot still silent-rejects with Guid.Empty
        var botResp = await anon.PostAsJsonAsync("/api/v1/tenant-registrations", new
        {
            shopName = "Bot Shop",
            contactName = "Bot",
            contactPhone = "0905555555",
            source = "direct",
            turnstileToken = "ok",
            honeypotWebsite = "http://spam.example"
        });
        botResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await botResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("registrationId").GetGuid().Should().Be(Guid.Empty);
    }

    [Fact(DisplayName = "T29: Partner network & onboarding admin endpoints reject non-SystemAdmin with 401/403 and validation errors do not return 500")]
    public async Task T29_AdminEndpoints_RejectNonSystemAdmin_AndValidationErrorsNot500()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var anon = AnonClient(factory);
        var owner = StaffClient(factory, TenantA);
        var admin = AdminClient(factory);

        // Anonymous -> 401
        (await anon.GetAsync("/api/v1/admin/partner-networks")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync($"/api/v1/admin/partner-onboarding/registrations/{Guid.NewGuid()}/complete", new { }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Owner/Staff (non-SystemAdmin) -> 403
        (await owner.GetAsync("/api/v1/admin/partner-networks")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PostAsJsonAsync("/api/v1/admin/partner-networks", new { code = "net-1", displayName = "Net 1", regionCode = "r1", regionName = "R1" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PostAsJsonAsync($"/api/v1/admin/partner-onboarding/registrations/{Guid.NewGuid()}/complete", new { }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // SystemAdmin validation error -> 400 (not 500)
        var badCreate = await admin.PostAsJsonAsync("/api/v1/admin/partner-networks", new
        {
            code = "x!",
            displayName = "Net",
            regionCode = "r1",
            regionName = "Region 1"
        });
        badCreate.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // SystemAdmin missing registration -> 404 (not 500)
        var missingComplete = await admin.PostAsJsonAsync(
            $"/api/v1/admin/partner-onboarding/registrations/{Guid.NewGuid()}/complete",
            new { });
        missingComplete.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "B1+B6+B7: Onboarded registrations endpoint preserves pending contract; AddTenant returns actual status/reused/409 conflict; >500-char reason returns 400")]
    public async Task B1_B6_B7_Endpoints_OnboardedList_AddTenantContract_AndReasonLength400()
    {
        await using var factory = await CreateSeededFactoryAsync();
        var anon = AnonClient(factory);
        var admin = AdminClient(factory);

        // B1: Submit registration -> in pending list, not in onboarded list
        var subResp = await anon.PostAsJsonAsync("/api/v1/tenant-registrations", new
        {
            shopName = "HTX B1 Test",
            contactName = "Nguyễn B1",
            contactPhone = "0908888888",
            source = "direct",
            turnstileToken = "ok",
            partnerType = "cooperativeHtx",
            regionCode = "mekong-west",
            desiredNetworkCode = "htx-b1-net"
        });
        subResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var regId = (await subResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("registrationId").GetGuid();

        var pendingBefore = await admin.GetFromJsonAsync<List<JsonElement>>("/api/v1/tenant-registrations");
        pendingBefore!.Should().Contain(e => e.GetProperty("id").GetGuid() == regId);
        var onboardedBefore = await admin.GetFromJsonAsync<List<JsonElement>>("/api/v1/tenant-registrations/onboarded");
        onboardedBefore!.Should().NotContain(e => e.GetProperty("id").GetGuid() == regId);

        // Onboard registration -> dropped from pending queue, surfaced in /onboarded
        var onboardResp = await admin.PostAsJsonAsync($"/api/v1/tenant-registrations/{regId}/onboard", new { onboardedTenantId = TenantA });
        onboardResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var pendingAfter = await admin.GetFromJsonAsync<List<JsonElement>>("/api/v1/tenant-registrations");
        pendingAfter!.Should().NotContain(e => e.GetProperty("id").GetGuid() == regId);
        var onboardedAfter = await admin.GetFromJsonAsync<List<JsonElement>>("/api/v1/tenant-registrations/onboarded");
        onboardedAfter!.Should().Contain(e => e.GetProperty("id").GetGuid() == regId && e.GetProperty("status").GetString() == "Onboarded");

        // B6 + B7: Create + Activate network
        var netCreate = await admin.PostAsJsonAsync("/api/v1/admin/partner-networks", new
        {
            code = "htx-b6-net",
            displayName = "Network B6",
            regionCode = "mekong-west",
            regionName = "Tây Nam Bộ"
        });
        netCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var netId = (await netCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await admin.PostAsync($"/api/v1/admin/partner-networks/{netId}/activate", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // B7: Suspend with 501-char reason -> 400 BadRequest, network remains Active
        var overlongSuspend = await admin.PostAsJsonAsync($"/api/v1/admin/partner-networks/{netId}/suspend", new { reason = new string('x', 501) });
        overlongSuspend.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var netDetailAfterBadSuspend = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/partner-networks/{netId}");
        netDetailAfterBadSuspend.GetProperty("status").GetString().Should().Be("Active");

        // B6: First AddTenant -> 201 Created, created=true, reused=false, status=PendingApproval
        var addFirst = await admin.PostAsJsonAsync($"/api/v1/admin/partner-networks/{netId}/tenants", new { tenantId = TenantA, role = "Member" });
        addFirst.StatusCode.Should().Be(HttpStatusCode.Created);
        var addFirstJson = await addFirst.Content.ReadFromJsonAsync<JsonElement>();
        addFirstJson.GetProperty("created").GetBoolean().Should().BeTrue();
        addFirstJson.GetProperty("reused").GetBoolean().Should().BeFalse();
        addFirstJson.GetProperty("status").GetString().Should().Be("PendingApproval");
        addFirstJson.GetProperty("role").GetString().Should().Be("Member");

        // Approve -> Active, then re-add with same role -> 200 OK, created=false, reused=true, status=Active
        (await admin.PostAsync($"/api/v1/admin/partner-networks/{netId}/tenants/{TenantA}/approve", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var addAgain = await admin.PostAsJsonAsync($"/api/v1/admin/partner-networks/{netId}/tenants", new { tenantId = TenantA, role = "Member" });
        addAgain.StatusCode.Should().Be(HttpStatusCode.OK);
        var addAgainJson = await addAgain.Content.ReadFromJsonAsync<JsonElement>();
        addAgainJson.GetProperty("created").GetBoolean().Should().BeFalse();
        addAgainJson.GetProperty("reused").GetBoolean().Should().BeTrue();
        addAgainJson.GetProperty("status").GetString().Should().Be("Active");
        addAgainJson.GetProperty("role").GetString().Should().Be("Member");

        // Re-add with conflicting role (Hub) -> 409 Conflict
        var addConflict = await admin.PostAsJsonAsync($"/api/v1/admin/partner-networks/{netId}/tenants", new { tenantId = TenantA, role = "Hub" });
        addConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact(DisplayName = "T30: Verify presentation includes acceptedByTenantPolicy + acceptanceReason; policy error fails safe with false/policy_unavailable while returning credential")]
    public async Task T30_VerifyPresentation_IncludesAcceptanceMetadata_AndFailSafeOnPolicyError()
    {
        // Part A: normal happy path includes acceptedByTenantPolicy=true, acceptanceReason=platform_baseline
        await using (var factory = await CreateSeededFactoryAsync(throwOnTrustResolve: false))
        {
            var verifyJson = await RunVerifyFlowAsync(factory);
            verifyJson.GetProperty("valid").GetBoolean().Should().BeTrue();
            var cred = verifyJson.GetProperty("credentials")[0];
            cred.GetProperty("acceptedByTenantPolicy").GetBoolean().Should().BeTrue();
            cred.GetProperty("acceptanceReason").GetString().Should().Be("platform_baseline");
        }

        // Part B: trust service throws -> fail-safe acceptedByTenantPolicy=false, acceptanceReason=policy_unavailable, credential still returned
        await using (var factory = await CreateSeededFactoryAsync(throwOnTrustResolve: true))
        {
            var verifyJson = await RunVerifyFlowAsync(factory);
            verifyJson.GetProperty("valid").GetBoolean().Should().BeTrue();
            verifyJson.GetProperty("validCredentialCount").GetInt32().Should().Be(1);
            var cred = verifyJson.GetProperty("credentials")[0];
            cred.GetProperty("acceptedByTenantPolicy").GetBoolean().Should().BeFalse();
            cred.GetProperty("acceptanceReason").GetString().Should().Be("policy_unavailable");
        }
    }

    private static async Task<JsonElement> RunVerifyFlowAsync(PartnerGatewayFactory factory)
    {
        var admin = AdminClient(factory);
        var cust = CustomerClient(factory, "token-a");
        var staff = StaffClient(factory, TenantA);

        var createIssuer = await admin.PostAsJsonAsync("/api/v1/admin/credential-issuers", new
        {
            issuerType = "Platform",
            displayName = "Vạn An Platform"
        });
        createIssuer.StatusCode.Should().Be(HttpStatusCode.Created);
        var issuerId = (await createIssuer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var actResp = await admin.PostAsJsonAsync($"/api/v1/admin/credential-issuers/{issuerId}/activate", new { note = "ok" });
        actResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var issueResp = await admin.PostAsJsonAsync("/api/v1/admin/credentials/issue", new
        {
            customerId = CustomerA,
            credentialType = "IdentityVerified"
        });
        issueResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var credId = (await issueResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var presResp = await cust.PostAsJsonAsync("/api/v1/credentials/presentations", new
        {
            targetTenantId = TenantA,
            credentialIds = new[] { credId }
        });
        presResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var rawCode = (await presResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rawCode").GetString()!;

        var verifyResp = await staff.PostAsJsonAsync("/api/v1/partner/credentials/verify-presentation", new { rawCode });
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return await verifyResp.Content.ReadFromJsonAsync<JsonElement>();
    }

    private sealed class PartnerGatewayFactory(bool throwOnTrustResolve) : GatewayWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new CustomerTokenHttpClientFactory());

                services.RemoveAll<ITurnstileVerificationService>();
                var turnstile = new Mock<ITurnstileVerificationService>();
                turnstile.Setup(t => t.VerifyAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true);
                services.AddSingleton(turnstile.Object);

                services.RemoveAll<IShopFeatureSettingsService>();
                var feat = new Mock<IShopFeatureSettingsService>();
                feat.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), nameof(ShopFeatureSettingsDto.Priority_Enabled), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true);
                services.AddSingleton(feat.Object);

                if (throwOnTrustResolve)
                {
                    services.RemoveAll<IPartnerNetworkTrustService>();
                    var brokenTrust = new Mock<IPartnerNetworkTrustService>();
                    brokenTrust.Setup(t => t.ResolveAsync(It.IsAny<Guid>(), It.IsAny<CustomerCredentialType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                        .ThrowsAsync(new InvalidOperationException("Simulated trust policy outage"));
                    services.AddSingleton(brokenTrust.Object);
                }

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
                claims.Add(new Claim("tenant_id", t.First()!));

            var identity = new ClaimsIdentity(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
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
            if (token != "token-a")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { customerId = CustomerA }), Encoding.UTF8, "application/json")
            });
        }
    }
}
