using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// PA-10 (edge cell, FR-9): cấp số biên lai local "RC-&lt;cellcode&gt;-&lt;seq&gt;" tại
    /// payment-confirmation. Implementation sống ở ShopERP (cell) — stage sequence row trên
    /// CÙNG ShopERPDbContext với order update để SaveChanges của caller commit atomic
    /// (order paid + số đã dùng cùng commit → rollback không đốt số → gap-free).
    /// Central/Gateway không đăng ký implementation → OrderService nhận null → giữ nguyên
    /// hành vi cũ (không cấp số local).
    /// </summary>
    public interface ILocalReceiptNumberService
    {
        /// <summary>Cell code của box đang chạy; null/empty khi không cấu hình (non-cell deploy).</summary>
        string? CellCode { get; }

        /// <summary>
        /// Stage số biên lai cho order: đọc/increment CellReceiptSequence + gọi
        /// order.AssignLocalReceiptNumber — cả hai nằm trong change tracker của cùng
        /// DbContext. Trả số đã cấp, hoặc số hiện có của order (idempotent), hoặc null
        /// khi không phải cell deployment.
        /// </summary>
        Task<string?> StageReceiptNumberAsync(Order order, CancellationToken cancellationToken = default);
    }
}
