using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Modules.CustomerContext;

namespace VanAn.ShopERP.Modules.Crm;

/// <summary>
/// CRM-1 (D1): Customer 360 aggregation — cửa vào duy nhất của trang /admin/customers/{id}.
/// Gộp profile + customer context + đơn gần đây + điểm thưởng + voucher/đổi quà + chiến dịch đã nhận.
/// Mọi truy vấn đi qua repository/service tenant-scoped hiện có — KHÔNG IgnoreQueryFilters (R4).
/// </summary>
public interface ICrmCustomerService
{
    /// <summary>
    /// Hồ sơ 360 của 1 khách. Trả null khi khách không tồn tại hoặc thuộc tenant khác
    /// (ICustomerRepository.GetByIdAsync đã lọc tenant + soft-delete — safe để suy ra 404-state).
    /// </summary>
    Task<CustomerDetailDto?> GetDetailAsync(Guid customerId, CancellationToken ct = default);
}

/// <summary>CRM-1: flat DTO — mỗi field tương ứng 1 section của trang Customer 360.</summary>
public sealed record CustomerDetailDto
{
    /// <summary>① Hồ sơ — entity Customer (tên/SĐT/email/hạng/định danh/sinh nhật/tổng chi/lần mua cuối).</summary>
    public required Customer Profile { get; init; }

    /// <summary>①/② Ngữ cảnh tại quầy — VisitCount, LastVisitAt, PlateNormalized, Labels, StaffNote. Null khi chưa có dữ liệu context.</summary>
    public CustomerContextDto? Context { get; init; }

    /// <summary>③ Đơn hàng gần đây (mới nhất trước, tối đa 20).</summary>
    public IReadOnlyList<Order> RecentOrders { get; init; } = Array.Empty<Order>();

    /// <summary>① Điểm thưởng hiện tại của khách tại tenant này (LoyaltyRewards.PointBalance; 0 nếu chưa có ví).</summary>
    public int PointBalance { get; init; }

    /// <summary>④ Voucher khách đang giữ (mọi trạng thái — UI tự hiển thị Active/Used/Expired).</summary>
    public IReadOnlyList<Voucher> Vouchers { get; init; } = Array.Empty<Voucher>();

    /// <summary>⑤ Lịch sử đổi quà (RedemptionRecord — gồm cả grant từ chiến dịch, Source="Campaign").</summary>
    public IReadOnlyList<RedemptionRecord> Redemptions { get; init; } = Array.Empty<RedemptionRecord>();

    /// <summary>⑥ Chiến dịch khách đã nhận (kèm trạng thái per-recipient), mới nhất trước.</summary>
    public IReadOnlyList<CustomerCampaignEntry> Campaigns { get; init; } = Array.Empty<CustomerCampaignEntry>();

    /// <summary>⑤ CatalogItemId → tên quà — resolve batch qua IRedemptionService.GetCatalogItemAsync (không N+1).</summary>
    public IReadOnlyDictionary<Guid, string> CatalogItemNames { get; init; } = new Dictionary<Guid, string>();
}
