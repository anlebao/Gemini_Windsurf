using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Modules.Crm;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// CRM-5 (task_crm5_integration_ui): CustomerList integration tests —
/// retention strip chips, saved-segment controls, detail link, batch point load.
/// </summary>
public class CustomerListTests : ComponentTestBase
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private Customer _customer = null!;

    private void RegisterServices()
    {
        var customer = new Customer(new TenantId(TenantA), "Nguyễn Văn A", "0909000111");
        _customer = customer;

        var customerRepo = new Mock<ICustomerRepository>();
        customerRepo.Setup(r => r.GetAllActiveAsync()).ReturnsAsync(new List<Customer> { customer });
        Services.AddSingleton(customerRepo.Object);

        var segSvc = new Mock<ICustomerSegmentationService>();
        segSvc.Setup(s => s.GetCustomersBySegmentAsync(It.IsAny<CustomerSegmentCriteria>()))
            .ReturnsAsync(new List<Customer> { customer });
        Services.AddSingleton(segSvc.Object);

        var rewards = new Mock<ILoyaltyRewardsService>();
        rewards.Setup(s => s.GetAllRewardsAsync())
            .ReturnsAsync(new List<LoyaltyRewards> { new(new TenantId(TenantA), customer.Id) });
        Services.AddSingleton(rewards.Object);

        var pushRepo = new Mock<IPushSubscriptionRepository>();
        pushRepo.Setup(r => r.GetAllActiveAsync()).ReturnsAsync(new List<PushSubscription>());
        Services.AddSingleton(pushRepo.Object);

        var promoSvc = new Mock<IPromoCampaignService>();
        Services.AddSingleton(promoSvc.Object);

        var crmSeg = new Mock<ICrmSegmentService>();
        crmSeg.Setup(s => s.GetAutoTagCountsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SegmentCount>
            {
                new("at_risk", "Sắp mất", 3),
                new("dormant", "Ngủ đông", 1),
                new("birthday", "Sinh nhật tháng này", 2),
            });
        crmSeg.Setup(s => s.GetSavedSegmentsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SavedSegment>
            {
                new(Guid.NewGuid(), "VIP tháng này", new CustomerSegmentCriteria(MinTotalSpent: 1_000_000m)),
            });
        crmSeg.Setup(s => s.GetCustomersByTagAsync("at_risk", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Customer> { customer });
        Services.AddSingleton(crmSeg.Object);
    }

    [Fact]
    public void RetentionStrip_RendersChips_WithCounts()
    {
        RegisterServices();
        var cut = RenderComponent<CustomerList>();
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='retention-strip']").Should().NotBeNull();
            cut.Find("[data-testid='tag-chip-at_risk']").TextContent.Should().Contain("Sắp mất");
            cut.Find("[data-testid='tag-chip-at_risk']").TextContent.Should().Contain("3");
        });
    }

    [Fact]
    public void CustomerRow_HasDetailLink_ToCustomer360()
    {
        RegisterServices();
        var cut = RenderComponent<CustomerList>();
        cut.WaitForAssertion(() =>
        {
            var link = cut.Find("[data-testid='customer-detail-link']");
            link.GetAttribute("href").Should().Be($"/admin/customers/{_customer.Id}");
        });
    }

    [Fact]
    public void SavedSegments_Dropdown_ShowsSavedItems()
    {
        RegisterServices();
        var cut = RenderComponent<CustomerList>();
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='saved-segment-select']").TextContent.Should().Contain("VIP tháng này");
            cut.Find("[data-testid='saved-segment-name']").Should().NotBeNull();
        });
    }
}
