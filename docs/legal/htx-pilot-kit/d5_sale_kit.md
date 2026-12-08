# D5 — SALE KIT: SHOP SOLO / SHOP PRO / HTX CELL — PILOT G0

> Draft cho 3 khách đầu tiên G0 — task B1. Reviewer: founder + luật sư.
> Nguyên tắc: **không overpromise** — chỉ nói tính năng đã deploy; "theo lộ trình" cho phần chưa có.

---

## 1. ONE-PAGER GIÁ TRỊ (30 giây)

**Cho cửa hàng lẻ (Solo/Pro):**
> "Bán hàng + sổ sách + hóa đơn trong 1 app, không cần thuê kế toán riêng. Dữ liệu của bạn — xuất ra bất cứ lúc nào."

**Cho HTX / nhóm hợp tác (HTX Cell):**
> "HTX của bạn có hệ thống: sổ vốn thành viên, phân phối theo nghị quyết có duyệt 4-eyes, khấu trừ TNCN tự động, thành viên tự xem quyền lợi trên điện thoại. Bạn giữ quyền quản trị — nền tảng ghi sổ."

## 2. BẢNG GIÁ `[đề xuất — founder chốt]`

| Gói | Giá/tháng | Dành cho | Nổi bật |
|---|---|---|---|
| **Shop Solo** | 100.000–300.000đ | hộ KD nhỏ, shop 1 người | POS, đơn, cửa hàng online, báo cáo cơ bản |
| **Shop Pro** | [___đ] | hộ KD cần sổ sách | Solo + kế toán HKD TT 71/2025 + HĐĐT |
| **HTX Cell** | 3–5 triệuđ | HTX mới lập hoặc có sẵn | Pro + toàn bộ module HTX (sổ vốn, governance, phân phối, TNCN, statement) |

*Giá chưa gồm: phí đối tác HĐĐT, cổng thanh toán (roadmap), thiết kế riêng.*

## 3. NỀN TẢNG LÀM GÌ vs HTX TỰ CHỊU (chống overpromise — đọc kỹ trước demo)

| Nền tảng làm | HTX/Shop tự chịu |
|---|---|
| Ghi sổ vốn, quỹ, phân phối; sinh phương án theo NQ | Quyết định nghị quyết, phê duyệt, ý kiến thành viên |
| Tính patronage, khấu trừ TNCN, phiếu chi cân | Kê khai thuế, nộp thuế, lưu chứng từ gốc |
| Member statement trên điện thoại | Nội dung điều lệ, điều kiện thành viên, phân quyền duyệt |
| Audit trail, 4-eyes, idempotent | Tính hợp lệ pháp lý của quyết định (cần luật sư khi rủi ro) |

## 4. DEMO SCRIPT 15 PHÚT (HTX Cell)

1. **0–3'** — mở `/admin/htx/*`: danh bạ thành viên + sổ vốn (ghi 1 entry góp vốn).
2. **3–6'** — resolutions: tạo draft NQ phân phối → approve → validate cảnh báo luật.
3. **6–10'** — `/admin/htx/distributions`: sinh phương án → lưới theo member (weighted/vốn) → **approve 4-eyes** → **tạo phiếu chi** (hiển thị Nợ 421/Có 111+Có 3335 TNCN) → đánh dấu đã chi.
4. **10–13'** — `/coop/statement` trên điện thoại: member thấy vốn, điểm đóng góp, "Đã quyết toán".
5. **13–15'** — `/admin/htx/fund` + patronage: quỹ chung, báo cáo. Kết: "mọi con số có audit + duyệt — không ai sửa lén".

*Solo/Pro demo: POS → đơn → sổ HKD → hóa đơn → báo cáo.*

## 5. FAQ NGẮN

- **"Dữ liệu của tôi có an toàn / mang đi được không?"** — Có: xuất đầy đủ trong 90 ngày sau chấm dứt (D1 §4), không lock-in.
- **"Phần mềm có thay kế toán không?"** — Không thay: ghi sổ + cảnh báo luật; kê khai/quyết toán vẫn cần kế toán/đại lý thuế.
- **"HTX mới lập phải làm gì trước?"** — ≥7 thành viên sáng lập + điều lệ + đăng ký huyện/tỉnh (D3 PL-A). Hạt nhân được bộ mẫu + hỗ trợ.
- **"Khi nào có chuyển khoản tự động chia tiền?"** — Chi bank thủ công ở pilot; split-payment qua cổng thanh toán = roadmap (NĐ 52/2024).
- **"Khác gì phần mềm kế toán thường?"** — Có module HTX chuyên: thành viên chính thức/liên kết, patronage Đ86, quỹ Đ84, nghị quyết, duyệt 4-eyes, TNCN — phần mềm thường không có.

## 6. 3 KHÁCH ĐẦU TIÊN G0 — checklist chốt

- [ ] Khách 1: HTX có sẵn (dễ nhất — chỉ cần SaaS contract D1 + PL-03)
- [ ] Khách 2: HTX mới lập qua hạt nhân (D1 + PL-03 + D2 + D3 điền tham số)
- [ ] Khách 3: Shop Solo/Pro đơn giản (D1 chuẩn)
- [ ] Mỗi khách: ghi lại 3 câu hỏi họ hỏi ngoài FAQ → bổ sung kit vòng sau
