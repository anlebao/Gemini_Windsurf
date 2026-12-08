# D3 — ĐIỀU LỆ HTX MẪU (PARAMETERIZED) — DRAFT

> Bản draft phục vụ review luật sư + kế toán trưởng — task B1 (pilot kit G0).
> Khung dựa trên nội dung Điều lệ bắt buộc theo Luật HTX 17/2023 (sửa 142/2025) +
> văn bản hướng dẫn hiện hành. Tham số `[P.x]` = điểm phải chốt per HTX; số đề xuất
> mặc định = default hệ thống (`HtxDistributionConfig`), đánh dấu `[đề xuất]`.
>
> **Lưu ý khung (trả lời câu hỏi phân biệt loại HTX):** Luật HTX 2023 không còn
> phân loại nông nghiệp/phi nông nghiệp như Luật 2012 — mọi HTX dùng chung khung
> điều lệ này; khác biệt ngành đặt trong Phụ lục B (sector profiles).

---

## CẤU TRÚC ĐIỀU LỆ (khung bắt buộc + tham số)

### Chương I — Tên, mục tiêu, phạm vi
- Tên HTX: `[P.1]` · Ngành nghề đăng ký: `[P.2 — chọn từ PL-B theo sector]`
- Địa chỉ `[P.3]` · Thời gian hoạt động `[P.4]`

### Chương II — Thành viên
- Loại thành viên: **chính thức** (đủ điều kiện + góp vốn điều lệ) · **liên kết** (không góp vốn hoặc góp vốn nhưng không đủ điều kiện chính thức — KHÔNG có quyền lợi pool patronage Đ86.3a).
- Điều kiện kết nạp: `[P.5 — mô tả đối tượng: vd "hộ kinh doanh trên nền tảng ≥3 tháng" / "hộ nông dân trong xã ___" / "cơ sở sản xuất làng nghề ___"]`
- Hình thức góp vốn: `[P.6 — tiền; HTX nông nghiệp thêm "quyền sử dụng đất"; TTCN thêm "thiết bị/cơ sở"]`
- Mức vốn góp tối thiểu thành viên chính thức: `[P.7 — đề xuất: 1.000.000–10.000.000đ tùy sector]`
- Quyền/nghĩa vụ: theo Điều 26–30 Luật HTX 2023 (bỏ phiếu 1 người-1 phiếu cho thành viên chính thức; thành viên liên kết có phiếu giới hạn theo điều lệ).

### Chương III — Vốn điều lệ và góp vốn
- Vốn điều lệ: `[P.8]` · Phương thức góp: tiền mặt / tài sản / QSD đất (nông nghiệp) / sức lao động theo quy đổi.
- Sổ vốn: ghi nhận từng lần góp + giấy chứng nhận (module sổ vốn trên nền tảng = chứng cứ nội bộ; giấy chứng nhận vốn góp in ra ký tay vẫn bắt buộc theo luật).

### Chương IV — Tổ chức quản trị
- Đại hội thành viên: thường niên + bất thường; quorum ≥[50%] thành viên chính thức (Đ59.7); thông qua >50% phiếu (Đ61.3).
- Hội đồng quản trị [nếu có — HTX nhỏ có thể gộp], kiểm soát viên/hội đồng kiểm soát.
- Nhiệm kỳ: `[P.9 — đề xuất 5 năm]`. Chức danh: chủ tịch, kế toán trưởng, kiểm soát — module governance ghi nhận nhiệm kỳ.

### Chương V — Tài chính, quỹ, phân phối (PHẦN THAM SỐ HÓA CHÍNH)

**5.1 Trích quỹ (Đ84):**
- Quỹ phát triển SXKD (bắt buộc không chia): `FundTrich% = [P.10]` — luật để tự do cho giao dịch nội bộ; **đề xuất 10%** `[đề xuất]`.
- Trích từ giao dịch với người ngoài (ngoại): **sàn bắt buộc ≥5%** → `FundMinPctExternal = 0.05` (hard floor hệ thống); điều lệ có thể nâng `[P.11]`.
- Quỹ khác (dự phòng, phúc lợi): `[P.12]` — khuyến nghị có dòng dự phòng rủi ro.

**5.2 Phân phối phần còn lại (Đ86):**
- Pool patronage (chia theo mức độ sử dụng DV + sức lao động): **≥51% phần còn lại** — `PatronagePoolMinPct = 0.51` là sàn luật hệ thống; điều lệ chọn `[P.13 — đề xuất 60%]`.
- Trong pool patronage, tỷ trọng 2 thành phần:
  - `UsageWeight = [P.14]` (mức độ sử dụng dịch vụ — đề xuất **0.7**)
  - `LaborWeight = [P.15]` (sức lao động đóng góp — đề xuất **0.3**; tổng phải = 1)
