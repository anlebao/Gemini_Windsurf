# TASK CARD: OPS — PILOT KIT G0 (hợp đồng + điều lệ + sale kit)

> Created: 2026-10-21 (master plan Track B1)
> Status: DRAFTED — 5 deliverables tại `docs/legal/htx-pilot-kit/` (2026-12-08). Chờ review luật sư + kế toán trưởng.
> **Bản chất:** tài liệu nghiệp vụ/pháp lý — KHÔNG có code. Reviewer: luật sư + kế toán trưởng.
> **Quyết định 2026-12-08:** sector profiles (TM–DV–CN / NN+CN / TTCN) — Luật HTX 2023
> không phân loại HTX theo ngành; khác biệt đặt trong annex (D2 PL-A + D3 PL-B).

## 1. GOAL & CONTEXT

Trước khi bán Shop Solo/Pro và ký hạt nhân #1, cần bộ tài liệu pháp lý + bán hàng tối thiểu. Mỗi tài liệu gắn với 1 rủi ro đã phân tích trong proposal v2.1.

## 2. DELIVERABLES (5 món)

### D1 — Hợp đồng SaaS mẫu Vạn An ↔ cửa hàng/HTX
- [ ] Điều khoản **data-portability/exit**: shop mang dữ liệu bán hàng của chính họ (đơn, danh mục, doanh thu, công nợ); **customer identity + lịch sử tiêu dùng xuyên cửa hàng thuộc nền tảng** (NĐ 13/2023) hoặc cần đồng ý chủ thể dữ liệu.
- [ ] Phạm vi dịch vụ + SLA cơ bản + điều khoản chấm dứt + thời hạn xuất dữ liệu sau exit (đề xuất 90 ngày).
- [ ] Phân biệt rõ: HTX có sẵn ký = tenant thường (hợp đồng SaaS chuẩn); HTX mới lập có thêm phụ lục quản trị.

### D2 — Hợp đồng hạt nhân kiến tạo (thù lao gắn thành quả)
- [ ] Cơ chế thù lao: % trên doanh thu SaaS của cell / cổ phần kết quả — KHÔNG lương cứng (quyết định D4).
- [ ] Cam kết hai chiều: hạt nhân không được trích xuất dữ liệu khách hàng khi rời; Vạn An cam kết bảo trì nền tảng + chuyển giao vận hành.
- [ ] Điều khoản kế nhiệm: hạt nhân đào tạo người thứ 2 trong N tháng đầu.
- [ ] **Lưu ý pháp lý:** hạt nhân là người đứng lập HTX theo luật → họ sở hữu pháp nhân HTX; hợp đồng này chỉ ràng buộc quan hệ Vạn An↔hạt nhân, không chiếm hữu HTX.

### D3 — Điều lệ HTX mẫu (parameterized)
- [ ] Dựa trên Điều lệ mẫu chuẩn ngành hợp tác xã (NĐ hướng dẫn Luật HTX 2023) + tham số hóa:
  - Tỷ lệ trích quỹ chung không chia cho giao dịch nội bộ (luật để tự do — đề xuất số)
  - Tỷ lệ trích cho giao dịch ngoài (sàn bắt buộc ≥5%)
  - Công thức phân phối patronage: tỷ trọng mức-độ-sử-dụng vs góp-sức-lao-động trong pool ≥51%
  - Điều kiện kết nạp thành viên chính thức vs liên kết không góp vốn (map role platform)
- [ ] Đính kèm: danh sách điều kiện thành lập HTX theo luật hiện hành (số thành viên sáng lập tối thiểu, hồ sơ, thẩm quyền đăng ký — phường/huyện/tỉnh theo quy mô).

### D4 — Checklist văn bản pháp luật
- [ ] Bảng tra cứu: Luật HTX 17/2023 (sửa 142/2025) · NĐ 13/2023 dữ liệu cá nhân · NĐ 123/2020 + TT 78/2021 HĐĐT · NĐ 70/2025 HĐĐT từ máy tính tiền · TT 71/2025 kế toán HKD · TT 111/2013 TNCN khấu trừ · NĐ 52/2024 trung gian thanh toán · điều kiện thành lập HTX.
- [ ] Mỗi văn bản: điều khoản áp dụng + flow nào trong hệ thống chịu ảnh hưởng + task card chịu trách nhiệm.

### D5 — Sale kit Shop Solo / Shop Pro
- [ ] 1 trang giá trị + bảng giá (Solo ~100–300K/th, Pro + kế toán HKD + HĐĐT) + demo script 15 phút + FAQ.
- [ ] Gói HTX Cell (3–5tr/th): những gì nền tảng làm được vs những gì HTX tự chịu (quản trị, pháp lý) — chống overpromise.

## 3. QUY TRÌNH

1. Draft bằng template mẫu ngành → 2. Review luật sư (bắt buộc cho D1/D2/D3) → 3. Kế toán trưởng review D3 (phần quỹ + phân phối) → 4. User sign-off → 5. Lưu `docs/legal/` hoặc `docs/business/` (quyết định khi tạo).

## 4. CONSTRAINTS

- TUYỆT ĐỐI không dùng từ "chia lãi/chia lợi nhuận" cho khách hàng (thành viên liên kết không góp vốn) — chỉ "ưu đãi/chiết khấu/điểm".
- Mọi con số tỷ lệ trong điều lệ mẫu phải đánh dấu "đề xuất — chờ luật sư".
- Không cam kết trong hợp đồng những gì code chưa làm (VD: auto-split payment → ghi "theo lộ trình").

## 5. DoD

- [ ] 5 deliverable có bản draft + review log
- [ ] D1/D2/D3 có chữ ký review luật sư
- [ ] Sale kit dùng được ngay cho 3 khách đầu tiên G0
