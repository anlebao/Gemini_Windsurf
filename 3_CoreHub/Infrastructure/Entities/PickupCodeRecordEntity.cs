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

    /// <summary>CAFE TAKE-AWAY FR-S3: ETA phút do bếp chọn ([5/10/15] trên board) —
    /// đồng bộ ShopERP → PG qua outbox event OrderEtaSet → hiện trên Pickup Ticket.
    /// Null = chưa set.</summary>
    public int? EtaMinutes { get; private set; }

    protected PickupCodeRecordEntity() { } // EF

    public PickupCodeRecordEntity(TenantId tenantId, Guid orderId, string code)
        : base(tenantId)
    {
        Id = orderId; // Single-Identity: PK == business key
        Code = code;
    }

    /// <summary>FR-S3: cập nhật ETA (idempotent — set lại nhiều lần OK).</summary>
    public void SetEtaMinutes(int minutes)
    {
        if (minutes <= 0) return;
        EtaMinutes = minutes;
        UpdateAudit();
    }
}