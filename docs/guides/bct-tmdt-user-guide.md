# Hướng dẫn sử dụng — Hồ sơ TMĐT (Thông báo website với Bộ Công Thương)

> **Đối tượng:** Chủ shop (Owner) · Khách mua · Đội vận hành Vạn An (Ops)
> **Phạm vi:** Khai báo hồ sơ pháp lý trong ShopERP → storefront tự hiển thị footer pháp lý + trang chính sách + consent khi đặt hàng + logo "Đã thông báo"
> **Nguồn:** SRS `docs/specs/SRS_BCT_Compliance_v1.0.md` · Task card `docs/AI/tasks/bct_compliance/task_bct_concierge_mvp.md` · Skill `.devin/skills/thong-bao-website-bct/` · SOP vận hành `tools/bct/SOP.md`. Cập nhật 2026-12-27 — G1+G2+G3 đã merge + deploy demo + RV pass.

---

## Mục lục

1. [Tính năng này là gì](#1-tính-năng-này-là-gì)
2. [Chủ shop — khai hồ sơ trong ShopERP](#2-chủ-shop--khai-hồ-sơ-trong-shoperp)
3. [Khách mua — thấy gì trên storefront](#3-khách-mua--thấy-gì-trên-storefront)
4. [Đội vận hành — cập nhật tiến độ & badge](#4-đội-vận-hành--cập-nhật-tiến-độ--badge)
5. [Câu hỏi thường gặp](#5-câu-hỏi-thường-gặp)

---

## 1. Tính năng này là gì

Theo Nghị định 248/2026, website bán hàng phải **thông báo với Bộ Công Thương** trên cổng `online.gov.vn` trước khi hoạt động. Hồ sơ yêu cầu website có đủ các trang chính sách (bảo mật, khiếu nại, giá, thanh toán, giao hàng, bảo hành/đổi trả, điều khoản…) và thông tin người bán rõ ràng ở cuối trang.

Vạn An làm sẵn phần "mặt tiền" của hồ sơ:

| Bạn làm | Hệ thống tự làm |
|---|---|
| Khai thông tin pháp lý 1 lần trong ShopERP | Footer pháp lý ở cuối trang cửa hàng |
| (Ops) nộp hồ sơ trên online.gov.vn | 10 trang chính sách theo chuẩn mẫu |
| | Checkbox "đồng ý điều khoản" khi khách đặt hàng |
| | Logo "Đã thông báo" sau khi được xác nhận |

> **Lưu ý pháp lý:** Vạn An hỗ trợ kỹ thuật (trang, form, hồ sơ mẫu) — **không phải tư vấn pháp lý**. Việc đăng nhập và nộp hồ sơ trên `online.gov.vn` do chính chủ shop thực hiện (ops hướng dẫn trực tiếp, không đăng nhập thay, không bấm gửi thay).

---

## 2. Chủ shop — khai hồ sơ trong ShopERP

### 2.1. Vào form

1. Đăng nhập **ShopERP** bằng tài khoản **Owner** của cửa hàng
2. Chọn đúng cửa hàng cần khai (nếu quản lý nhiều shop)
3. Menu hamburger → nhóm **Cấu hình & thiết lập** → **Hồ sơ TMĐT** (đường dẫn: `/settings/tmdt-profile`)

> Menu chỉ hiện khi bạn là Owner và đã chọn cửa hàng. Nhân viên (Staff/Kế toán/Thủ kho) không thấy mục này; nếu truy cập trực tiếp bằng đường dẫn sẽ nhận thông báo chỉ chủ cửa hàng được thao tác.

### 2.2. Điền form

**Bước 1 — Chọn loại người bán:**

| Loại | Dành cho | Trường bắt buộc thêm |
|---|---|---|
| **Cá nhân kinh doanh** | Hộ kinh doanh, cá nhân | Số CCCD (12 số) |
| **Doanh nghiệp** | Công ty | Số + ngày cấp + nơi cấp Giấy ĐKDN |

**Bước 2 — Điền các trường:**

- **Người đại diện** — họ tên người đứng tên kinh doanh (bắt buộc), chức danh (tuỳ chọn, vd "Chủ cửa hàng", "Giám đốc")
- **CCCD** — chỉ khi chọn cá nhân; đúng 12 chữ số. Sau khi lưu, số sẽ hiển thị dạng che `********1122`; chỉ Owner thấy đầy đủ. Muốn đổi thì nhập số mới; để nguyên chuỗi che = giữ số cũ
- **Giấy ĐKDN** — chỉ khi chọn doanh nghiệp: số giấy, ngày cấp, nơi cấp
- **Ngân hàng** — tên ngân hàng, số tài khoản, tên chủ tài khoản (dùng cho trang chính sách thanh toán)
- **Nhà cung cấp hosting** — vd "Vạn An Platform" hoặc tên ISP nơi website chạy
- **Ngày chính thức hoạt động** — ngày shop bắt đầu bán online (dạng ngày/tháng/năm)
- **Giờ làm việc / hỗ trợ** — vd `08:00 - 21:00`

**Bước 3 — Bấm Lưu.** Hệ thống kiểm tra ngay; nếu thiếu thông tin ở **Cài đặt cửa hàng** (Mã số thuế, Địa chỉ, SĐT, Email) sẽ báo lỗi kèm hướng dẫn → sửa trong mục **Cài đặt cửa hàng** rồi quay lại lưu.

> Mã số thuế, Địa chỉ, Số điện thoại, Email **không nhập ở form này** — lấy tự động từ Cài đặt cửa hàng để khỏi trùng lặp.

### 2.3. Theo dõi trạng thái

Cuối form có ô **Trạng thái hồ sơ** (chỉ đọc — do đội vận hành cập nhật khi hồ sơ đi qua từng bước):

| Trạng thái | Nghĩa |
|---|---|
| Chưa bắt đầu | Chưa làm gì |
| Đã tiếp nhận thông tin | Bạn đã khai xong, ops đang chuẩn bị hồ sơ |
| Website đạt yêu cầu | Đã audit storefront đủ điều kiện |
| Đã nộp hồ sơ | Đã gửi trên online.gov.vn |
| Cần bổ sung | Sở Công Thương yêu cầu sửa/thêm — ops sẽ liên hệ bạn |
| **Đã xác nhận (Bộ Công Thương)** | Hoàn tất — logo "Đã thông báo" tự hiện trên storefront + link xác nhận hiện trong form |

---

## 3. Khách mua — thấy gì trên storefront

Áp dụng cho cửa hàng đã khai hồ sơ. Shop chưa khai thì khách **không thấy gì khác** — trang bán hàng y nguyên.

### 3.1. Footer pháp lý

Cuối trang `/store/{slug}` hiện khối thông tin pháp lý:

- Tên người bán + loại hình (Cá nhân kinh doanh / Doanh nghiệp) + người đại diện
- Mã số thuế, Địa chỉ, Điện thoại, Email, Giờ làm việc
- "Ngày chính thức hoạt động: dd/mm/yyyy"
- Cột **Chính sách & Điều khoản** — link tới các trang chính sách

> Khách KHÔNG bao giờ thấy số CCCD, số Giấy ĐKDN hay số tài khoản ngân hàng — các thông tin này chỉ nằm trong hồ sơ nộp cho Bộ Công Thương.

### 3.2. Trang chính sách

Mỗi chính sách là một trang riêng: `/store/{slug}/legal/{key}`. Bộ chuẩn gồm **12 trang**:

| Link | Key | Nội dung |
|---|---|---|
| Chính sách bảo mật | `privacy` | Thu thập & bảo vệ dữ liệu cá nhân |
| Giải quyết khiếu nại | `complaint` | Quy trình tiếp nhận & xử lý |
| Chính sách giá | `price` | Giá niêm yết, đã gồm/chưa gồm thuế |
| Chính sách thanh toán | `payment` | Phương thức + tài khoản nhận tiền |
| Điều kiện hạn chế cung cấp | `conditions` | Điều kiện/hạn chế khi cung cấp hàng hóa, dịch vụ |
| Giao hàng | `delivery` | Phạm vi, phí, thời gian giao |
| Đổi trả / hoàn tiền | `returnService` | Giao nhận, chấm dứt dịch vụ, hoàn tiền |
| Bảo hành | `warranty` | Điều kiện, quy trình bảo hành |
| Hỗ trợ trực tuyến | `support` | Kênh & giờ hỗ trợ |
| Điều khoản giao dịch | `terms` | Điều khoản sử dụng chung |
| Quyền và nghĩa vụ các bên | `rights` | Quyền/nghĩa vụ khi giao dịch |
| Giới thiệu | `about` | Thông tin cửa hàng |

Footer tự liệt kê link tới tất cả trang đã xuất bản (tối đa 12). Trang chưa có nội dung sẽ không hiện link.

### 3.3. Checkbox đồng ý khi đặt hàng

Với shop đã khai hồ sơ, khách thanh toán **qua giỏ hàng** (`/cart` → `/checkout`) phải tick **"Tôi đồng ý với điều khoản và chính sách của cửa hàng"** (link mở trang `terms` ở tab mới). Chưa tick thì nút đặt hàng bị khoá. Giỏ hàng có nhiều shop cùng lúc thì mỗi shop có hồ sơ sẽ có một checkbox riêng.

Luồng **mua combo** (`/combo-buy/{id}`) cũng có checkbox đồng ý tương tự — nút "Mua combo" chỉ mở khi đã tick.

### 3.4. Logo "Đã thông báo Bộ Công Thương"

Sau khi hồ sơ được Sở Công Thương xác nhận, logo "Đã thông báo" hiện trong footer — bấm vào mở trang xác nhận trên `online.gov.vn`. Trước khi xác nhận, logo không hiện.

---

## 4. Đội vận hành — cập nhật tiến độ & badge

Quy trình concierge đầy đủ: **`tools/bct/SOP.md`** (8 bước: tài khoản cổng DVC → thu thập thông tin → generate trang → audit → capture PDF → hướng dẫn điền form → xử lý bổ sung → gắn logo).

Công cụ trong `tools/bct/` (Node 18+, `npm ci` trước khi dùng):

| Script | Việc |
|---|---|
| `generate-pages.mjs` | Render 12 trang chính sách từ template + hồ sơ tenant → đẩy lên storefront |
| `audit-site.cjs` | Kiểm tra storefront đủ điều kiện nộp hồ sơ (exit 1 nếu FAIL) |
| `capture-pages.cjs` | Chụp 8 file PDF đúng thứ tự dòng đính kèm của form online.gov.vn |
| `dossier-map.json` | Bản đồ trang → file PDF → dòng đính kèm |

Nguyên tắc bất biến: **không đăng nhập thay tenant, không bấm Gửi thay**. Tenant tự đăng nhập `dichvucong.moit.gov.vn` và tự nộp; ops chỉ chuẩn bị + hướng dẫn.

---

## 5. Câu hỏi thường gặp

**Tôi sửa Mã số thuế/Địa chỉ ở đâu?**
Trong **Cài đặt cửa hàng** (không phải form Hồ sơ TMĐT). Form này lấy sẵn từ đó để hiển thị và kiểm tra.

**CCCD hiển thị `********1122` — có an toàn không?**
Có. Số chỉ hiện đầy đủ cho tài khoản Owner của chính shop; vai trò khác (kể cả System Admin) chỉ thấy dạng che. Khách trên storefront không thấy CCCD.

**Shop tôi chưa khai — khách có bị bắt tick điều khoản không?**
Không. Checkbox chỉ xuất hiện khi shop đã có hồ sơ. Shop chưa khai thì checkout y nguyên.

**Đổi từ cá nhân sang doanh nghiệp (hoặc ngược lại)?**
Đổi loại người bán trong form rồi lưu — hệ thống tự bỏ giấy tờ không đúng loại (cá nhân không giữ ĐKDN, doanh nghiệp không giữ CCCD).

**Footer không hiện sau khi lưu?**
Kiểm tra: (1) lưu thành công chưa, (2) xem đúng trang storefront `/store/{slug}` của shop, (3) tải lại trang (PWA có cache). Vẫn không thấy → báo ops.

**Hồ sơ bị Sở Công Thương trả về "Cần bổ sung"?**
Ops nhận yêu cầu, sửa phần liên quan (thường là nội dung trang chính sách hoặc thông tin footer), chạy lại audit + capture PDF, hẹn bạn nộp lại. Trạng thái trong form sẽ hiện "Cần bổ sung".

---

## 6. Điểm đã biết cần nâng cấp (QC 2026-12-28)

Các vấn đề phát hiện khi chạy nghiệp vụ đầy đủ trên demo. **K1–K6 đã sửa và verify lại trên demo 2026-12-28** (PR #229 + re-seed nội dung thật) — xem `docs/AI/reports/bct-qc-report-2026-12-28.md` mục "Fix verification":

| # | Vấn đề | Trạng thái |
|---|---|---|
| K1 | Nhân viên mở trực tiếp `/settings/tmdt-profile` vẫn sửa được hồ sơ | ✅ Đã chặn — API chỉ nhận Owner (staff GET/PUT → 403, UI báo "chỉ chủ cửa hàng") |
| K2 | Footer chỉ link 7/12 trang | ✅ Đã sửa — footer render theo `pageKeys` của disclosure, đủ 12 link |
| K3 | `conditions` + `rights` thiếu title/canonical | ✅ Đã thêm vào catalog chuẩn 12 trang |
| K4 | Mua combo không có checkbox đồng ý | ✅ Đã thêm — nút mua khoá tới khi tick |
| K5 | Validation message lộ tên kỹ thuật | ✅ Đã sửa — message tiếng Việt thân thiện |
| K6 | Trang legal seed nội dung demo ngắn | ✅ Đã re-seed bằng bộ template chuẩn NĐ30 (generate-pages.mjs) |
