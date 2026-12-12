# Hướng dẫn sử dụng đầy đủ — Đăng ký thành lập DN ↔ Onboarding Tenant ↔ Ví giấy tờ

> Hướng dẫn theo **menu/link trong app** — không yêu cầu gọi API.
> Viết khớp code hiện tại trên `main` (DV-1 vault + BR-9 + CE-2.4 membership).
> Hai vai trò: **Khách** (KhachLink PWA — timlathay.com / domain instance) và **Nhân viên vận hành**
> (ShopERP — app2.khachvip.online, cần tài khoản SystemAdmin; Owner HTX chỉ thấy phần riêng).
> Console chi tiết ĐKDN: `docs/guides/business-registration-sysadmin-guide.md`.

---

## 0. Bản đồ menu nhanh

### Phía Khách — KhachLink PWA

| Việc | Đường vào |
|---|---|
| Đăng nhập | Avatar / nút Đăng nhập → `/login` (có `customer_token` sau khi login) |
| Ví giấy tờ của tôi | `/profile` → section **"🪪 Giấy tờ của tôi"** (xem · thay thế · xóa) |
| Nhận cửa hàng (claim) | Trang cửa hàng `/store/{slug}` → nút **"Nhận cửa hàng này"** → `/store/{slug}/claim` |
| Xin gia nhập HTX | Portal `hoptacxa.timlathay.com` → card HTX → **"Gia nhập HTX"** → `/membership/register/{id}` |
| Theo dõi hồ sơ HTX | `/profile` → "Hồ sơ gia nhập HTX" → `/membership/my-applications` |

### Phía Nhân viên — ShopERP `/sitemap` (SystemAdmin trừ khi ghi khác)

| Việc | Card → Link → Route |
|---|---|
| Duyệt claim cửa hàng | 🏢 Quản Lý Tenant → **"Duyệt claim cửa hàng (GPKD)"** → `/admin/claims` |
| Quản lý / tạo tenant | 🏢 Quản Lý Tenant → `/admin/tenants` |
| Đăng ký thành lập DN | ⚙️ Quản Trị → **"Đăng ký kinh doanh (ĐKDN/HKD/HTX)"** → `/admin/business-registration` |
| Duyệt ví giấy tờ khách | ⚙️ Quản Trị → **"Giấy tờ khách hàng (Vault)"** → `/admin/identity-docs` |
| Onboarding OCR | ⚙️ Quản Trị → **"Onboarding OCR"** → `/admin/onboarding-ocr` |
| Xét duyệt thành viên HTX | 🤝 Hợp tác xã (tenant HTX, Owner) → `/admin/membership` |

---

## 1. Kịch bản A — Onboarding trước, đăng ký kinh doanh sau

*Merchant tự claim shop (có GPKD sẵn), sau đó dùng dịch vụ ĐKDN (đổi loại hình/thành lập mới).*

### 1.1 Khách tự claim cửa hàng (KhachLink)

1. Mở PWA → **đăng nhập** trước (quan trọng: chỉ khi đã đăng nhập mới có `customer_token`
   → giấy tờ mới vào được ví để tái dùng).
2. Vào trang cửa hàng `/store/{slug}` → bấm **"Nhận cửa hàng này"**.
3. Trang claim: upload ảnh **GPKD** — hai cách:
   - **Chọn từ ví:** section "Giấy tờ đã lưu" hiện các doc `BusinessLicense` đã verify/chờ duyệt →
     bấm **"Dùng giấy tờ này"** → không cần upload lại.
   - **Upload mới:** chọn file → hệ thống tự tính SHA-256 → upload R2 → **tự đưa vào ví giấy tờ**
     (sourceFlow = `claim`). File trùng nội dung với doc cũ → tái dùng entry cũ (dedup), không tốn thêm dung lượng.
4. Điền thông tin → Nộp → chờ duyệt.

> ⚠ Nếu claim **không đăng nhập** (anonymous): vẫn upload được nhưng file **không vào ví** —
> khuyến nghị khách đăng nhập trước khi claim.

### 1.2 Nhân viên duyệt claim (ShopERP)

