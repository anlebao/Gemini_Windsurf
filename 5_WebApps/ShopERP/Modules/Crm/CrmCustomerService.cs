using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Modules.CustomerContext;

namespace VanAn.ShopERP.Modules.Crm;

/// <summary>
/// CRM-1 (D1): Customer 360 aggregation — trang /admin/customers/{id}.
/// Store reality (master plan): Customer/Order/LoyaltyRewards/Voucher/RedemptionRecord/CustomerContext
/// đều trong ShopERP per-tenant SQLite → aggregate local, không cần Gateway call.
/// Tenant: ITenantProvider ambient; repos đã tenant-filtered — KHÔNG IgnoreQueryFilters (R4).
/// </summary>
public class CrmCustomerService(
    ICustomerRepository customerRepository,
    ICustomerContextService customerContextService,
    IOrderRepository orderRepository,
    ILoyaltyRewardsService loyaltyRewardsService,
    IRedemptionService redemptionService,
    IPromoCampaignService promoCampaignService,
    ITenantProvider tenantProvider,
    ILogger<CrmCustomerService> logger) : ICrmCustomerService
{
    /// <summary>D1: đơn hàng gần đây hiển thị tối đa 20.</summary>
    private const int RecentOrdersTake = 20;

    public async Task<CustomerDetailDto?> GetDetailAsync(Guid customerId, CancellationToken ct = default)
    {
        // Tenant-scoped gate: khách không tồn tại / đã xóa / thuộc tenant khác → null (404-state).
        Customer? customer = await customerRepository.GetByIdAsync(customerId);
        if (customer is null)
        {
            return null;
        }

        Guid tenantGuid = tenantProvider.TenantId;
        var tenantId = new TenantId(tenantGuid);

        // Ngữ cảnh tại quầy (nhãn gu, ghi chú, xe quen, lần ghé) — null khi khách chưa có dữ liệu.
        CustomerContextDto? context = await customerContextService.GetContextAsync(
            tenantGuid, customerId, customer.DeviceId, plate: null, ct);

        var orders = await orderRepository.GetByCustomerIdAsync(customerId, tenantId, RecentOrdersTake, ct);

        // Điểm thưởng của tenant hiện tại (luật Silo — 1 row per (customer, tenant)).
        LoyaltyRewards? rewards = await loyaltyRewardsService.GetCustomerRewardsAsync(customerId);

        var vouchers = await redemptionService.GetCustomerVouchersAsync(customerId);
        var redemptions = await redemptionService.GetCustomerRedemptionsAsync(customerId);
        var campaigns = await promoCampaignService.GetCampaignsForCustomerAsync(customerId);

        // Batch resolve tên quà (CatalogItemId → ProductName) — tránh N+1 trong section Đổi quà.
        var catalogNames = new Dictionary<Guid, string>();
        foreach (Guid catalogItemId in redemptions.Select(r => r.CatalogItemId).Distinct())
        {
            RedemptionCatalogItem? item = await redemptionService.GetCatalogItemAsync(catalogItemId);
            if (item is not null)
            {
                catalogNames[catalogItemId] = item.ProductName;
            }
            else
            {
                logger.LogWarning("CRM-1: catalog item {CatalogItemId} không tìm thấy (customer {CustomerId})",
                    catalogItemId, customerId);
            }
        }

        return new CustomerDetailDto
        {
            Profile = customer,
            Context = context,
            RecentOrders = orders.ToList(),
            PointBalance = rewards?.PointBalance ?? 0,
            Vouchers = vouchers,
            Redemptions = redemptions,
            Campaigns = campaigns,
            CatalogItemNames = catalogNames
        };
    }
}
