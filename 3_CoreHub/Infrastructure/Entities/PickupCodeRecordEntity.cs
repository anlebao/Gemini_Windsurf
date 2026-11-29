using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Entities;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (SRS D1): mã lấy đồ gán cho 1 order — application layer.
/// PK = OrderId (Single-Identity pattern: Id == business key). Khách tra cứu qua
/// GET /api/public/orders/{id} (Join mã). ShopERP đọc qua NATS payload cho seller board (W2).
/// PG-only: ShopERPDbContext không map.
/// </summary>
public class PickupCodeRecordEntity : BaseEntity
{
    /// <summary>Mã lấy đồ dạng "A001" — đọc bằng miệng (D1).</summary>
    public string Code { get; private set; } = string.Empty;

    protected PickupCodeRecordEntity() { } // EF

    public PickupCodeRecordEntity(TenantId tenantId, Guid orderId, string code)
        : base(tenantId)
    {
        Id = orderId; // Single-Identity: PK == business key
        Code = code;
    }
}