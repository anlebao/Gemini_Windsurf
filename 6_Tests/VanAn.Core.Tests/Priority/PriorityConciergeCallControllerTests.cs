using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services.Priority;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR4A T26–T27 (task_pr4a §7.3): Gateway controller contract — auth boundary,
/// request validation, response schema không lộ PII.
/// </summary>
public class PriorityConciergeCallControllerTests
{
    private static readonly Guid TenantG = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid CustomerG = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid SessionG = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid GrantG = Guid.Parse("99999999-0000-0000-0000-000000000001");

    private sealed class TokenHandler(Guid? customerId, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (status != HttpStatusCode.OK || customerId is null)
                return Task.FromResult(new HttpResponseMessage(status));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { customerId })
            });
        }
    }

    private static PriorityConciergeCallsController CreateController(
        Mock<IPriorityConciergeCallService>? svc = null,
        Guid? tokenCustomerId = null,
        HttpStatusCode tokenStatus = HttpStatusCode.OK,
        string? customerToken = null,
        ClaimsPrincipal? user = null)
    {
        svc ??= new Mock<IPriorityConciergeCallService>();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new TokenHandler(tokenCustomerId, tokenStatus))
            { BaseAddress = new Uri("http://test-shoperp") });

        var controller = new PriorityConciergeCallsController(
            svc.Object, factory.Object, new PriorityConciergeRateLimiter());

        var httpContext = new DefaultHttpContext();
        if (customerToken is not null)
            httpContext.Request.Headers["X-Customer-Token"] = customerToken;
        httpContext.User = user ?? new ClaimsPrincipal(new ClaimsIdentity());
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        return controller;
    }

    private static ClaimsPrincipal StaffUser(Guid userId, Guid tenantId)
        => new(new ClaimsIdentity(
        [
            new Claim("sub", userId.ToString()),
            new Claim("tenant_id", tenantId.ToString()),
            new Claim("role", "Staff"),
        ], "TestAuth"));

    private static PriorityConciergeIntentResult OkDto()
        => new(true, PriorityConciergeIntentError.None, new PriorityConciergeIntentDto(
            GrantG, Guid.NewGuid(), "audio", DateTime.UtcNow.AddMinutes(10),
            Guid.NewGuid(), "Shop", TenantG, Guid.NewGuid(), "priority", GrantG.ToString()));

    [Fact(DisplayName = "T26a: customer intent — no token → 401")]
    public async Task T26a_No_Token_401()
    {
        var c = CreateController(); // no header
        var r = await c.CreateIntent(new CreateConciergeCallIntentBody(TenantG, SessionG, "audio", 0, null), default);
        Assert.IsType<UnauthorizedObjectResult>(r);
    }

    [Fact(DisplayName = "T26b: customer intent — invalid media → 400")]
    public async Task T26b_Invalid_Media_400()
    {
        var svc = new Mock<IPriorityConciergeCallService>();
        svc.Setup(s => s.CreateCustomerIntentAsync(It.IsAny<Guid>(), It.IsAny<CreatePriorityCallIntentRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PriorityConciergeIntentResult(false, PriorityConciergeIntentError.InvalidRequest, null));

        var c = CreateController(svc, CustomerG, customerToken: "tok");
        var r = await c.CreateIntent(new CreateConciergeCallIntentBody(TenantG, SessionG, "hologram", 0, null), default);
        Assert.IsType<BadRequestObjectResult>(r);
    }

    [Fact(DisplayName = "T26c: NoEligibleStaff → 409")]
    public async Task T26c_NoStaff_409()
    {
        var svc = new Mock<IPriorityConciergeCallService>();
        svc.Setup(s => s.CreateCustomerIntentAsync(It.IsAny<Guid>(), It.IsAny<CreatePriorityCallIntentRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PriorityConciergeIntentResult(false, PriorityConciergeIntentError.NoEligibleStaff, null));

        var c = CreateController(svc, CustomerG, customerToken: "tok");
        var r = await c.CreateIntent(new CreateConciergeCallIntentBody(TenantG, SessionG, "audio", 0, null), default);
        Assert.IsType<ConflictObjectResult>(r);
    }

    [Fact(DisplayName = "T26d: staff-intent — staff JWT → 200; escalation ≥1 rate-limited → 429")]
    public async Task T26d_StaffIntent_And_EscalationRateLimit()
    {
        var svc = new Mock<IPriorityConciergeCallService>();
        svc.Setup(s => s.CreateStaffIntentAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<CreatePriorityStaffCallIntentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OkDto());
        svc.Setup(s => s.CreateCustomerIntentAsync(It.IsAny<Guid>(), It.IsAny<CreatePriorityCallIntentRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OkDto());

        // Staff intent with valid JWT.
        var c = CreateController(svc, user: StaffUser(Guid.NewGuid(), TenantG));
        var r = await c.CreateStaffIntent(new CreateStaffCallIntentBody(SessionG, "audio", null), default);
        Assert.IsType<OkObjectResult>(r);

        // Escalation ≥1 customer intents — cap 2/hour → 3rd → 429.
        var c2 = CreateController(svc, CustomerG, customerToken: "tok");
        var body = new CreateConciergeCallIntentBody(TenantG, SessionG, "audio", 1, null);
        Assert.IsType<OkObjectResult>(await c2.CreateIntent(body, default));
        Assert.IsType<OkObjectResult>(await c2.CreateIntent(body, default));
        var third = await c2.CreateIntent(body, default);
        Assert.Equal(429, (third as ObjectResult)?.StatusCode);
    }

    [Fact(DisplayName = "T27: response schema — opaque ids only, no phone/email/name")]
    public async Task T27_Response_No_PII()
    {
        var svc = new Mock<IPriorityConciergeCallService>();
        svc.Setup(s => s.CreateCustomerIntentAsync(It.IsAny<Guid>(), It.IsAny<CreatePriorityCallIntentRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OkDto());

        var c = CreateController(svc, CustomerG, customerToken: "tok");
        var r = await c.CreateIntent(new CreateConciergeCallIntentBody(TenantG, SessionG, "audio", 0, null), default);

        var ok = Assert.IsType<OkObjectResult>(r);
        var json = JsonSerializer.Serialize(ok.Value,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fullName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("customerName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("grantId", json);
        Assert.Contains("voiceContextReference", json);
    }
}
