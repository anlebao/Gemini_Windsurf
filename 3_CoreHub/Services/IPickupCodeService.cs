namespace VanAn.CoreHub.Services;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (SRS D1): mã lấy đồ — application layer, KHÔNG đụng Order/domain.
/// Counter per-tenant per-day, reset mỗi ngày, format "A001" (đọc bằng miệng).
/// </summary>
public interface IPickupCodeService
{
    /// <summary>Lấy mã cho order — sinh mới nếu chưa có (idempotent theo orderId).</summary>
    Task<string> GetOrCreateCodeAsync(Guid tenantId, Guid orderId, CancellationToken ct = default);

    /// <summary>Tra mã theo order (public tracking — IgnoreQueryFilters vì anonymous).</summary>
    Task<string?> GetCodeByOrderIdAsync(Guid orderId, CancellationToken ct = default);
}