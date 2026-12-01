using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// PU3: hot-moment opt-in — POST /api/customer-profile/email-optin + GET optin-status.
/// Email opt-in lưu trên Customer.Email + EmailOptIn (single opt-in v1).
/// </summary>
public class CustomerProfileEmailOptInTests
{
    private static readonly Guid CustomerId = Guid.Parse("00000000-0000-0000-0000-00000000c01a");
    private static readonly TenantId TenantA = new(Guid.Parse("00000000-0000-0000-0000-0000000000a1"));

    private static CustomerProfileController BuildController(
        Mock<ICustomerTokenService> tokenMock,
        Mock<ICustomerRepository> repoMock)
    {
        var missionMock = new Mock<IMissionService>();
        return new CustomerProfileController(
            tokenMock.Object,
            repoMock.Object,
            missionMock.Object,
            NullLogger<CustomerProfileController>.Instance);
    }

    private static Mock<ICustomerTokenService> TokenReturning(Guid? customerId)
    {
        var mock = new Mock<ICustomerTokenService>();
        mock.Setup(t => t.ValidateToken(It.IsAny<string>())).Returns(customerId);
        return mock;
    }

    // PU3-T1: token hợp lệ + email hợp lệ → Email + EmailOptIn lưu đúng
    [Fact(DisplayName = "PU3-T1: email hợp lệ → Customer.Email + EmailOptIn=true được lưu")]
    public async Task EmailOptIn_ValidEmail_SetsOptIn()
    {
        var customer = new Customer(TenantA, "Khách A", "0900000001");
        var repoMock = new Mock<ICustomerRepository>();
        repoMock.Setup(r => r.GetByIdAsync(CustomerId)).ReturnsAsync(customer);

        var ctrl = BuildController(TokenReturning(CustomerId), repoMock);
        var result = await ctrl.SetEmailOptIn("tok", new EmailOptInRequest { Email = "khach@example.com" });

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("khach@example.com", customer.Email);
        Assert.True(customer.EmailOptIn);
        Assert.NotNull(customer.EmailOptInAt);
        repoMock.Verify(r => r.UpdateAsync(customer), Times.Once);
    }

    // PU3-T2: email sai format → 400, không ghi DB
    [Theory(DisplayName = "PU3-T2: email sai format → 400, không UpdateAsync")]
    [InlineData("khong-phai-email")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a@")]
    public async Task EmailOptIn_InvalidEmail_Returns400(string badEmail)
    {
        var customer = new Customer(TenantA, "Khách A", "0900000001");
        var repoMock = new Mock<ICustomerRepository>();
        repoMock.Setup(r => r.GetByIdAsync(CustomerId)).ReturnsAsync(customer);

        var ctrl = BuildController(TokenReturning(CustomerId), repoMock);
        var result = await ctrl.SetEmailOptIn("tok", new EmailOptInRequest { Email = badEmail });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.False(customer.EmailOptIn);
        repoMock.Verify(r => r.UpdateAsync(It.IsAny<Customer>()), Times.Never);
    }

    // PU3-T3: token sai → 401
    [Fact(DisplayName = "PU3-T3: token không hợp lệ → 401")]
    public async Task EmailOptIn_BadToken_Returns401()
    {
        var repoMock = new Mock<ICustomerRepository>();
        var ctrl = BuildController(TokenReturning(null), repoMock);

        var result = await ctrl.SetEmailOptIn("bad-tok", new EmailOptInRequest { Email = "a@b.com" });

        Assert.IsType<UnauthorizedObjectResult>(result);
        repoMock.Verify(r => r.GetByIdAsync(It.IsAny<Guid>()), Times.Never);
    }

    // PU3-T4: idempotent — opt-in lần 2 vẫn OK, state đúng
    [Fact(DisplayName = "PU3-T4: opt-in lần 2 → idempotent, vẫn 200 + state đúng")]
    public async Task EmailOptIn_SecondTime_Idempotent()
    {
        var customer = new Customer(TenantA, "Khách A", "0900000001");
        customer.SetEmailOptIn("old@example.com");
        var repoMock = new Mock<ICustomerRepository>();
        repoMock.Setup(r => r.GetByIdAsync(CustomerId)).ReturnsAsync(customer);

        var ctrl = BuildController(TokenReturning(CustomerId), repoMock);
        var result = await ctrl.SetEmailOptIn("tok", new EmailOptInRequest { Email = "new@example.com" });

        Assert.IsType<OkObjectResult>(result);
        Assert.True(customer.EmailOptIn);
        Assert.Equal("new@example.com", customer.Email); // update email mới nhất
        repoMock.Verify(r => r.UpdateAsync(customer), Times.Once);
    }

    // PU3-T5: optin-status trả đúng trạng thái
    [Fact(DisplayName = "PU3-T5: GET optin-status → trả emailOptIn đúng")]
    public async Task OptInStatus_ReturnsFlag()
    {
        var optedIn = new Customer(TenantA, "Khách A", "0900000001");
        optedIn.SetEmailOptIn("a@b.com");
        var guest = new Customer(TenantA, "Khách B", "0900000002");

        var repoMock = new Mock<ICustomerRepository>();
        repoMock.Setup(r => r.GetByIdAsync(CustomerId)).ReturnsAsync(optedIn);
        var ctrl = BuildController(TokenReturning(CustomerId), repoMock);

        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetOptInStatus("tok"));
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("\"emailOptIn\":true", json);

        // guest chưa opt-in → false
        repoMock.Setup(r => r.GetByIdAsync(CustomerId)).ReturnsAsync(guest);
        var ok2 = Assert.IsType<OkObjectResult>(await ctrl.GetOptInStatus("tok"));
        var json2 = System.Text.Json.JsonSerializer.Serialize(ok2.Value);
        Assert.Contains("\"emailOptIn\":false", json2);
    }
}
