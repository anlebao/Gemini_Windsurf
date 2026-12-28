using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2C §3.4 (T12, T13): CustomerIdentityResponse additive greeting — server compute
/// GreetingDisplayName theo CanDisplayPreferredName (INV-01); preferred hợp lệ → dùng
/// preferred; invalid/NameSource sai → fallback FullName; legacy consumers ignore an toàn.
/// </summary>
public class CustomerIdentityGreetingTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static CustomerIdentityController BuildController(Customer customer)
    {
        var token = new Mock<ICustomerTokenService>();
        token.Setup(t => t.ValidateToken("tok")).Returns(CustomerX);

        var repo = new Mock<ICustomerRepository>();
        repo.Setup(r => r.GetByIdAsync(CustomerX)).ReturnsAsync(customer);

        var rewards = new LoyaltyRewards(customer.TenantId, customer.Id);
        var loyalty = new Mock<ILoyaltyRewardsService>();
        loyalty.Setup(l => l.GetOrCreateCustomerRewardsAsync(customer.Id, customer.TenantId))
            .ReturnsAsync(rewards);

        var readRouter = new LoyaltyReadRouter(null, null, NullLogger<LoyaltyReadRouter>.Instance);

        return new CustomerIdentityController(
            Mock.Of<IOtpService>(),
            token.Object,
            repo.Object,
            loyalty.Object,
            Mock.Of<IMissionService>(),
            Mock.Of<ICustomerMergeService>(),
            Mock.Of<IOutboxRepository>(),
            readRouter,
            Mock.Of<ICustomerOtpDelivery>(),
            new VanAn.ShopERP.Infrastructure.ShopERPDbContext(
                new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VanAn.ShopERP.Infrastructure.ShopERPDbContext>()
                    .UseSqlite("Data Source=:memory:").Options),
            new ConfigurationBuilder().Build(),
            NullLogger<CustomerIdentityController>.Instance);
    }

    private static Customer NewCustomer()
    {
        var c = new Customer(new TenantId(TenantA), "Le Van Nam", "0909000111");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(c, CustomerX);
        return c;
    }

    // ── T12: preferred hợp lệ → greeting = preferred ─────────────────────────

    [Fact(DisplayName = "T12: PreferredName hợp lệ (source Customer) → GreetingDisplayName=PreferredName")]
    public async Task T12_Preferred_Used()
    {
        var customer = NewCustomer();
        customer.SetPreferredName("Nam", "anh", CustomerNameSource.Customer);

        var ctrl = BuildController(customer);
        var r = await ctrl.GetMe("tok");

        var ok = Assert.IsType<OkObjectResult>(r);
        var dto = Assert.IsType<CustomerIdentityResponse>(ok.Value);
        dto.PreferredName.Should().Be("Nam");
        dto.Salutation.Should().Be("anh");
        dto.GreetingDisplayName.Should().Be("Nam");
    }

    // ── T13: preferred invalid → fallback FullName ───────────────────────────

    [Fact(DisplayName = "T13: NameSource=Imported (INV-01) → GreetingDisplayName=FullName")]
    public async Task T13_ImportedSource_FallbackFullName()
    {
        var customer = NewCustomer();
        customer.SetPreferredName("Ghost", null, CustomerNameSource.Imported);
        customer.CanDisplayPreferredName.Should().BeFalse();

        var ctrl = BuildController(customer);
        var r = await ctrl.GetMe("tok");

        var ok = Assert.IsType<OkObjectResult>(r);
        var dto = Assert.IsType<CustomerIdentityResponse>(ok.Value);
        dto.GreetingDisplayName.Should().Be("Le Van Nam");
    }

    [Fact(DisplayName = "T13b: chưa set preferred → GreetingDisplayName=FullName; additive fields non-null safe")]
    public async Task T13b_NoPreferred_Fallback()
    {
        var customer = NewCustomer();
        var ctrl = BuildController(customer);
        var r = await ctrl.GetMe("tok");

        var dto = Assert.IsType<CustomerIdentityResponse>(Assert.IsType<OkObjectResult>(r).Value);
        dto.GreetingDisplayName.Should().Be("Le Van Nam");
        dto.PreferredName.Should().BeNull();
        dto.Salutation.Should().BeNull();
        // Không lộ NameSource ra client (§3.4 MVP).
        var json = System.Text.Json.JsonSerializer.Serialize(dto);
        json.ToLowerInvariant().Should().NotContain("namesource");
    }
}
