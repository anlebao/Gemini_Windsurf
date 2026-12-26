# Hướng dẫn sử dụng — Hệ thống Hợp tác xã (HTX) trên nền tảng Vạn An

> **Cập nhật 2026-12-25** (sau QC pass + batch fixes #210–#222): xác minh OTP thật, anti-gaming nộp đơn trùng, trích quỹ tự động, xóa nghị quyết nháp, tạo tenant HTX self-service, maker-checker enforcement, sửa vốn cam kết trên màn members.

> Phiên bản: 2026-12-24 · Phạm vi: toàn bộ role và nghiệp vụ HTX hiện có
> Căn cứ pháp lý tham chiếu trong hệ thống: Luật HTX 17/2023/QH15, NĐ 295/2026, TT 09/2024/TT-BKHĐT, TT 68/2025/TT-BTC (sửa bởi TT 121/2026)

---

## Mục lục

1. [Tổng quan hệ thống](#1-tổng-quan-hệ-thống)
2. [Các vai trò (role) trong hệ thống](#2-các-vai-trò-trong-hệ-thống)
3. [Role: Người dân / Người nộp đơn (Applicant)](#3-role-người-dân--người-nộp-đơn)
4. [Role: Thành viên HTX (Member)](#4-role-thành-viên-htx)
5. [Vận hành nghiệp vụ quản trị HTX — giai đoạn pilot](#5-vận-hành-nghiệp-vụ-quản-trị-htx--giai-đoạn-pilot)
6. [Role: Platform SystemAdmin — nghiệp vụ nền tảng](#6-role-platform-systemadmin--nghiệp-vụ-nền-tảng)
7. [Nghiệp vụ end-to-end theo vòng đời HTX](#7-nghiệp-vụ-end-to-end-theo-vòng-đời)
8. [Quy tắc pháp lý được hệ thống thực thi tự động](#8-quy-tắc-pháp-lý-tự-động)
9. [Câu hỏi thường gặp (FAQ)](#9-faq)
10. [Xử lý sự cố](#10-xử-lý-sự-cố)

---

## 1. Tổng quan hệ thống

Hệ thống HTX của Vạn An là **cỗ máy kinh tế hợp tác xã** (Cooperative Economic Engine — CEE) chạy trên nền tảng multi-tenant, gồm 2 ứng dụng chính:

| Ứng dụng | Ai dùng | Truy cập |
|---|---|---|
| **KhachLink** (PWA) | Người dân, thành viên HTX | Storefront của HTX/shop, vd `https://<tenant>.timlathay.com` — không cần cài đặt, chạy trên trình duyệt điện thoại |
| **ShopERP** (Admin) | Ban quản trị HTX, kế toán, sysadmin | `https://app2-demo.timlathay.com` (demo) — đăng nhập bằng tài khoản quản trị |

### Sơ đồ luồng giá trị

```
Thành viên mua/bán qua HTX → giao dịch được PHÂN LOẠI nội bộ (Đ4.1)
        ↓
Hệ thống ghi nhận doanh thu/chi phí HTX giữ lại → sổ PATRONAGE (điểm đóng góp)
        ↓
Cuối kỳ: NGHỊ QUYẾT phân phối thặng dư (Đại hội) → DISTRIBUTION RUN
        ↓
Chia cho thành viên theo mức độ sử dụng DV + thù lao (Đ86.3a) + trích QUỸ CHUNG (Đ84)
        ↓
Thành viên xem quyền lợi trên KhachLink → tiền chi qua voucher kế toán thật
```

---

## 2. Các vai trò trong hệ thống

### 2.1. Phân loại thành viên (theo Luật HTX 2023)

| Loại | Mã hệ thống | Đặc điểm | Quyền chia thặng dư |
|---|---|---|---|
| **Thành viên chính thức** | `OfficialMember` | Góp vốn, cam kết nghĩa vụ đầy đủ, có quyền biểu quyết | ✅ Được chia (Đ86.3a) |
| **Thành viên liên kết không góp vốn** | `LinkedNonCapitalMember` | Sử dụng dịch vụ HTX, không góp vốn | ❌ **Không** vào pool phân phối — hệ thống tự loại |
| **Thành viên liên kết góp vốn** | `LinkedCapitalMember` | Góp vốn nhưng không đủ điều kiện chính thức | Theo điều lệ HTX quy định |

### 2.2. Chức danh quản trị (Governance positions)

Hệ thống quản lý 4 chức danh theo nhiệm kỳ (màn **Quản trị HTX**):

| Chức danh | Mã | Vai trò nghiệp vụ |
|---|---|---|
| Chủ tịch HTX | `Chairperson` | Đại diện pháp luật, duyệt nghị quyết |
| Giám đốc | `Director` | Điều hành hoạt động |
| Kiểm soát viên | `Controller` | Giám sát, kiểm tra |
| Thành viên ban quản trị | `BoardMember` | Quản trị tập thể |

### 2.3. Vai trò hệ thống

| Vai trò | Đăng nhập ở đâu | Phạm vi |
|---|---|---|
| **Applicant** (người nộp đơn) | KhachLink bằng SĐT + OTP | Nộp/theo dõi hồ sơ gia nhập |
| **Member** (thành viên) | KhachLink bằng SĐT + OTP | Xem quyền lợi, vốn góp, quyết toán |
| **Owner/Officer HTX** | ShopERP | Hiện (pilot): duyệt đơn gia nhập + cấu hình Điều lệ. Economic engine do SystemAdmin ghi hộ — xem chương 5 |
| **SystemAdmin** | ShopERP | Cross-tenant, cấu hình nền tảng + **vận hành hộ economic engine HTX trong pilot** (chương 5.B) |

---

## 3. Role: Người dân / Người nộp đơn

### 3.1. Đăng nhập KhachLink

1. Mở storefront (vd `https://diemthuong2-demo.timlathay.com`)
2. Vào trang **Đăng nhập** → nhập số điện thoại → nhận OTP → nhập OTP
3. Hệ thống cấp `customer_token` — không cần mật khẩu

### 3.2. Nộp hồ sơ xin gia nhập HTX

**Đường dẫn:** Trang chủ storefront của HTX → khối **HoptacxaPortal** → nút **"Gia nhập HTX"** → form đăng ký tại `/membership/register/{htxTenantId}`

> ⚠️ Lưu ý: trang Profile (`/profile`) chỉ **theo dõi** hồ sơ đã nộp — KHÔNG có nút tạo đơn mới. Phải bắt đầu từ trang chủ storefront.

Form đăng ký gồm các trường: **Họ và tên · Số điện thoại · Khu vực · Vai trò dự kiến · Loại thành viên · Ký tên online (tùy chọn)** — kèm khối xem Điều lệ HTX (bắt buộc đồng ý consent trước khi nộp) và chọn giấy tờ từ vault. **Form không thu thập mức vốn cam kết** — mức cam kết do quản trị viên nhập sau ở màn danh sách thành viên.

> 🔐 **Xác minh danh tính gắn với OTP thật:** đăng nhập KhachLink bằng OTP chính là xác minh mức 1 (OTP) — hệ thống tự ghi nhận vào hồ sơ. Nếu HTX cấu hình điều kiện kết nạp yêu cầu mức xác minh cao hơn (xem 5.A.2), hồ sơ sẽ bị chặn/cảnh báo khi duyệt. Mức xác minh được **đánh giá lại theo trạng thái hiện tại** lúc duyệt — applicant xác minh bổ sung sau khi nộp vẫn được tính đúng.

> 🚫 **Không nộp đơn trùng:** nếu bạn **đã là thành viên active** của HTX, hệ thống từ chối nhận đơn mới ngay từ đầu (trước đây đơn vẫn nhận rồi lỗi khó hiểu khi duyệt). Một người chỉ có 1 hồ sơ đang chờ xử lý mỗi HTX — hồ sơ bị từ chối thì được nộp lại bình thường.

Luồng trạng thái hồ sơ:

```
Draft → Submit → Submitted → (Approved ✅ / NeedInfo 🔄 / Rejected ❌)
                     ↑________resubmit________|
```

| Bước | Thao tác |
|---|---|
| 1. Tạo hồ sơ | Hệ thống tạo hồ sơ **Draft** — applicant tự động gắn với tài khoản đang đăng nhập (chống giả mạo — IDOR-safe) |
| 2. Điền thông tin + đồng ý Điều lệ | Thông tin cá nhân, vai trò dự kiến, loại thành viên; tick đồng ý Điều lệ (bắt buộc — "Bạn cần đồng ý với Điều lệ để tiếp tục") |
| 3. Nộp hồ sơ | Bấm **Nộp** — chuyển `Submitted` |
| 4. Theo dõi | Trang **"Hồ sơ gia nhập HTX"** (`/membership/my`, vào từ nút track hoặc section trên Profile) hiển thị trạng thái mọi hồ sơ trên **mọi HTX** (cross-tenant có chủ đích) |
| 5. Bổ sung | Nếu bị trả về `NeedInfo` (thiếu thông tin) → sửa → **Nộp lại** (`resubmit`) |

### 3.3. Sau khi được duyệt

Khi ban quản trị duyệt (`Approved`), hệ thống tự động:
- Tạo bản ghi **Member** với mã thành viên dạng `HTX-<năm>-<số>` (vd `HTX-2026-0001`)
- Liên kết tài khoản KhachLink của bạn với membership
- Mục **"Hợp tác xã của tôi"** xuất hiện trên trang Profile

---

## 4. Role: Thành viên HTX

### 4.1. Màn hình chính: "Quyền lợi thành viên HTX"

**Đường dẫn:** `/coop/statement` trên KhachLink (vào từ Profile → Hợp tác xã của tôi → chọn membership)

Nếu thuộc nhiều HTX, chọn membership muốn xem ở đầu trang.

### 4.2. Các khối thông tin trên màn hình

| Khối | Nội dung | Ghi chú |
|---|---|---|
| **Thẻ thành viên** | Mã TV (vd HTX-2026-0001), loại thành viên, trạng thái Active | |
| **Vốn góp** | Đã góp / cam kết / còn thiếu (vd: đã góp 15tr, cam kết 20tr, còn thiếu 5tr) | Theo dõi tiến độ nghĩa vụ vốn |
| **Điểm đóng góp kỳ này** | Sử dụng DV (tổng giá trị giao dịch với HTX) · Thù lao · **Weighted %** — tỷ trọng của bạn trong pool | Chạy theo công thức trong cấu hình phân phối |
| **Quyền lợi dự kiến** | Số tiền **ước tính** bạn được chia nếu quyết toán ngay bây giờ | ⚠️ Luôn kèm banner **"Số liệu minh họa — chưa quyết toán. Quyền lợi chính thức theo nghị quyết Đại hội thành viên"** |
| **Đã quyết toán** | Số tiền **thực nhận** từ các kỳ đã chi (vd "Đã quyết toán 2026-Q4: 6,313,846đ — Số thực nhận sau khấu trừ TNCN") | Đây mới là số chính thức |
| **Quỹ chung HTX** | Số dư quỹ chung của HTX | **Chỉ hiện khi HTX opt-in công khai tài chính** (xem 5.B.7) |

### 4.3. Điều thành viên liên kết KHÔNG thấy

Thành viên liên kết không góp vốn (`LinkedNonCapitalMember`) khi mở trang này:
- Vẫn thấy: vốn góp (nếu có), quỹ chung (nếu HTX công khai)
- **Không thấy**: điểm đóng góp, quyền lợi dự kiến, quyết toán — vì không thuộc pool phân phối theo Đ86.3a

### 4.4. Giao dịch với HTX

Mục **"Giao dịch với HTX"** trên trang statement liệt kê các đơn hàng/dịch vụ của bạn qua HTX — đây là cơ sở tính điểm đóng góp. Mua bán càng nhiều qua HTX → tỷ trọng weighted càng cao → phần chia cuối kỳ càng lớn.

---

## 5. Vận hành nghiệp vụ quản trị HTX — giai đoạn pilot

> ⚠️ **QUAN TRỌNG — mô hình vận hành hiện tại (pilot):** toàn bộ màn economic engine (sổ vốn, classification, patronage, nghị quyết, distributions, quỹ, governance, văn bản) yêu cầu quyền **SystemAdmin** của nền tảng — đội vận hành Vạn An **ghi hộ** cho HTX. Chủ sở hữu tenant HTX (Owner) hiện chỉ truy cập được 2 màn membership (5.A). Khi nào mở quyền Owner tự vận hành economic engine là quyết định roadmap riêng.

### 5.A. Màn hình dành cho Owner/Ban quản trị tenant HTX

Owner tenant HTX đăng nhập ShopERP thấy nhóm menu **"Thành viên HTX"** (chỉ hiện khi tenant có Type=HTX) với đúng 2 màn:

#### 5.A.1. Hồ sơ xét duyệt — `/admin/membership` (MembershipApplications)

| Thao tác | Kết quả |
|---|---|
| **Approve** (duyệt) | Tạo Member record + gán mã thành viên + liên kết customer account |
| **NeedInfo** (yêu cầu bổ sung) | Trả hồ sơ về cho applicant kèm ghi chú thiếu gì |
| **Reject** (từ chối) | Đóng hồ sơ, ghi lý do |

> ⚠️ Officer phải thuộc đúng tenant HTX của hồ sơ — hệ thống kiểm tra tenant claim, không duyệt chéo được.
>
> ℹ️ Nếu applicant **đã là thành viên active** (vd được thêm trực tiếp trước đó), duyệt sẽ bị từ chối với thông báo rõ ràng (HTTP 409): *"Applicant đã là thành viên active của HTX — không thể duyệt hồ sơ trùng..."* — xử lý bằng cách từ chối hồ sơ kèm lý do, không phải lỗi hệ thống.

**Kiểm tra điều kiện kết nạp tự động (admission rules):** khi bấm **Approve**, hệ thống tự đánh giá hồ sơ theo điều kiện HTX đã cấu hình (xem 5.A.2):

- **Không vi phạm** (hoặc HTX chưa cấu hình điều kiện nào) → duyệt ngay như cũ.
- **Vi phạm điều kiện CHẶN** (vd: chưa đạt mức xác minh danh tính yêu cầu, vượt trần thành viên) → dialog **"Duyệt ngoại lệ"** hiện ra, liệt kê rõ vi phạm điều kiện nào. Officer vẫn có thể duyệt theo thẩm quyền điều lệ, nhưng **bắt buộc nhập lý do override** — lý do cùng snapshot vi phạm được ghi vĩnh viễn vào hồ sơ (audit, không được âm thầm — cùng triết lý maker-checker).
- **Chỉ vi phạm CẢNH BÁO** (khu vực ngoài danh sách ưu tiên) → vẫn duyệt được bình thường, hệ thống chỉ ghi snapshot cảnh báo vào hồ sơ.

#### 5.A.2. Cấu hình HTX (Điều lệ) — `/admin/membership/htx-profile` (MembershipHtxProfile)

Bật chế độ HTX cho tenant + cập nhật **phiên bản Điều lệ** (consent — thành viên đồng ý điều lệ phiên bản nào khi đăng ký). Đây là bước bắt buộc khi onboard — mọi nghiệp vụ khác đều cần profile này tồn tại.

**Card "Điều kiện kết nạp thành viên"** — Owner HTX tự cấu hình điều kiện machine-checkable, hệ thống tự kiểm tra khi duyệt hồ sơ (5.A.1):

| Điều kiện | Mức | Ý nghĩa |
|---|---|---|
| **Xác minh danh tính tối thiểu** | CHẶN | Chưa xác thực → OTP (L1) → Thông tin cá nhân (L2) → KYC (L3) → Thủ công (L4). Hồ sơ thấp hơn mức này bị chặn. Mức xác minh là **trạng thái thật** của applicant (L1 chỉ có sau khi OTP-verify thật qua đăng nhập KhachLink), được đánh giá lại đúng thời điểm duyệt |
| **Phí/vốn gia nhập phải hoàn tất** | CHẶN | Bật khi điều lệ yêu cầu nộp phí/vốn trước khi kết nạp |
| **Vai trò đang tuyển** | CHẶN | Chỉ nhận hồ sơ có vai trò dự kiến trong danh sách (VD: `Seller;Supplier`) |
| **Trần thành viên** | CHẶN | Không kết nạp thêm khi đã đạt số thành viên active cùng loại |
| **Khu vực ưu tiên** | CẢNH BÁO (mềm) | Chỉ cảnh báo cho officer kiểm tra tay — vì khu vực là text tự do, không chặn cứng |

Nguyên tắc vận hành:

- Cấu hình **theo từng loại thành viên** (chính thức / liên kết góp vốn / liên kết không vốn) — thường chỉ loại chính thức cần điều kiện chặt.
- Tạo điều kiện mới cùng loại sẽ **thay thế** bộ đang áp dụng (bộ cũ chuyển "Ngừng", vẫn xem được — versioned).
- **Không retroactive**: điều kiện chỉ áp cho hồ sơ duyệt sau ngày hiệu lực — thành viên đã kết nạp trước đó không bị ảnh hưởng.
- HTX chưa cấu hình điều kiện nào → duyệt thủ công hoàn toàn như trước.

### 5.B. Màn hình SystemAdmin — vận hành hộ economic engine

Các màn sau nằm trong nhóm menu **"Hệ thống"** của SystemAdmin (KHÔNG hiện cho Owner tenant HTX). Sysadmin chọn HTX cần thao tác qua `htx-picker` ở đầu mỗi màn.

#### 5.B.1. Danh sách thành viên — `/admin/membership/members` (MembershipMembers)

Quản lý member records cross-tenant — danh sách hiển thị **tên thành viên** (resolve từ hồ sơ customer/doanh nghiệp), mã thành viên, loại thành viên, **ngày gia nhập** (JoinedAt — quan trọng vì hệ thống tính "member tại thời điểm giao dịch"), trạng thái, và **mức vốn góp cam kết**.

**Sửa vốn cam kết** (`CapitalContributionAmount`): bấm nút sửa trên từng dòng → modal nhập mức cam kết → lưu. Bắt buộc nhập sau khi kết nạp vì form đăng ký của applicant không thu thập — nếu bỏ trống, pool vốn distribution và tỷ lệ hoàn thành cam kết trên member statement sẽ sai.

#### 5.B.2. Sổ vốn góp — `/admin/htx/capital` (HtxCapital)

Ghi nhận vốn góp thực nộp:

- **Ghi vốn góp** (Contribution): số tiền, loại tài sản (tiền mặt/hiện vật), ngày hiệu lực, chứng từ kèm theo
- Mức **cam kết** không nhập ở màn này — nhập ở màn members (5.B.1); sổ này theo dõi phần thực nộp so với cam kết

#### 5.B.3. Phân loại giao dịch — `/admin/htx/classification` (HtxClassification, Đ4.1)

Nghiệp vụ nền tảng của cả cỗ máy kinh tế: phân loại đơn hàng thành **giao dịch nội bộ HTX** (member-at-time-T: chỉ tính giao dịch xảy ra SAU khi khách đã là thành viên).

- **Run classification**: quét orders mới, gắn cờ nội bộ + gắn member
- **Reconcile**: đối chiếu lại khi có thay đổi membership
- Giao dịch của khách **không phải thành viên** không vào sổ patronage

#### 5.B.4. Thu/chi nội bộ + Báo cáo Patronage — `/admin/patronage` (HtxPatronage)

- **Báo cáo Patronage (Đ86.3a)**: pool phân phối theo kỳ — tổng usage, điểm weighted từng thành viên chính thức. Thành viên liên kết tự động bị loại khỏi bảng này
- **Revenue/cost entries** — form ghi thu/chi tay + nút tập hợp hoa hồng tự động nằm trong màn **Distributions** (`/admin/htx/distributions`, khối "Ghi thu tay"/"Ghi chi tay" ở phần nhập liệu kỳ): ghi phần doanh thu dịch vụ HTX giữ lại (KHÔNG ghi doanh số shop thành viên — UC-ECO-02) và chi phí hoạt động chung

#### 5.B.5. Nghị quyết phân phối — `/admin/htx/resolutions` (HtxResolutions)

Quản lý nghị quyết Đại hội về phân phối thặng dư cuối kỳ:

1. **Tạo nghị quyết**: kỳ (vd "2026-Q4"), tổng thặng dư, các tỷ lệ theo nghị quyết Đại hội — nghị quyết mới ở trạng thái **Nháp** (Draft), số nghị quyết chỉ được cấp khi phê duyệt
2. **Xóa nghị quyết nháp**: nhập nhầm có thể xóa — nút **Xóa** chỉ hiện với bản nháp; nghị quyết đã phê duyệt là **bất biến**, không xóa/sửa được (audit)
3. **Phê duyệt nghị quyết** (approved): nghị quyết phải ở trạng thái approved mới generate distribution run được
4. **Cấu hình phân phối mặc định** (nút **"Config Điều lệ"** trên cùng trang): sàn % pool đóng góp, sàn % trích quỹ nguồn ngoại, trọng số sử dụng/lao động (tổng phải = 100%), hiệu lực từ ngày — versioned, mỗi lần lưu là 1 version mới (audit theo Đ64.5). Config này chi phối số **"dự kiến"** trên member statement; card "Config tỷ lệ Điều lệ" trên trang hiển thị config hiện hành hoặc badge "Mặc định luật (chưa cấu hình)"

#### 5.B.6. Distribution run — `/admin/htx/distributions` (HtxDistributions)

Nghiệp vụ chia tiền cuối kỳ — quy trình 4 bước:

```
Generate → Approve → Create Voucher → Mark Paid
```

| Bước | Ai làm | Chi tiết |
|---|---|---|
| 1. **Generate** (`generate-btn`) | Sysadmin thứ nhất (vai trò "người tính") | Hệ thống tính chia theo nghị quyết: trích quỹ → phần còn lại → chia theo weighted share từng thành viên. Hiển thị **warnings** nếu có phần chưa phân bổ (vd tỷ lệ nghị quyết không khớp 100%) |
| 2. **Approve** (`approve-run`) | **Sysadmin/officer KHÁC người generate** | ⚠️ **Kiểm soát 4-mắt (maker-checker) bắt buộc**: hệ thống TỪ CHỐI nếu người duyệt chính là người tính — đây là kiểm soát nội bộ chống gian lận, không phải lỗi. Trong pilot cần 2 tài khoản sysadmin/officer khác nhau |
| 3. **Create Voucher** (`create-voucher`) | Sysadmin (vai trò kế toán) | Hệ thống sinh **phiếu chi kế toán thật** (vd `PC-2026-00001`) + bút toán journal (Nợ 421 / Có 111 / Có 3335 TNCN) — chi qua sổ kế toán, không phải số liệu ảo |
| 4. **Mark Paid** (`mark-paid`) | Sysadmin (vai trò thủ quỹ) | Xác nhận đã chi tiền thực tế → run chuyển `Paid` → số liệu xuất hiện ở mục "Đã quyết toán" của từng thành viên. **Phần trích quỹ của run tự động phản ánh vào sổ quỹ chung** (xem 5.B.7) — không cần ghi tay, không ghi trùng nếu bấm lại |

Phân bổ điển hình của một run (ví dụ thặng dư 30tr): trích quỹ 6tr (20%) → còn 24tr → patronage pool 14.4tr (60%) + capital pool 2.4tr (10%) → phần chưa phân bổ hiện warning.

#### 5.B.7. Quỹ chung HTX — `/admin/htx/fund` (HtxFund, Đ84–Đ87)

Quản lý quỹ chung không chia (Đ84):

- **Ghi entries** với 5 loại nguồn (`FundEntrySource`):
  - `InternalIncomeTrich` — trích từ thu nhập nội bộ (theo điều lệ, vd 5%)
  - `ExternalIncomeTrich` — trích từ thu nhập ngoài
  - `AssetTransfer` — trích từ thặng dư theo nghị quyết (vd 20%)
  - `Donation` — quà tặng/viện trợ/đóng góp (Đ84.1d)
  - `Usage` — chi từ quỹ (**số ÂM**, theo dõi outflow)
- Mỗi entry ghi: kỳ, số tiền, căn cứ (basis), số chứng từ (documentRef)
- **Công khai tài chính** (`publish`): bật `PublishFinancialsToMembers` → thành viên thấy số dư quỹ trên statement của mình (rule GOV-03). Khuyến nghị bật để minh bạch theo tinh thần Luật HTX
- **Giải thể** (`dissolution`): quy trình xử lý quỹ khi HTX giải thể — quỹ chung **không chia** theo quy định

#### 5.B.8. Quản trị — nhiệm kỳ & chức danh — `/admin/htx/governance` (HtxGovernance)

- **Nhiệm kỳ** (`terms`): tạo nhiệm kỳ mới (vd 2026–2031), xác nhận nhiệm kỳ đương nhiệm
- **Chức danh** (`positions`): bổ nhiệm thành viên vào 4 chức danh (Chủ tịch/Giám đốc/Kiểm soát viên/BQTrị) — chỉ thành viên **chính thức** (`OfficialMember`) mới được bổ nhiệm

#### 5.B.9. Văn bản hành chính — `/admin/htx/documents` (HtxDocuments)

Sinh bộ hồ sơ pháp lý HTX từ kho mẫu chuẩn (TT 09/2024/TT-BKHĐT + NĐ 295/2026):

- Giấy đề nghị đăng ký HTX
- Điều lệ HTX
- Danh sách thành viên thành lập
- Biên bản họp thành lập
- Chương trình dự kiến hoạt động
- Hướng dẫn nộp hồ sơ

**Thao tác:** chọn HTX (`htx-picker`) → Sinh văn bản/bộ hồ sơ → hệ thống tự điền dữ liệu (tên HTX, địa chỉ, danh sách thành viên…) vào mẫu → tải file **.docx** về chỉnh sửa/in. Trường hệ thống chưa có data sẽ để dòng "…………" điền tay.

> ⚠️ Văn bản sinh ra có watermark "DRAFT — CHƯA REVIEW PHÁP CHẾ" — cần rà soát pháp chế trước khi nộp thật. Validation tự động chặn sinh pack khi thiếu dữ liệu bắt buộc (vd <5 thành viên theo luật mới, thiếu chương trình hoạt động) và **hiển thị rõ lý do** để bạn bổ sung.

---

## 6. Role: Platform SystemAdmin — nghiệp vụ nền tảng

Ngoài việc vận hành hộ economic engine (chương 5.B), sysadmin còn các nghiệp vụ nền tảng:

| Nghiệp vụ | Ghi chú |
|---|---|
| Tạo tenant HTX mới | Chọn loại hình "Hợp tác xã" khi tạo tenant — HtxProfile tự provision theo; tenant HTX mới hiện ngay trong `htx-picker` các màn economic engine |
| Cấu hình distribution mặc định | Nút "Config Điều lệ" trong `/admin/htx/resolutions` — tỷ lệ tham chiếu trước khi HTX có nghị quyết riêng |
| Approve cross-check trong maker-checker | Là người approve thứ 2 trong kiểm soát 4-mắt — cần 2 tài khoản khác nhau |
| Quản lý kho mẫu văn bản | `/admin/documents` — cập nhật biểu mẫu khi thông tư thay đổi (seed version) |

> 📌 Chưa có (roadmap): màn cross-tenant audit chuyên cho HTX (giám sát gian lận liên HTX) — hiện chỉ có AuditTrail chung của hệ thống.

---

## 7. Nghiệp vụ end-to-end theo vòng đời

### 7.1. Thành lập HTX mới

```
1. Tạo tenant mới (màn Tenant management hoặc onboarding) — chọn loại hình **"Hợp tác xã"** → hệ thống TỰ ĐỘNG tạo HtxProfile kèm theo (trước đây phải provision thủ công ngoài UI)
2. Nhập 5+ thành viên thành lập (tối thiểu 5 theo luật mới)
3. Nhap muc cam ket von o man members (/admin/membership/members) + ghi von gop thuc nop (/admin/htx/capital — sysadmin)
4. Tạo nhiệm kỳ + bổ nhiệm chức danh (/admin/htx/governance)
5. Sinh bộ hồ sơ đăng ký (/admin/htx/documents) → nộp Phòng Tài chính
6. (Tùy chọn) Owner cấu hình điều kiện kết nạp tại /admin/membership/htx-profile — nên làm trước khi mở đăng ký thành viên mới
```

### 7.2. Vận hành trong kỳ (lặp lại hàng ngày/tuần)

```
1. Người dân nộp đơn gia nhập (KhachLink, tu nut "Gia nhap HTX" tren trang chu storefront) → Owner/officer HTX duyet (/admin/membership)
2. Thành viên góp vốn → ghi vào sổ vốn (/admin/htx/capital)
3. Đơn hàng phát sinh → chạy classification định kỳ (/admin/htx/classification)
4. Ghi thu/chi nội bộ HTX (form "Ghi thu tay"/"Ghi chi tay" trong /admin/htx/distributions)
5. Thành viên tự theo dõi quyền lợi dự kiến trên /coop/statement
```

### 7.3. Quyết toán cuối kỳ

```
1. Xem báo cáo patronage — kiểm tra pool trước khi họp
2. Đại hội thành viên biểu quyết → sysadmin nhập nghị quyết (/admin/htx/resolutions) → approve
3. Sysadmin generate distribution run → kiểm tra warnings
4. NGƯỜI KHÁC approve run (4-mắt)
5. Create voucher → phiếu chi PC-… sinh tự động vào kế toán
6. Chi tiền thật cho thành viên → Mark Paid — phần trích quỹ TỰ ĐỘNG vào sổ quỹ (không cần ghi tay như trước)
7. Thành viên thấy "Đã quyết toán" trên statement ngay lập tức
```

### 7.4. Giải thể HTX

Dùng chức năng `dissolution` trong màn Quỹ — xử lý quỹ chung không chia theo Đ84–Đ87 (chuyển giao theo quy định, không phân chia cho thành viên).

---

## 8. Quy tắc pháp lý tự động

| Quy tắc | Hệ thống thực thi |
|---|---|
| **Đ86.3a** — chỉ thành viên chính thức chia thặng dư | Linked member tự động bị loại khỏi pool patronage/distribution, không thấy số liệu pool trên statement |
| **Đ4.1** — giao dịch nội bộ | Chỉ tính giao dịch xảy ra sau `JoinedAt` của member (member-at-time-T) |
| **Đ84** — quỹ chung không chia | Quỹ tách sổ riêng, outflow ghi số âm, có quy trình dissolution riêng |
| Maker-checker 4 mắt | Người generate run không tự approve được |
| Tối thiểu 5 thành viên thành lập | Validation chặn sinh bộ hồ sơ khi <5 (luật 2023, thay ngưỡng 7 cũ) |
| Tính minh họa vs chính thức | Estimated benefit luôn kèm disclaimer "chưa quyết toán"; chỉ run đã Paid mới thành số chính thức |
| Thuế TNCN | Số "thực nhận" trong quyết toán đã khấu trừ TNCN |
| Điều kiện kết nạp (admission rules) | Hệ thống tự kiểm tra hồ sơ theo cấu hình HTX khi duyệt — vi phạm chặn phải override kèm lý do ghi audit, không được âm thầm |
| Chống trùng thành viên | 1 người chỉ 1 hồ sơ đang chờ/HTX; đã là member active không nộp đơn mới; duyệt trùng bị chặn 409 với thông báo rõ — thay vì lỗi database khó hiểu |
| Mức xác minh danh tính | Là trạng thái thật của applicant — OTP (L1) chỉ được ghi nhận sau khi OTP-verify thật; hệ thống đánh giá lại đúng thời điểm duyệt |

---

## 9. FAQ

**H: Vì sao thành viên không thấy "quyền lợi dự kiến"?**
Đ: 3 khả năng: (1) họ là thành viên liên kết không góp vốn — đúng luật, không thuộc pool; (2) chưa có giao dịch nào được classification; (3) chưa có cấu hình phân phối — kiểm tra `/admin/htx/resolutions` mục config.

**H: Vì sao không approve được distribution run?**
Đ: Bạn chính là người generate run đó — kiểm soát 4-mắt yêu cầu người khác duyệt. Đây là tính năng bảo mật, không phải lỗi.

**H: Số "dự kiến" và "đã quyết toán" khác nhau — cái nào đúng?**
Đ: Cả hai đều đúng theo nghĩa của nó. Dự kiến = ước tính realtime theo công thức hiện tại. Đã quyết toán = số chính thức theo nghị quyết Đại hội. Tỷ lệ nghị quyết thực tế thường khác cấu hình ước tính nên 2 số khác nhau là bình thường.

**H: Thành viên hỏi "quỹ chung bao nhiêu" — sao họ không thấy?**
Đ: HTX cần bật công khai tài chính: `/admin/htx/fund` → publish → `PublishFinancialsToMembers`. Đây là opt-in theo thiết kế GOV-03.

**H: Giao dịch cũ trước khi khách làm thành viên có được tính không?**
Đ: Không — đúng luật. Hệ thống chỉ tính giao dịch sau ngày gia nhập (member-at-time-T). Nếu nhập sai JoinedAt, sửa lại rồi chạy reconcile ở màn classification.

**H: Sinh bộ hồ sơ báo lỗi validation?**
Đ: Đọc kỹ thông báo — hệ thống liệt kê chính xác thiếu gì (vd "thiếu chương trình dự kiến hoạt động", "chưa đủ 5 thành viên"). Bổ sung xong sinh lại.

**H: Bấm Duyệt nhưng hiện dialog "Duyệt ngoại lệ" là sao?**
Đ: Hồ sơ vi phạm điều kiện kết nạp HTX đã cấu hình (vd: applicant mới xác minh OTP nhưng điều lệ đòi KYC). Đọc kỹ danh sách vi phạm trong dialog. Nếu HTX quyết định kết nạp ngoại lệ theo thẩm quyền điều lệ: nhập lý do rõ ràng (vd "HĐQT họp ngày X quyết định...") rồi xác nhận — lý do được ghi audit vĩnh viễn. Nếu không chắc: hủy dialog, dùng "Yêu cầu bổ sung" để applicant nâng cấp xác minh/hoàn thiện hồ sơ.

**H: Điều kiện kết nạp có áp dụng cho thành viên đã vào từ trước không?**
Đ: Không — điều kiện chỉ kiểm tra hồ sơ duyệt sau ngày hiệu lực (không retroactive). Thành viên hiện hữu không bị ảnh hưởng khi HTX thay đổi điều kiện.

**H: Tôi nộp đơn nhưng hệ thống báo đã là thành viên / đã có hồ sơ đang chờ?**
Đ: Đúng thiết kế chống trùng. Mỗi người chỉ có 1 hồ sơ đang xử lý mỗi HTX, và người đã là thành viên active không nộp đơn mới được. Kiểm tra trạng thái tại `/membership/my` — nếu hồ sơ cũ bị từ chối thì nộp lại được bình thường; nếu bạn cho rằng membership là nhầm, liên hệ ban quản trị HTX.

**H: Hồ sơ bị chặn vì "chưa đạt mức xác minh danh tính" dù tôi đã đăng nhập OTP?**
Đ: Mức xác minh được đánh giá theo trạng thái **hiện tại** lúc officer bấm duyệt — nếu bạn OTP-verify sau khi nộp hồ sơ, hệ thống vẫn tính đúng. Nếu HTX yêu cầu mức cao hơn OTP (vd KYC), bạn cần hoàn thiện xác minh tương ứng hoặc officer quyết định ngoại lệ theo thẩm quyền điều lệ (có ghi audit).

---

## 10. Xử lý sự cố

| Triệu chứng | Nguyên nhân thường gặp | Cách xử lý |
|---|---|---|
| Trang `/coop/statement` 404 | Đang ở storefront profile **Directory** (browse-only) | Dùng storefront FullCommerce của HTX (vd `diemthuong2-demo`) |
| Statement trống / không có mục HTX trên Profile | Tài khoản chưa liên kết membership nào | Kiểm tra đơn đã được approve chưa; kiểm tra đúng SĐT đăng ký |
| Điểm đóng góp = 0 dù đã mua hàng | Classification chưa chạy hoặc order trước JoinedAt | Chạy run classification; kiểm tra ngày gia nhập member |
| Distribution run hiện warning "chưa phân bổ" | Tổng tỷ lệ trong nghị quyết ≠ 100% phần còn lại | Điều chỉnh tỷ lệ trong nghị quyết — warning hiện đúng số tiền chưa phân bổ |
| Văn bản .docx thiếu thông tin | Trường đó chưa có trong dữ liệu HTX | Điền tay vào dòng "…………" — thiết kế có chủ đích |
| Duyệt hồ sơ bị chặn "vi phạm điều kiện kết nạp" | Admission rules đang enforce — hồ sơ không đạt điều kiện CHẶN | Override kèm lý do nếu có thẩm quyền; hoặc yêu cầu applicant bổ sung; hoặc xem lại cấu hình tại htx-profile nếu rule sai |
| Duyệt hồ sơ báo "đã là thành viên active" (409) | Applicant đã được thêm làm member trước đó — không thể tạo member trùng | Từ chối hồ sơ kèm lý do; kiểm tra danh sách thành viên nếu nghi nhầm |
| Sổ quỹ có entry trích quỹ trùng với kỳ đã quyết toán | Không phải lỗi — từ bản cập nhật 2026-12-25, trích quỹ của run TỰ động vào sổ quỹ khi Mark Paid | Không ghi tay lại phần trích quỹ của run; chỉ ghi tay các nguồn khác (quà tặng, chi quỹ…) |
| Lỗi đăng nhập ShopERP admin | Sai tài khoản/mật khẩu hoặc tài khoản chưa gán tenant HTX | Liên hệ sysadmin kiểm tra user-tenant mapping |

---

*Tài liệu này mô tả hệ thống như hiện có. Khi tính năng thay đổi, cập nhật cùng commit với thay đổi đó.*
