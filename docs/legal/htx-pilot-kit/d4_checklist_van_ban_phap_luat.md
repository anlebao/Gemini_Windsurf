# D4 — CHECKLIST VĂN BẢN PHÁP LUẬT ÁP DỤNG — PILOT G0

> Bảng tra cứu cho sale/admin/dev: văn bản → điều khoản chính → flow hệ thống chịu ảnh hưởng → task card/code chịu trách nhiệm.
> Trạng thái: draft — luật sư xác nhận phiên bản hiệu lực trước ký.

| Văn bản | Điều khoản chính áp dụng | Flow hệ thống chịu ảnh hưởng | Card/code liên quan |
|---|---|---|---|
| **Luật HTX 17/2023/QH15** (sửa Luật 142/2025) | Đ4 nguyên tắc HTX; Đ14 nội dung điều lệ; Đ26–30 thành viên; Đ59.7 quorum ≥50%; Đ61.3 >50% phiếu; Đ84 quỹ không chia + sàn ngoại ≥5%; Đ86.3a pool patronage ≥51%; Đ101 giải thể | Toàn bộ economic engine: member types, resolution, quỹ, patronage, phân phối, điều lệ mẫu | CE-1.x → CE-3.x · `HtxDistributionConfig` · `DistributionResolution` · `HtxCommonFund` · D3 |
| **NĐ 13/2023/NĐ-CP** bảo vệ dữ liệu cá nhân | Đồng ý chủ thể, quyền chủ thể, xử lý dữ liệu cá nhân | customer identity xuyên cửa hàng, member statement, statement PWA, marketing | D1 §4 · `MemberStatementController` (X-Customer-Token, IDOR-safe) |
| **NĐ 123/2020 + TT 78/2021** hóa đơn điện tử | Bắt buộc dùng HĐĐT khi bán hàng/dịch vụ | invoice flow — A2 invoice obligation | task A2 · `ViettelEInvoiceProvider` · POS/e-invoice |
| **NĐ 70/2025** HĐĐT khởi tạo từ máy tính tiền | HĐĐT từ máy tính tiền (POS) | POS tại shop, bán lẻ có in hóa đơn | task A2 · POS module |
| **TT 71/2025** kế toán hộ kinh doanh | Sổ sách HKD tối thiểu, kê khai | Shop Pro kế toán HKD, sổ HKD trên platform | ShopERP HKD book (`S2b_HKD`) |
| **TT 111/2013** (sửa đổi) TNCN | Khấu trừ 10% tại nguồn khi chi cá nhân ≥2tr/lần (thù lao, chi phí trả cá nhân) | withdrawal/payout CTV, phân phối HTX → member cá nhân, thù lao hạt nhân | task A1 · `TncnWithholdingService` · CE-3.2 `ApplyWithholding` · D2 §4 |
| **NĐ 52/2024** trung gian thanh toán | Chỉ tổ chức được NHNN cấp phép mới được làm trung gian thanh toán | VietQR thủ công hiện tại; cần gateway split-payment khi scale | task A3 (deferred — pilot chi bank thủ công) · D1 §2 (không cam kết split) |
| **Luật Đất đai 2024** | Góp vốn bằng quyền sử dụng đất trong HTX nông nghiệp | sector profile B — sổ góp vốn QSD đất | D3 PL-B · D2 PL-A annex A2 |
| **Quy định đăng ký HTX** (Phòng TC–KH huyện / Sở Tài chính) | Hồ sơ thành lập, ≥7 thành viên sáng lập | D3 Phụ lục A checklist | D3 PL-A |
| **Chính sách hỗ trợ HTX** (Quỹ hỗ trợ phát triển HTX + văn bản ngành) | Ưu đãi đất/tín dụng/đào tạo — nhất là nông nghiệp | sector profile B benefits | D3 PL-B · sale kit |

## Quy tắc đọc cho team

- **Mọi con số thuế/tỷ lệ** trong tài liệu kit phải trace về văn bản ở cột 1 — không dùng số "tham khảo".
- **Nghĩa vụ mới phát sinh** (sửa luật/nghị định) → tạo task card mới, không vá vào card cũ.
- **Hệ thống ≠ nghĩa vụ:** platform ghi sổ hỗ trợ; nghĩa vụ chứng từ/thuế/quản trị thuộc HTX/shop (D1 §6.2).