- Pool vốn (chia theo vốn góp): phần còn lại `1 − PatronagePool%` — thành viên chính thức + liên kết góp vốn.
- Chi trả: sau quyết toán, duyệt 4-eyes (người lập ≠ người duyệt), chứng từ phiếu chi, khấu trừ TNCN 10% khi chi cá nhân ≥2tr/lần (TT 111/2013).
- **Cấm dùng từ:** "chia lãi/lợi nhuận" cho thành viên liên kết không góp vốn — chỉ "ưu đãi/chiết khấu/điểm" (constraint B1).

**5.3 Xử lý lỗ:** bù lỗ theo thứ tự: quỹ dự phòng → quỹ ĐTPT (nếu điều lệ cho phép) → hạ vốn/đóng góp thêm theo quyết định ĐHĐT.

### Chương VI — Sổ sách, kiểm toán, minh bạch
- Kỳ kế toán, chứng từ gốc lưu [≥10 năm], báo cáo tài chính nộp cơ quan đăng ký.
- Member statement: HTX được công khai quỹ + phân phối cho thành viên nếu điều lệ quy định `[P.16 — GOV-03 flag]` — đề xuất bật cho minh bạch.

### Chương VII — Giải thể, sáp nhập, chia tách
- Điều kiện và tài sản xử lý khi giải thể: `[P.17 — Disposition: trả vốn góp / chuyển quỹ theo Đ101]` — chọn 1 phương án rõ.

---

## PHỤ LỤC A — ĐIỀU KIỆN THÀNH LẬP HTX (theo luật hiện hành)

| Yếu tố | Quy định |
|---|---|
| Số thành viên sáng lập | **≥7 thành viên** (cá nhân/tổ chức đủ điều kiện; không phân biệt ngành) |
| Liên hiệp HTX | ≥4 HTX thành viên |
| Hồ sơ | giấy đề nghị, dự thảo điều lệ, biên bản + danh sách thành viên sáng lập, bản sao giấy tờ pháp lý cá nhân/tổ chức |
| Thẩm quyền đăng ký | Phòng Tài chính – Kế hoạch (huyện) cho HTX địa bàn huyện; Sở Tài chính/Phòng đăng ký kinh doanh tỉnh cho quy mô liên huyện — kiểm tra quy định hiện hành từng địa phương |
| Thời hạn cấp | ~3 ngày làm việc kể từ nhận đủ hồ sơ |

## PHỤ LỤC B — SECTOR PROFILES (khác biệt thực chất — KHÔNG phân biệt pháp lý loại hình)

| Điểm điều lệ | **A. TM–DV–CN** | **B. Nông nghiệp + CN** | **C. TTCN sản xuất** |
|---|---|---|---|
| Ngành nghề [P.2] | bán lẻ, TMĐT, dịch vụ phần mềm/nền tảng | sản xuất, sơ chế, dịch vụ nông nghiệp, bao tiêu nông sản | sản xuất thủ công–công nghiệp, gia công |
| Đối tượng thành viên [P.5] | shop, freelancer, hộ KD | hộ nông dân, trang trại | cơ sở/nghệ nhân sản xuất |
| Góp vốn [P.6] | tiền, lao động | + **quyền sử dụng đất**, nông sản | + thiết bị, xưởng |
| Cơ sở usage share | doanh số/dịch vụ qua nền tảng | nông sản giao + dịch vụ đầu vào dùng | sản phẩm giao + gia công |
| Labor share | thù lao bán hàng/dịch vụ | thù lao lao động nông nghiệp | công gia công |
| Ưu đãi ngành | ít | nhiều: đất, tín dụng, Quỹ HTX, VAT nông sản | làng nghề, CN hỗ trợ, có thể VAT |
| Giấy phép con | ít | ATTP, giống/thú y, môi trường | PCCC, môi trường, ATTP nếu chế biến |
| Rủi ro riêng | chính sách dữ liệu, nền tảng | đất đai — góp vốn QSD đất phải giấy tờ hợp lệ + không bị tịch thu khi rút | chất lượng/an toàn lao động |

**Checklist chọn annex:** HTX mới → xác định sector → điền [P.x] theo cột tương ứng + annex ngành trong D2.