1. `/sitemap` → 🏢 Quản Lý Tenant → **"Duyệt claim cửa hàng (GPKD)"** → `/admin/claims`.
2. Mở claim → link **"Xem ảnh GPKD"** (presigned URL sinh on-demand — không còn lỗi link hết hạn 7 ngày;
   file `.enc` được server giải mã qua proxy).
3. **Approve** → hệ thống tạo owner user + Activate tenant. **Reject** → bắt buộc lý do, claim đóng.
4. → **Tenant đã onboarded** (merchant có shop chạy trên ShopERP).

### 1.3 Sau đó đăng ký thành lập/thay đổi (dịch vụ)

- Case **Amendment** (đã có tenant): wizard bước Amendment → search & chọn tenant → `LinkedTenantId`
  → nút **"Nạp profile từ tenant"** prefill sẵn tên/địa chỉ/MST.
- Case **NewRegistration**: tạo mới như kịch bản B — §2.
- Giấy tờ trong ví của khách **không tự chảy** vào case (case do nhân viên thu thập file — xem §4).

---

## 2. Kịch bản B — Đăng ký thành lập trước, onboarding sau

*Khách chưa có shop; nhân viên làm hồ sơ thành lập DN trước, GCN cấp xong mới onboard tenant.*

### 2.1 Tạo case ĐKDN (ShopERP, SystemAdmin)

1. `/sitemap` → ⚙️ Quản Trị → **"Đăng ký kinh doanh"** → `/admin/business-registration` → **"Tạo case"**.
2. Wizard 4 bước: Kind (`NewRegistration`) → Loại hình (TNHH1/TNHH2/CP/DNTN/HKD/HTX) →
   SubmissionMode (**Service** = đội dịch vụ nộp hộ, pack có văn bản ủy quyền / **Owner** = chủ tự nộp) → xác nhận.
3. Hệ thống tự sinh **mail alias** cho case (mail phản hồi từ cơ quan đăng ký tự động vào tab `mails`).

### 2.2 Thu thập giấy tờ (tab `docs` của case detail)

1. Vào case → tab **docs** — hiện checklist `RequiredDocKinds` theo loại hình
   (VD `cccd_front`, `cccd_back`, `quyen_dia_diem` cho HKD, `chuong_trinh_hd` cho HTX…).
2. Mỗi slot: **chọn file → upload** (ảnh khách gửi Zalo/email — nhân viên upload hộ vào folder `bizreg`).
3. Doc `cccd_*`: bấm **OCR** → hệ thống trích xuất (họ tên/số/ngày sinh…) vào `ExtractedJson`
   → đối chiếu → bấm **Verify** (human gate — OCR không tự verify).
4. Đủ doc bắt buộc + tất cả Verify → case chuyển được sang **DocsReady**.

### 2.3 Sinh hồ sơ + nộp cổng (tab `dossier`)

1. Tab `profile`: dán/chỉnh JSON profile → Lưu (validate báo thiếu trường).
2. Tab `members`: nhập thành viên/chủ hộ + CCCD + vốn góp.
3. Tab `dossier` → **"Sinh bộ hồ sơ (pack mới)"** → render đủ mẫu theo strategy
   (fail-fast nếu thiếu param; pack append-only, mỗi lần sinh = version mới).
4. **Điền cổng bằng bookmarklet Portal Fill** (BR-9 — cài 1 lần):
   - Trong panel hướng dẫn tab dossier → bấm **"↓ cài tự động (.bat)"** → chạy file (đóng trình duyệt trước)
     *hoặc* "↓ tải file cài đặt" → `Ctrl+Shift+O` → Import bookmarks.
   - Mở cổng tương ứng (dangkyquamang.dkkd.gov.vn / hokinhdoanh / dangkyhtx) → đăng nhập →
     bấm bookmark **"VanAn Portal Fill"** → chọn file `.json` export từ case → form tự điền
     (7 khối wizard HTX, 8 khối HKD, đầy đủ DN).
5. Nộp → case → `OwnerSubmitted`. Mail phản hồi về alias → tab `mails` (suggestion tự apply status).

### 2.4 Hậu kỳ (tab `postissue`) → onboarding tenant

1. GCN cấp → tab `postissue`: ghi **MST + GCN URL** → `Issued` → checklist hậu kiểm → `Completed`.
2. Onboard tenant trên hệ thống: `/sitemap` → 🏢 → **"Khởi tạo nhanh"** `/admin/tenants`
   (tạo tenant với MST/tên vừa cấp) → gán owner user → tenant live.
   *(Hoặc khách tự claim shop như kịch bản A khi đã có GPKD.)*

