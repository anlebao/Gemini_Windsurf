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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VanAn.CoreHub.Infrastructure;
using VanAn.Integration.Tests.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR5C TDD T7 — Gateway integration tests for PriorityPrivacyAdminController
/// (/api/v1/admin/privacy-requests*): SystemAdmin JWT ok, anon 401, Staff 403.
/// </summary>
[Trait("Category", "Integration")]
public class PriorityPrivacyAdminEndpointTests
{
    private static readonly Guid AdminUserId = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid StaffUserId = Guid.Parse("22222222-2222-2222-2222-222222222209");
    private static readonly Guid CustomerA = Guid.Parse("84000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantA = Guid.Parse("85000000-0000-0000-0000-0000000000a1");

    private sealed class AdminPrivacyGatewayFactory : GatewayWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "TestAuth";
                    options.DefaultChallengeScheme = "TestAuth";
                }).AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("TestAuth", _ => { });
            });
        }
    }

    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Auth", out var roleHeader) || string.IsNullOrWhiteSpace(roleHeader))
                return Task.FromResult(AuthenticateResult.NoResult());

            var userId = Request.Headers.TryGetValue("X-Test-UserId", out var uid)
                ? uid.ToString()
                : AdminUserId.ToString();

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, userId),
                new("sub", userId),
                new(ClaimTypes.Role, roleHeader.ToString())
            };
            var identity = new ClaimsIdentity(claims, "TestAuth");
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "TestAuth")));
        }
    }

    private static async Task<(AdminPrivacyGatewayFactory Factory, Guid RequestId)> CreateSeededFactoryAsync()
    {
        var factory = new AdminPrivacyGatewayFactory();
        _ = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

        db.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantA), "Privacy Admin Tenant"));
        var customer = new Customer(new TenantId(TenantA), "Nguyễn Văn Quyền", "0901112233", "quyen@test.vn");
        typeof(Customer).GetProperty(nameof(BaseEntity.Id))!.SetValue(customer, CustomerA);
        typeof(Customer).GetProperty(nameof(Customer.CustomerId))!.SetValue(customer, new CustomerId(CustomerA));
        db.Customers.Add(customer);

        var req = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, "Cần kiểm tra dữ liệu", null, null, DateTime.UtcNow);
        db.PrivacyRequests.Add(req);
        await db.SaveChangesAsync();
        return (factory, req.Id);
    }

    private static HttpClient AnonClient(AdminPrivacyGatewayFactory factory)
        => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpClient RoleClient(AdminPrivacyGatewayFactory factory, string role, Guid userId)
    {
        var c = AnonClient(factory);
        c.DefaultRequestHeaders.Add("X-Test-Auth", role);
        c.DefaultRequestHeaders.Add("X-Test-UserId", userId.ToString());
        return c;
    }

    [Fact(DisplayName = "PR5C T7: /api/v1/admin/privacy-requests enforces SystemAdmin JWT and supports list/start-review/complete")]
    public async Task T7_AdminPrivacyRequests_AuthMatrix_AndWorkflow()
    {
        var (factory, requestId) = await CreateSeededFactoryAsync();
        await using var _ = factory;

        var anon = AnonClient(factory);
        var staff = RoleClient(factory, "Staff", StaffUserId);
        var admin = RoleClient(factory, "SystemAdmin", AdminUserId);

        // Auth matrix: anon -> 401, staff -> 403
        (await anon.GetAsync("/api/v1/admin/privacy-requests")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await staff.GetAsync("/api/v1/admin/privacy-requests")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // SystemAdmin: list returns seeded request
        var listResp = await admin.GetAsync("/api/v1/admin/privacy-requests");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var listBody = await listResp.Content.ReadAsStringAsync();
        listBody.Should().Contain(requestId.ToString());

        // SystemAdmin: start-review
        var startResp = await admin.PostAsync($"/api/v1/admin/privacy-requests/{requestId}/start-review",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        startResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await startResp.Content.ReadAsStringAsync()).Should().Contain("UnderReview");

        // SystemAdmin: complete (Fulfilled)
        var completeResp = await admin.PostAsJsonAsync($"/api/v1/admin/privacy-requests/{requestId}/complete", new
        {
            outcome = "Fulfilled",
            resolutionNotes = "Đã cung cấp dữ liệu đầy đủ"
        });
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completeJson = await completeResp.Content.ReadAsStringAsync();
        completeJson.Should().Contain("Completed");
        completeJson.Should().Contain("Fulfilled");
    }
}
