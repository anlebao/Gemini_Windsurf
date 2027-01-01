using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Modules.Crm;
using VanAn.ShopERP.Modules.CustomerContext;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// CRM-1 (task_crm1_customer360): Customer 360 page tests —
/// not-found state, 6 sections render với dto đầy đủ, và service aggregation
/// (null khi khách không thuộc tenant + gom đủ nguồn dữ liệu).
/// </summary>
public class CustomerDetailTests : ComponentTestBase
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid CustomerId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CatalogItemId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid CampaignId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static Mock<ICrmCustomerService> RegisterCrm(IServiceCollection services, CustomerDetailDto? dto)
    {
        var mock = new Mock<ICrmCustomerService>();
        mock.Setup(s => s.GetDetailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dto);
        services.AddSingleton(mock.Object);
        return mock;
    }

    private static CustomerDetailDto SampleDto()
    {
        var customer = new Customer(new TenantId(TenantA), "Nguyễn Văn Hùng", "0909123456", "hung@example.com");
        customer.SetBirthday(new DateTime(1990, 5, 15));

        var order = new Order(new TenantId(TenantA), customer.Id, 150000m);
        order.UpdateOrderStatus(OrderStatusId.Completed);

        var record = new RedemptionRecord(new TenantId(TenantA), customer.Id, CatalogItemId, 100);
        var voucher = new Voucher(new TenantId(TenantA), record.Id, customer.Id, "VAN-TEST1234", DateTime.UtcNow.AddDays(30));

        var context = new CustomerContextDto
        {
            CustomerId = customer.Id,
            DisplayName = "Anh Hùng",
            Tier = "Gold",
            LoyaltyPoints = 240,
            VisitCount = 7,
            LastVisitAt = new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc),
            PlateNormalized = "59X1-12345",
            StaffNote = "Khách quen sáng, thích ít đá",
            Labels =
            {
                new CustomerContextLabelDto
                {
                    Id = Guid.NewGuid(), Kind = "Like", Label = "ít đá",
                    Evidence = "3/5 đơn", Status = "Confirmed", ProposedBy = "Rule"
                },
                new CustomerContextLabelDto
                {
                    Id = Guid.NewGuid(), Kind = "Constraint", Label = "không sữa",
                    Evidence = "4/5 đơn", Status = "Confirmed", ProposedBy = "Rule"
                }
            }
        };

        return new CustomerDetailDto
        {
            Profile = customer,
            Context = context,
            RecentOrders = new List<Order> { order },
            PointBalance = 240,
            Vouchers = new List<Voucher> { voucher },
            Redemptions = new List<RedemptionRecord> { record },
            Campaigns = new List<CustomerCampaignEntry>
            {
                new(CampaignId, "Khuyến mãi mừng năm mới", "Completed", "Sent",
                    new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Utc),
                    new DateTime(2027, 1, 1, 8, 30, 0, DateTimeKind.Utc))
            },
            CatalogItemNames = new Dictionary<Guid, string> { [CatalogItemId] = "Ly sứ Vạn An" }
        };
    }

    [Fact(DisplayName = "CRM-1: khách không tồn tại → not-found state, không render sections")]
    public void Unknown_Customer_Renders_NotFound()
    {
        RegisterCrm(Services, null);

        var cut = RenderComponent<CustomerDetail>(p => p.Add(x => x.Id, CustomerId));

        cut.Find("[data-testid='customer360-notfound']");
        Assert.Contains("Không tìm thấy", cut.Markup);
    }

    [Fact(DisplayName = "CRM-1: dto đầy đủ → render đủ 6 sections với dữ liệu thật")]
    public void Populated_Dto_Renders_All_Sections()
    {
        var dto = SampleDto();
        var order = dto.RecentOrders[0];
        RegisterCrm(Services, dto);

        var cut = RenderComponent<CustomerDetail>(p => p.Add(x => x.Id, CustomerId));

        // ① Hồ sơ
        var profile = cut.Find("[data-testid='customer360-profile']");
        Assert.Contains("Nguyễn Văn Hùng", profile.TextContent);
        Assert.Contains("0909123456", profile.TextContent);
        Assert.Contains("59X1-12345", profile.TextContent);

        // ② Nhãn gu & ghi chú
        var labels = cut.Find("[data-testid='customer360-labels']");
        Assert.Contains("ít đá", labels.TextContent);
        Assert.Contains("không sữa", labels.TextContent);
        Assert.Contains("Khách quen sáng", labels.TextContent);

        // ③ Đơn hàng gần đây
        var orders = cut.Find("[data-testid='customer360-orders']");
        Assert.Contains(order.Id.ToString()[..8], orders.TextContent);
        Assert.Contains("150", orders.TextContent); // N0 phụ thuộc culture máy ("150,000" vs "150.000")
        Assert.Contains("completed", orders.TextContent);

        // ④ Voucher đang giữ
        var vouchers = cut.Find("[data-testid='customer360-vouchers']");
        Assert.Contains("VAN-TEST1234", vouchers.TextContent);

        // ⑤ Đổi quà — tên quà resolve qua CatalogItemNames
        var redemptions = cut.Find("[data-testid='customer360-redemptions']");
        Assert.Contains("Ly sứ Vạn An", redemptions.TextContent);
        Assert.Contains("Đổi điểm", redemptions.TextContent);

        // ⑥ Chiến dịch đã nhận
        var campaigns = cut.Find("[data-testid='customer360-campaigns']");
        Assert.Contains("Khuyến mãi mừng năm mới", campaigns.TextContent);
        Assert.Contains("Sent", campaigns.TextContent);
    }

    [Fact(DisplayName = "CRM-1: back link trỏ về /admin/customers")]
    public void Page_Has_Back_Link_To_Customer_List()
    {
        RegisterCrm(Services, SampleDto());

        var cut = RenderComponent<CustomerDetail>(p => p.Add(x => x.Id, CustomerId));

        var backLink = cut.Find("a[href='/admin/customers']");
        Assert.NotNull(backLink);
    }
}

