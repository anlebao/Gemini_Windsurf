using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Entities;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (SRS D1): counter mã lấy đồ per-tenant per-day — application layer.
/// 1 row / (tenant, ngày). Atomic increment qua concurrency token (Counter = IsConcurrencyToken)
/// + retry — KHÔNG dùng raw SQL (guard cross-provider). Mã = "A" + Counter dạng 3 số (A001..A999),
/// reset mỗi ngày. KHÔNG phải domain entity (không nằm trong Domain.cs) — precedent
/// <see cref="ShopFeatureSettingsEntity"/>. PG-only: ShopERPDbContext không map.
/// </summary>
public class PickupCodeCounterEntity : BaseEntity
{
    /// <summary>Ngày dạng yyyy-MM-dd (UTC) — counter reset theo ngày.</summary>
    public string Day { get; private set; } = string.Empty;

    /// <summary>Giá trị counter hiện tại — concurrency token để race-safe.</summary>
    public int Counter { get; private set; }

    protected PickupCodeCounterEntity() { } // EF

    public PickupCodeCounterEntity(TenantId tenantId, string day, int counter = 0)
        : base(tenantId)
    {
        Day = day;
        Counter = counter;
    }

    public void SetCounter(int counter)
    {
        Counter = counter;
        UpdateAudit();
    }
}