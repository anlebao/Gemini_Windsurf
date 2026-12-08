namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Loại bút toán sổ vốn góp.
    /// Sổ append-only — mọi thay đổi vốn góp là 1 entry mới (Luật HTX 2023 Đ74–Đ75).
    /// </summary>
    public enum CoopCapitalEntryKind
    {
        /// <summary>Góp vốn (tiền/tài sản vào) — Amount lưu dương.</summary>
        Contribution = 1,
        /// <summary>Hoàn trả vốn (rút/thôi thành viên) — Amount lưu ÂM (service truyền dương, factory đảo dấu).</summary>
        Return = 2,
        /// <summary>Điều chỉnh sổ (sai sót kế toán) — Amount signed tự do, khác 0.</summary>
        Adjustment = 3,
    }

    /// <summary>Loại tài sản góp vốn — Luật HTX 2023 Đ75 (giấy chứng nhận phần vốn góp ghi loại tài sản).</summary>
    public enum CoopAssetType
    {
        /// <summary>Tiền (VNĐ) — phổ biến nhất.</summary>
        Cash = 1,
        /// <summary>Hiện vật (tài sản hữu hình: đất, máy móc, hàng hóa...).</summary>
        InKind = 2,
        /// <summary>Quyền sở hữu trí tuệ / tài sản vô hình có định giá.</summary>
        IntellectualProperty = 3,
        /// <summary>Tài sản khác theo Điều lệ.</summary>
        Other = 4,
    }

    /// <summary>
    /// Chức danh quản trị HTX — Luật HTX 2023 Đ62.
    /// Ràng buộc pháp lý (enforce ở domain factory + service):
    /// - Chỉ <see cref="Director"/> được phép thuê ngoài (ExternalName, không MemberId) — Đ62.2a.
    /// - BoardMember/Controller/Chairperson BẮT BUỘC là thành viên chính thức — Đ62.1a, Đ62.3a.
    /// - Kiêm nhiệm cấm: HĐQT ≠ BKS/kế toán trưởng/thủ quỹ; kiểm soát viên ≠ chức danh quản lý —
    ///   Đ62.1b/Đ62.2b/Đ62.3b — validate ở service (cần query roster).
    /// </summary>
    public enum CoopGovernanceRole
    {
        /// <summary>Chủ tịch Hội đồng quản trị — bắt buộc OfficialMember.</summary>
        Chairperson = 1,
        /// <summary>Thành viên Hội đồng quản trị — bắt buộc OfficialMember.</summary>
        BoardMember = 2,
        /// <summary>Giám đốc — CHỈ chức danh này được thuê ngoài (Đ62.2a).</summary>
        Director = 3,
        /// <summary>Kiểm soát viên / thành viên Ban kiểm soát — bắt buộc OfficialMember (Đ62.3a).</summary>
        Controller = 4,
    }

    /// <summary>
    /// Cooperative Economic Engine CE-1.2 (2026-12-08): Lifecycle nghị quyết phân phối.
    /// Approved = input bất biến cho CE-3 (sửa = draft mới + approve lại — không update chỗ).
    /// Applied = đã đưa vào 1 distribution run (CE-3 ghi nhận).
    /// </summary>
    public enum DistributionResolutionStatus
    {
        Draft = 1,
        Approved = 2,
        Applied = 3,
    }

    /// <summary>
    /// Cooperative Economic Engine CE-2.1 (2026-12-21): Nhãn phân loại giao dịch.
    /// Luật HTX 2023 Đ4.1: Internal chỉ khi HTX cung cấp SP/DV cho thành viên CHÍNH THỨC
    /// tại thời điểm giao dịch + thỏa thuận văn bản. Đ85.1: không phân tách được → toàn bộ ngoại.
    /// </summary>
    public enum TransactionLabel
    {
        /// <summary>Giao dịch nội bộ (Đ4.1) — HTX→OfficialMember, có evidence.</summary>
        Internal = 1,
        /// <summary>Giao dịch ngoại — mặc định conservative khi nghi ngờ.</summary>
        External = 2,
        /// <summary>Hỗn hợp — phải split InternalAmount + ExternalAmount = Amount (không gán nội bộ toàn bộ).</summary>
        Mixed = 3,
    }

    /// <summary>Nguồn giao dịch được phân loại — v1 = Order; mở rộng WalletTransaction/JournalEntry sau.</summary>
    public enum ClassificationSourceType
    {
        Order = 1,
    }

    /// <summary>
    /// Cooperative Economic Engine CE-2.2 (2026-12-21): Nguồn hình thành/chi quỹ HTX.
    /// Luật HTX 2023 Đ84.1 (4 nguồn quỹ) + Đ87.1 (sổ theo dõi quỹ theo NGUỒN hình thành —
    /// Source là cột bắt buộc trên mọi FundEntry, không gộp chung).
    /// </summary>
    public enum FundEntrySource
    {
        /// <summary>Trích từ thu nhập giao dịch NỘI BỘ theo tỷ lệ Điều lệ (Đ84.1a — sàn 5%/10%).</summary>
        InternalIncomeTrich = 1,
        /// <summary>Trích từ thu nhập giao dịch NGOẠI theo tỷ lệ Điều lệ (Đ84.1b).</summary>
        ExternalIncomeTrich = 2,
        /// <summary>Chuyển từ quỹ/tài sản của HTX (Đ84.1c — vd quỹ khác chuyển sang).</summary>
        AssetTransfer = 3,
        /// <summary>Quà tặng/viện trợ/đóng góp (Đ84.1d).</summary>
        Donation = 4,
        /// <summary>Chi từ quỹ — Amount ÂM (không thuộc Đ84 nguồn hình thành; theo dõi outflow).</summary>
        Usage = 5,
    }
}
