using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.Crm;

/// <summary>
/// CRM-2 (master plan D2): một auto-tag = key ổn định + label tiếng Việt + số khách khớp.
/// </summary>
public sealed record SegmentCount(string Key, string Label, int Count);

/// <summary>
/// CRM-2 (master plan D3): segment đã lưu — tên + <see cref="CustomerSegmentCriteria"/>
/// để CRM-5 đẩy thẳng vào pipeline lọc hiện có (ICustomerSegmentationService).
/// </summary>
public sealed record SavedSegment(Guid Id, string Name, CustomerSegmentCriteria Criteria);

/// <summary>
/// CRM-2 — Segmentation backend cho /admin/customers (ShopERP per-tenant SQLite).
///
/// Auto-tags (D2 — computed, KHÔNG lưu DB):
///   "new"      Khách mới            — CreatedAt trong 30 ngày gần nhất
///   "vip"      VIP                  — CustomerTier = "Gold" hoặc "Platinum"
///   "loyal"    Trung thành          — PROXY: TotalSpent &gt;= 2.000.000đ
///                                     (criteria/plan gốc muốn visit-count ≥5 nhưng
///                                     VisitCount không nằm trên Customer và
///                                     CustomerSegmentCriteria không có field đó —
///                                     dùng ngưỡng chi tiêu làm proxy, xem D2 note)
///   "at_risk"  Sắp mất              — đã từng mua, LastOrderDate ∈ [now-90d, now-30d]
///   "dormant"  Ngủ đông             — LastOrderDate &lt; now-90d (bắt buộc non-null)
///   "birthday" Sinh nhật tháng này  — Birthday.Month == tháng hiện tại
///
/// Chip → filter (CRM-5): gọi <see cref="GetCriteriaForTag"/>. Trả null khi tag KHÔNG
/// biểu diễn được bằng CustomerSegmentCriteria ("new" thiếu CreatedAt; "vip" cần
/// Gold OR Platinum nhưng CustomerTier chỉ là single-value equality). Với các tag đó
/// CRM-5 dùng <see cref="GetCustomersByTagAsync"/> (exact, cùng predicate với count)
/// hoặc render chip disabled + tooltip "Chỉ xem số lượng".
/// </summary>
public interface ICrmSegmentService
{
    /// <summary>Đếm số khách cho từng auto-tag, cùng thứ tự định nghĩa tag.</summary>
    Task<IReadOnlyList<SegmentCount>> GetAutoTagCountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Map tag → criteria mà pipeline <c>GetCustomersBySegmentAsync</c> hiểu.
    /// Hỗ trợ: at_risk (LastOrderAfter/Before), dormant (LastOrderBefore),
    /// birthday (BirthdayMonth), loyal (MinTotalSpent — proxy nên round-trip exact).
    /// Trả null cho "new" / "vip" / key lạ.
    /// </summary>
    CustomerSegmentCriteria? GetCriteriaForTag(string tagKey);

    /// <summary>
    /// Danh sách khách exact của 1 tag — dùng chung predicate với count nên kết quả
    /// luôn khớp số hiển thị trên chip. Hỗ trợ cả tag không criteria-expressible
    /// ("new", "vip"). Key lạ → list rỗng.
    /// </summary>
    Task<IReadOnlyList<Customer>> GetCustomersByTagAsync(string tagKey, CancellationToken ct = default);

    /// <summary>Segments đã lưu của tenant hiện tại (SystemSettings, key "crm.segment.{guid}").</summary>
    Task<IReadOnlyList<SavedSegment>> GetSavedSegmentsAsync(CancellationToken ct = default);

    /// <summary>Lưu segment mới; trả về bản ghi có Id để UI chọn lại sau.</summary>
    Task<SavedSegment> SaveSegmentAsync(string name, CustomerSegmentCriteria criteria, CancellationToken ct = default);

    /// <summary>Xoá segment theo Id; false khi không tồn tại (hoặc khác tenant).</summary>
    Task<bool> DeleteSegmentAsync(Guid id, CancellationToken ct = default);
}