---

## 3. Kịch bản C — Xin gia nhập HTX (tái dùng ví giấy tờ nhiều nhất)

1. **Khách** (đã đăng nhập): `hoptacxa.timlathay.com` → card HTX → **"Gia nhập HTX"** →
   `/membership/register/{tenantId}` → điền form → phần đính kèm:
   - **"📁 Giấy tờ đã lưu"** — picker liệt kê doc usable trong ví (CCCD/GPKD/form…) →
     **"Dùng giấy tờ này"** → attach *reference* (không copy file, không upload lại).
   - Upload form ký tay mới → tự vào ví (`sourceFlow=membership`) cho lần sau.
2. Theo dõi: `/profile` → **"Hồ sơ gia nhập HTX"** → xem trạng thái / bổ sung khi `NeedInfo`.
3. **Owner HTX** (ShopERP): `/sitemap` → 🤝 Hợp tác xã → `/admin/membership` →
   expand hồ sơ → xem giấy tờ kèm badge **"từ ví giấy tờ"** + trạng thái verify → Approve/Reject.
   File `.enc` xem qua link officer-download (server giải mã, kiểm tra đúng tenant).
4. **SysAdmin** (tùy chọn): `/admin/identity-docs` → verify doc của khách →
   badge **"Đã xác minh"** → mọi officer sau đó tin luôn, không soi lại.

---

## 4. Ví giấy tờ — quy tắc tái sử dụng (đọc để trả lời khách)

| Câu hỏi | Trả lời |
|---|---|
| Giấy tờ vào ví khi nào? | Khi khách **đã đăng nhập** và upload trong claim / đăng ký HTX / nút Thay thế ở profile |
| Tái dùng được ở đâu? | Claim cửa hàng · đăng ký HTX (picker "Giấy tờ đã lưu") — cùng file chỉ tính 1 lần (dedup SHA-256) |
| Khách tự quản lý? | `/profile` → "Giấy tờ của tôi": xem · **Thay thế** (bản cũ → Superseded) · **Xóa** (soft-delete + xóa R2) |
| Doc bị từ chối? | Hiện "Bị từ chối + lý do" trong profile → khách **Thay thế** bản mới; doc Rejected không còn xuất hiện trong picker |
| Ai được verify? | **Chỉ SysAdmin** `/admin/identity-docs` — officer HTX không verify được |
| Case ĐKDN có dùng ví không? | **Không** — tab `docs` của case là file nhân viên upload hộ (folder `bizreg`, có OCR), độc lập với ví khách. Lý do: case gắn tenant/thủ tục, ví gắn người |
| Onboarding OCR (`/admin/onboarding-ocr`)? | Cũng staff-side — quét GPKD/biển/menu tạo tenant, không qua ví |
| Bảo mật file? | Upload vào `identity-docs` được **AES-256-GCM** mã hóa at-rest (`.enc`); mọi lượt xem qua download-proxy có kiểm quyền. File cũ plaintext vẫn xem được (mixed mode) |
| Xóa vĩnh viễn? | Doc Rejected/Superseded/xóa quá 30 ngày → retention worker xóa object R2 hằng ngày |
| Tắt mục "Giấy tờ của tôi"? | SysAdmin → `/admin/khachlink-instances` → sửa instance → toggle **"Giấy tờ của tôi"** OFF → section ẩn trên PWA instance đó (API vẫn mở — flag chỉ ẩn UI) |

---

## 5. Checklist vận hành ngày

- [ ] `/admin/claims`: claim mới → đối chiếu GPKD → approve/reject trong ngày
- [ ] `/admin/identity-docs`: queue `Pending` → verify/từ chối (bắt buộc lý do khi từ chối)
- [ ] `/admin/business-registration`: case badge **chậm >7d** → xử lý; tab `mails` case nào có mail mới
- [ ] `/admin/membership` (tenant HTX): hồ sơ `Submitted` chờ duyệt
- [ ] Case ĐKDN sắp nộp cổng: kiểm tra bookmarklet `?v=` mới nhất (kéo lại nếu guide thay đổi version)
