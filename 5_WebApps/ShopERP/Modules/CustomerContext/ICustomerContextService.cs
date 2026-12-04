using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// Customer Context CC-W1 — cửa vào duy nhất của module (D14).
/// Mọi trang/component khác phải đi qua interface này; không đọc DbSet trực tiếp.
/// </summary>
public interface ICustomerContextService
{
    /// <summary>
    /// Card ngữ cảnh 1 lần gọi. Resolve theo customerId → deviceId.
    /// Trả null khi không có dữ liệu (UI render empty state — FR-CX-4).
    /// </summary>
    Task<CustomerContextDto?> GetContextAsync(
        Guid tenantId, Guid? customerId, Guid? deviceId, string? plate = null, CancellationToken ct = default);

    /// <summary>
    /// CC-W2 (FR-VS-4): gắn khách cho lần đến gần nhất của biển số ([Gán khách]).
    /// Trả false khi không tìm thấy visit, khách không thuộc tenant, hoặc visit đã gán người khác.
    /// </summary>
    Task<bool> AssignCustomerAsync(
        Guid tenantId, string plate, Guid customerId, CancellationToken ct = default);

    /// <summary>FR-NM-4: nhân viên đặt/sửa danh xưng (NameSource = StaffConfirmed).</summary>
    Task<bool> SetNameAsync(
        Guid tenantId, Guid customerId, string? preferredName, string? salutation,
        Guid? staffId, CancellationToken ct = default);

    /// <summary>CC-W4-V6-3: personel profil formu — ad, telefon, doğum yılı, ghi chü.</summary>
    Task<bool> UpdateCustomerProfileAsync(
        Guid tenantId, Guid customerId, string? fullName, string? phoneNumber,
        int? birthYear, string? staffNote, CancellationToken ct = default);

    /// <summary>Tìm khách trong tenant theo tên (W1: tên; W2 bổ sung 4 số cuối SĐT).</summary>
    Task<List<CustomerSearchResultDto>> SearchAsync(
        Guid tenantId, string query, int take = 10, CancellationToken ct = default);

    // === CC-W3 (nhãn gu + sự cố) ===

    /// <summary>Sinh đề xuất nhãn (Proposed) từ rule; trả số nhãn mới.</summary>
    Task<int> ProposeLabelsAsync(Guid tenantId, Guid customerId, CancellationToken ct = default);

    Task<bool> ConfirmLabelAsync(Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default);
    Task<bool> RejectLabelAsync(Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default);

/// <summary>CC-W4-V6: ghi chú arrival của bảo vệ (JSON ≤500) — cập nhật visit mới nhất theo session.</summary>
    Task<StoreVisitEvent?> SetArrivalNoteAsync(
        Guid tenantId, Guid vehicleSessionId, string? arrivalNoteJson, CancellationToken ct = default);

        /// <summary>CC-W4: danh sách lượt ghé gần đây (panel 'Vừa ghé') — mới nhất trước.</summary>
    Task<List<RecentArrivalDto>> GetRecentArrivalsAsync(
        Guid tenantId, TimeSpan within, int take = 20, CancellationToken ct = default);

    Task<bool> RecordIncidentAsync(
        Guid tenantId, Guid? customerId, IncidentCategory category,
        IncidentSeverity severity, string description, CancellationToken ct = default);
}
