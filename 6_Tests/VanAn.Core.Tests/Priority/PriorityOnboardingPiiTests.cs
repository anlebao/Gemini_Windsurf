using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Services.Priority;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6D T6 + audit gap S4 / AC-2.1.11: PII minimization tại staff-facing boundary —
/// response về browser KHÔNG chứa customerId/fullName/phone kể cả khi gateway internal
/// trả đủ (service-to-service surface được phép có, browser surface thì không).
/// </summary>
public class PriorityOnboardingPiiTests
{
    private static readonly Guid TenantX = Guid.Parse("22000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Staff1 = Guid.Parse("22000000-0000-0000-0000-000000000051");
    private static readonly Guid CustomerX = Guid.Parse("22000000-0000-0000-0000-0000000000c1");

    private static PriorityOnboardingController CreateController(
        Mock<IPriorityOnboardingGatewayClient> gateway, string role = "Staff")
    {
        var features = new Mock<IShopFeatureSettingsService>();
        features.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var controller = new PriorityOnboardingController(gateway.Object, features.Object, OnboardingGateOn());
        var claims = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("tenant_id", TenantX.ToString()),
            new Claim("sub", Staff1.ToString()),
            new Claim(ClaimTypes.Role, role),
        }, "test"));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claims }
        };
        return controller;
    }

    // C3: onboarding surface yêu cầu cả Priority_Enabled + mechanism StaffAssistedOnboarding —
    // mặc định gate ON cho các test PII (gate-OFF case cover ở controller-level tests riêng).
    private static IPriorityMechanismGate OnboardingGateOn()
    {
        var gate = new Mock<IPriorityMechanismGate>();
        gate.Setup(g => g.IsActiveAsync(
                It.IsAny<PriorityMechanism>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return gate.Object;
    }

    private static string Serialize(object? value)
        => JsonSerializer.Serialize(value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    // T6a: sale-link response không leak customerId dù gateway trả về
    [Fact]
    public async Task CreateLink_ResponseStripsCustomerId()
    {
        var gateway = new Mock<IPriorityOnboardingGatewayClient>();
        // Gateway internal surface trả customerId (service-to-service) — proxy phải strip.
        gateway.Setup(g => g.CreateOnboardingLinkAsync(TenantX, Staff1, "0901234567", "vip-ticket-week", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OnboardingLinkResult(true, null, CustomerX, "https://priority-demo.timlathay.com/priority/magic/t/tok", false, 1800));

        var controller = CreateController(gateway);
        var action = await controller.CreateLink(
            new PriorityOnboardingController.LinkRequest("0901234567", "vip-ticket-week"), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var json = Serialize(ok.Value);
        json.Should().NotContain(CustomerX.ToString(), "customerId không được leak về browser");
        json.Should().NotContain("customerId");
        json.Should().Contain("magicUrl");
    }

    // T6b: staff check-in response chỉ session status — không customerId/phone
    [Fact]
    public async Task StaffCheckin_ResponseContainsNoPii()
    {
        var gateway = new Mock<IPriorityOnboardingGatewayClient>();
        gateway.Setup(g => g.StaffCheckinAsync(TenantX, Staff1, "0901234567", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StaffCheckinResult(true, null, Guid.NewGuid(), false));

        var controller = CreateController(gateway);
        var action = await controller.StaffCheckin(
            new PriorityOnboardingController.StaffCheckinRequest("0901234567"), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var json = Serialize(ok.Value);
        json.Should().NotContain("customerId");
        json.Should().NotContain("phone");
        json.Should().NotContain("fullName");
        json.Should().Contain("sessionId");
    }

    // T6c: grant response không chứa customerId
    [Fact]
    public async Task Grant_ResponseStripsCustomerId()
    {
        var gateway = new Mock<IPriorityOnboardingGatewayClient>();
        gateway.Setup(g => g.CreateGrantAsync(TenantX, Staff1, "0901234567", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GrantResult(true, null, Guid.NewGuid(), 50_000m, DateTime.UtcNow.AddDays(30), 1, 20));

        var controller = CreateController(gateway, role: "Owner");
        var action = await controller.CreateGrant(
            new PriorityOnboardingController.GrantRequest("0901234567", "Khách quen lâu năm của quán"), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var json = Serialize(ok.Value);
        json.Should().NotContain("customerId");
    }

    // T2 PR6D regression: staff thường grant → 403 owner_only
    [Fact]
    public async Task Grant_StaffRole_Forbidden()
    {
        var gateway = new Mock<IPriorityOnboardingGatewayClient>();
        var controller = CreateController(gateway, role: "Staff");
        var action = await controller.CreateGrant(
            new PriorityOnboardingController.GrantRequest("0901234567", "Lý do đủ dài để pass validation"), CancellationToken.None);

        var forbid = action.Should().BeOfType<ObjectResult>().Subject;
        forbid.StatusCode.Should().Be(403);
        gateway.Verify(g => g.CreateGrantAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // T7 PR6D regression: tenant toggle OFF → endpoint reject trước khi gọi gateway
    [Fact]
    public async Task CreateLink_PriorityDisabled_NotFound()
    {
        var gateway = new Mock<IPriorityOnboardingGatewayClient>();
        var features = new Mock<IShopFeatureSettingsService>();
        features.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var controller = new PriorityOnboardingController(gateway.Object, features.Object, OnboardingGateOn());
        var claims = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("tenant_id", TenantX.ToString()),
            new Claim("sub", Staff1.ToString()),
            new Claim(ClaimTypes.Role, "Staff"),
        }, "test"));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claims }
        };

        var action = await controller.CreateLink(
            new PriorityOnboardingController.LinkRequest("0901234567", "vip-ticket-week"), CancellationToken.None);

        action.Should().BeOfType<NotFoundObjectResult>();
        gateway.Verify(g => g.CreateOnboardingLinkAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