/// <summary>CRM-1: CrmCustomerService aggregation — tenant gate + gom đủ nguồn.</summary>
public class CrmCustomerServiceTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid CustomerId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CatalogItemId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly Mock<ICustomerRepository> _customerRepo = new();
    private readonly Mock<ICustomerContextService> _contextService = new();
    private readonly Mock<IOrderRepository> _orderRepo = new();
    private readonly Mock<ILoyaltyRewardsService> _loyalty = new();
    private readonly Mock<IRedemptionService> _redemption = new();
    private readonly Mock<IPromoCampaignService> _promo = new();
    private readonly Mock<ITenantProvider> _tenant = new();

    private CrmCustomerService CreateService()
    {
        _tenant.Setup(t => t.TenantId).Returns(TenantA);
        return new CrmCustomerService(
            _customerRepo.Object, _contextService.Object, _orderRepo.Object,
            _loyalty.Object, _redemption.Object, _promo.Object,
            _tenant.Object, NullLogger<CrmCustomerService>.Instance);
    }

    [Fact(DisplayName = "CRM-1: customer repo trả null (không tồn tại / khác tenant) → dto null, không query các nguồn khác")]
    public async Task GetDetailAsync_Unknown_Customer_Returns_Null()
    {
        _customerRepo.Setup(r => r.GetByIdAsync(CustomerId)).ReturnsAsync((Customer?)null);

        var result = await CreateService().GetDetailAsync(CustomerId);

        Assert.Null(result);
        _orderRepo.Verify(r => r.GetByCustomerIdAsync(
            It.IsAny<Guid>(), It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _promo.Verify(s => s.GetCampaignsForCustomerAsync(It.IsAny<Guid>(), It.IsAny<int>()), Times.Never);
    }

    [Fact(DisplayName = "CRM-1: aggregate gom đủ profile/context/orders/điểm/voucher/redemption/campaign + batch catalog names")]
    public async Task GetDetailAsync_Aggregates_All_Sources()
    {
        var customer = new Customer(new TenantId(TenantA), "Trần Thị Mai", "0908111222");
        var order = new Order(new TenantId(TenantA), customer.Id, 80000m);
        var rewards = new LoyaltyRewards(new TenantId(TenantA), customer.Id);
        rewards.AddPoints(320);
        var record = new RedemptionRecord(new TenantId(TenantA), customer.Id, CatalogItemId, 100);
        var voucher = new Voucher(new TenantId(TenantA), record.Id, customer.Id, "VAN-AGG12345", DateTime.UtcNow.AddDays(30));
        var catalogItem = new RedemptionCatalogItem(new TenantId(TenantA), "Áo mưa Vạn An", 100);
        var context = new CustomerContextDto { CustomerId = customer.Id, VisitCount = 3 };
        var campaign = new CustomerCampaignEntry(Guid.NewGuid(), "Tri ân khách quen", "Completed", "Sent",
            DateTime.UtcNow, DateTime.UtcNow);

        _customerRepo.Setup(r => r.GetByIdAsync(customer.Id)).ReturnsAsync(customer);
        _contextService.Setup(s => s.GetContextAsync(
                TenantA, customer.Id, customer.DeviceId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context);
        _orderRepo.Setup(r => r.GetByCustomerIdAsync(
                customer.Id, It.IsAny<TenantId>(), 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Order> { order });
        _loyalty.Setup(s => s.GetCustomerRewardsAsync(customer.Id)).ReturnsAsync(rewards);
        _redemption.Setup(s => s.GetCustomerVouchersAsync(customer.Id))
            .ReturnsAsync(new List<Voucher> { voucher });
        _redemption.Setup(s => s.GetCustomerRedemptionsAsync(customer.Id))
            .ReturnsAsync(new List<RedemptionRecord> { record });
        _redemption.Setup(s => s.GetCatalogItemAsync(CatalogItemId)).ReturnsAsync(catalogItem);
        _promo.Setup(s => s.GetCampaignsForCustomerAsync(customer.Id, 20))
            .ReturnsAsync(new List<CustomerCampaignEntry> { campaign });

        var dto = await CreateService().GetDetailAsync(customer.Id);

        Assert.NotNull(dto);
        Assert.Same(customer, dto!.Profile);
        Assert.Same(context, dto.Context);
        Assert.Single(dto.RecentOrders);
        Assert.Equal(320, dto.PointBalance);
        Assert.Single(dto.Vouchers);
        Assert.Single(dto.Redemptions);
        Assert.Single(dto.Campaigns);
        Assert.Equal("Áo mưa Vạn An", dto.CatalogItemNames[CatalogItemId]);

        _orderRepo.Verify(r => r.GetByCustomerIdAsync(
            customer.Id,
            It.Is<TenantId>(t => t.Value == TenantA),
            20, It.IsAny<CancellationToken>()), Times.Once);
    }
}
