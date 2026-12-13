# Hướng dẫn sử dụng theo vai trò — Hệ sinh thái Hợp tác xã Vạn An

> **Phiên bản:** 2026-12
> **Áp dụng:** Hệ sinh thái HTX Vạn An — KhachLink PWA, ShopERP, Cổng HTX
> **Đối chiếu loại thành viên (`MembershipType` trong hệ thống):** `OfficialMember` (thành viên chính thức), `LinkedCapitalMember` (thành viên liên kết có góp vốn), `LinkedNonCapitalMember` (thành viên liên kết không góp vốn)

Tài liệu này viết theo 6 nhóm người dùng. Mỗi vai trò gồm: định vị → cổng truy cập → quy trình thường dùng → chỉ mục trang → ranh giới quyền hạn.

> **Chú thích trạng thái (cập nhật 2026-12-09 sau audit đối chiếu code):**
> - ✅ **Đang vận hành** — chức năng có thật, dùng được ngay
> - 🧪 **Pilot SystemAdmin** — backend/UI có thật nhưng hiện chỉ SystemAdmin thao tác (ghi hộ), chưa mở cho đúng vai trò
> - 🗓️ **Roadmap** — chưa triển khai, chỉ là định hướng

---

## Mục lục

1. [Khách hàng](#1-khách-hàng)
2. [Người bán hàng / Người giao hàng (thành viên liên kết không góp vốn)](#2-người-bán-hàng--người-giao-hàng)
3. [Thành viên chính thức](#3-thành-viên-chính-thức)
4. [Giám đốc / Chủ nhiệm HTX](#4-giám-đốc--chủ-nhiệm-htx)
5. [Hạt nhân kiến tạo](#5-hạt-nhân-kiến-tạo)
6. [SystemAdmin (quản trị hệ thống)](#6-systemadmin)

---

## 1. Khách hàng

### 1.1 Định vị

Người tiêu dùng thông thường, mua hàng tại cửa hàng thành viên của HTX qua **KhachLink PWA** (điện thoại/trình duyệt), tích điểm, theo dõi đơn. Không cần đăng ký vẫn xem và đặt được; đăng ký/đăng nhập thì tích điểm, dùng ví, xem lịch sử đơn.

### 1.2 Cổng truy cập

| Cổng | Địa chỉ | Dùng để |
|---|---|---|
| Cổng HTX | `hoptacxa.timlathay.com` | Tìm HTX → tìm cửa hàng thành viên → vào gian hàng |
| Gian hàng | `diemthuong2.khachvip.online` hoặc tên miền riêng của shop (vd `commienphi.timlathay.com`) | Đặt hàng, thanh toán, tích điểm |
| KhachLink PWA | Trình duyệt/app điện thoại | Toàn bộ chức năng khách hàng |

### 1.3 Quy trình thường dùng

**Mua hàng (đặt tại gian hàng):**
1. Vào gian hàng → xem sản phẩm → thêm giỏ → thanh toán
2. Hình thức thanh toán ✅: quét VietQR (chuyển khoản) hoặc tiền mặt/trả tại quầy. 🗓️ Thanh toán qua link Tingee: backend đã có nhưng chưa tích hợp vào checkout khách — roadmap
3. Sau khi đặt, xem trạng thái tại `/order-tracking/{orderId}` (đang làm / đang giao / hoàn tất)
4. Điểm thưởng tại `/my-loyalty`; số dư ví liên minh tại `/alliance-wallet`

**Xem giao hàng ✅:** trang theo dõi đơn `/order-tracking/{orderId}` đã có bản đồ + vị trí shipper thời gian thực — khách xem ở đây. (Lưu ý: `/community/delivery-tracking/{orderId}` là trang **thao tác của shipper** — nút xác nhận lấy hàng/giao xong — không phải trang khách.)

**Gia nhập HTX (khách → thành viên) ✅:**
Vào cổng HTX `hoptacxa.timlathay.com` → bấm nút **"Gia nhập HTX"** trên thẻ HTX muốn vào (hoặc deep-link `/membership/register/{htxTenantId}`) → đăng nhập/đăng ký tài khoản → điền đơn, ký trực tuyến hoặc tải bản ký tay → nộp đơn → theo dõi trạng thái tại **"Hồ sơ gia nhập của tôi" `/membership/my`** (vào được từ thẻ "Hồ sơ gia nhập" trên cổng hoặc mục trong `/profile`). Nếu hồ sơ bị yêu cầu bổ sung (`NeedInfo`): vào `/membership/my` → tải tài liệu bổ sung → nộp lại. Duyệt xong trở thành thành viên chính thức hoặc thành viên liên kết.

### 1.4 Chỉ mục trang

| Trang | Đường dẫn |
|---|---|
| Đơn của tôi | `/my-orders` |
| Theo dõi đơn | `/order-tracking/{OrderId}` |
| Điểm thưởng | `/my-loyalty` |
| Ví liên minh | `/alliance-wallet` |
| Thông báo | `/notifications` |
| Sản phẩm/đơn lân cận | `/community/nearby-products`, `/community/nearby-orders` |

### 1.5 Ranh giới quyền hạn

Chỉ xem đơn/ví/điểm của chính mình; không vào được trang quản trị ShopERP.

---

## 2. Người bán hàng / Người giao hàng

### 2.1 Định vị

**Thành viên liên kết** của HTX (`LinkedNonCapitalMember` không góp vốn, hoặc `LinkedCapitalMember` có góp vốn), trên KhachLink: ra quầy bán hàng, nhận đơn giao, giới thiệu thành viên — hưởng hoa hồng vào ví cộng đồng. Thành viên không góp vốn không phải đóng phí HTX, có thể nâng cấp thành có góp vốn sau.

### 2.2 Cổng truy cập

KhachLink PWA → module Cộng đồng (`/community/...`).

> ⚠️ **Hiện trạng kích hoạt:** các trang bán hàng/giao hàng chỉ dùng được sau khi có vai trò Shipper/Salesman. Hiện chưa có self-service activation — vai trò do **Owner shop hoặc SystemAdmin kích hoạt thủ công** (xác minh qua `/admin/collaborator-verification` 🧪). Người dùng muốn làm cộng tác viên cần liên hệ HTX/chủ shop để được mở quyền. (🗓️ Self-service đăng ký cộng tác viên đang trong roadmap.)

### 2.3 Quy trình thường dùng

**Người bán hàng (ra quầy):**
1. `/community/salesman-store` mở trang quầy → tạo mã QR quầy `/community/salesman-qr` → in ra cho khách quét đặt hàng
2. `/community/sales-dashboard` xem doanh số/hoa hồng hôm nay
3. `/community/wallet` ví hoa hồng → rút tiền hoặc trừ dùng

**Người giao hàng:**
1. `/community/nearby-orders` xem đơn chờ giao lân cận → nhận đơn → `/community/active-deliveries` danh sách đơn đang giao
2. Khi giao, hệ thống tự cập nhật vị trí (`DeliveryTracking`) → giao xong tải bằng chứng giao hàng
3. Hoa hồng vào `/community/wallet`

### 2.4 Chỉ mục trang

| Trang | Đường dẫn |
|---|---|
| Quầy của tôi | `/community/salesman-store` |
| Mã QR quầy | `/community/salesman-qr` |
| Bảng doanh số | `/community/sales-dashboard` |
| Đơn lân cận | `/community/nearby-orders` |
| Đơn đang giao | `/community/active-deliveries` |
| Theo dõi giao hàng | `/community/delivery-tracking/{OrderId}` |
| Sản phẩm lân cận | `/community/nearby-products` |
| Ví cộng đồng | `/community/wallet` |

### 2.5 Ranh giới quyền hạn

Chỉ đụng quầy/đơn giao/ví của chính mình; không duyệt thành viên, không xem sổ sách nội bộ HTX, không vào ShopERP.

---

## 3. Thành viên chính thức

### 3.1 Định vị

**Thành viên chính thức** (`OfficialMember`) — có góp vốn, hưởng đầy đủ quyền thành viên theo luật (biểu quyết, chia lợi nhuận, tra sổ). Trạng thái thành viên: `Active` → `Suspended`/`Resigned`/`Terminated`; trạng thái hồ sơ: `Draft → Submitted → NeedInfo → Approved/Rejected` (do HTX quyết, nền tảng không tự quyết).

### 3.2 Cổng truy cập

KhachLink PWA → khu vực thành viên; ShopERP chỉ dành cho thành viên kiêm kinh doanh (tự mở gian hàng).

### 3.3 Quy trình thường dùng

**Gia nhập HTX:**
`/membership/register/{htxTenantId}` điền đơn → đính kèm giấy tờ → chờ duyệt → theo dõi/nộp lại tại `/membership/my`. **Hiện trạng:** duyệt xong thành viên `Active` ngay; việc thu vốn góp theo điều lệ được ghi sổ vốn (`/admin/htx/capital` 🧪) sau — hệ thống chưa chặn Active theo `CapitalFeeStatus`. (🗓️ Gate vốn trước Active là thiết kế mục tiêu, chưa implement.)

**Tra quyền lợi thành viên:**
`/coop/statement` — trang quyền lợi thành viên HTX: vốn góp, phần chia phải nhận/đã nhận, giao dịch nội bộ.

**Ví liên minh:** `/alliance-wallet` — lợi tức/hồi huống vào ví, xem sao kê.

**Gian hàng riêng (nếu tự kinh doanh):** vào ShopERP dùng chức năng gian hàng (nhận đơn `/orders`, POS `/pos`, màn hình bếp `/kitchen`, báo cáo).

### 3.4 Chỉ mục trang

| Trang | Đường dẫn |
|---|---|
| Quyền lợi thành viên | `/coop/statement` |
| Ví liên minh | `/alliance-wallet` |
| Đơn gia nhập | `/membership/register/{HtxTenantId}` |
| Đơn của tôi | `/my-orders` |

### 3.5 Ranh giới quyền hạn

Thành viên xem sổ/quyền lợi của chính mình; không duyệt gia nhập người khác, không xem sổ quản trị toàn HTX và quỹ cộng đồng (đó là việc của Chủ nhiệm/Hạt nhân).

---

## 4. Giám đốc / Chủ nhiệm HTX

### 4.1 Định vị

Người đại diện pháp luật/người phụ trách chính của HTX, dùng trọn quyền phần quản trị HTX trong ShopERP: duyệt gia nhập, quản trị (nhiệm kỳ/chức danh), sổ phân loại, ra nghị quyết phân phối, công khai văn kiện, quản quỹ cộng đồng và cộng tác viên.

### 4.2 Cổng truy cập

ShopERP → menu trái nhóm **Hợp tác xã** và khu **Admin**.

### 4.3 Quy trình thường dùng

**Duyệt đơn gia nhập:**
`/admin/membership` danh sách đơn → xem chi tiết (MembershipApplication) → Duyệt / Từ chối / Yêu cầu bổ sung (`NeedInfo`) → duyệt xong `/admin/membership/members` sổ thành viên tự cập nhật.

**Quản trị:**
- `/admin/membership/htx-profile` hồ sơ HTX ✅
- `/admin/htx/governance` nhiệm kỳ & chức danh (CoopGovernanceTerm/Position) — chuyển kỳ, bổ nhiệm 🧪
- `/admin/htx/resolutions` nghị quyết (DistributionResolution) — công khai phương án phân phối 🧪
- `/admin/documents` **Kho văn bản mẫu** (menu "Hệ thống") 🧪 — kho đa loại hình: HKD/TNHH 1TV/TNHH 2TV+/Cổ phần/DNTN/HTX. Chọn tenant → auto-filter mẫu đúng loại hình → params tự điền từ dữ liệu hệ thống (tên, trụ sở, MST, vốn điều lệ, nhiệm kỳ, phương án phân phối…) → render + tải .docx. Phụ lục ngành (annex) không hiển thị riêng — tự merge vào điều lệ theo sector. Route cũ `/admin/htx/documents` vẫn hoạt động (alias).

**Sổ kinh tế:**
- `/admin/htx/capital` sổ vốn góp (CoopCapitalEntry) 🧪
- `/admin/htx/classification` phân loại nghiệp vụ (TransactionClassification) 🧪
- `/admin/htx/distributions` thực thi phân phối (CoopDistributionRun) 🧪
- `/admin/htx/fund` quỹ chung (HtxCommonFund) 🧪
- `/admin/patronage` hồi huống 🧪

> ⚠️ **Pilot SystemAdmin:** các trang `/admin/htx/*`, `/admin/documents` và `/admin/patronage` hiện chỉ **SystemAdmin** truy cập được (ghi sổ hộ HTX) — Chủ nhiệm HTX chưa có quyền/menu tự thao tác. Menu Owner của tenant HTX hiện chỉ có `/admin/membership` + `/admin/membership/htx-profile`. (🗓️ Cấp quyền Chủ nhiệm HTX tự vận hành là roadmap — cần quyết định phân quyền.)

**Cộng đồng & cộng tác viên:**
- `/admin/community-fund` quỹ cộng đồng 🧪
- `/admin/collaborator-verification` duyệt cộng tác viên 🧪
- `/admin/community/admin-panel`, `/admin/community/fraud-flags`, `/admin/community/fraud-stats` quản cộng đồng & chống gian
- `/community/owner-panel` bảng điều khiển chủ shop

**Công tắc tính năng gian hàng:** `/settings/shop-features` (gồm công tắc thông báo + đọc tiền TTS khi nhận thanh toán).

### 4.4 Chỉ mục trang (quản trị HTX)

| Chức năng | Đường dẫn |
|---|---|
| Đơn gia nhập | `/admin/membership` |
| Sổ thành viên | `/admin/membership/members` |
| Hồ sơ HTX | `/admin/membership/htx-profile` |
| Quản trị | `/admin/htx/governance` |
| Nghị quyết | `/admin/htx/resolutions` |
| Kho văn bản mẫu | `/admin/documents` (alias `/admin/htx/documents`) |
| Vốn góp | `/admin/htx/capital` |
| Phân loại nghiệp vụ | `/admin/htx/classification` |
| Phân phối | `/admin/htx/distributions` |
| Quỹ chung | `/admin/htx/fund` |
| Hồi huống | `/admin/patronage` |
| Quỹ cộng đồng | `/admin/community-fund` |
| Duyệt cộng tác viên | `/admin/collaborator-verification` |

### 4.5 Ranh giới quyền hạn

Quyền quản trị HTX giới hạn trong HTX của mình; chức năng tầng nền tảng (mở tenant, tên miền, cấu hình cổng thanh toán, edge cell) thuộc SystemAdmin.

---

## 5. Hạt nhân kiến tạo

### 5.1 Định vị

> ⚠️ **Hiện trạng:** "Hạt nhân kiến tạo" chưa là vai trò kỹ thuật trong hệ thống (domain chỉ có Shipper/Salesman). Các thao tác bên dưới hiện do **Owner tenant** (`/community/owner-panel`) hoặc **SystemAdmin** (`/admin/community/*`) thực hiện. Mục này mô tả phân vai vận hành mục tiêu. 🗓️

Người **khởi xướng và dựng hệ thống cộng tác viên** của HTX — tổ chức nhóm người bán hàng/giao hàng/chủ quầy nhỏ thành mạng lưới cộng tác: duyệt tư cách cộng tác viên, quản chi quỹ cộng đồng, điều hành các module cộng đồng (cơm từ thiện, mua chung, sàn việc), duy trì đấu nối edge cell.

### 5.2 Cổng truy cập

ShopERP (nếu kiêm gian hàng) + phía cộng đồng KhachLink. Thao tác quản trị chủ yếu ở khu Admin ShopERP và các panel `/community/`.

### 5.3 Quy trình thường dùng

**Duyệt cộng tác viên:** `/admin/collaborator-verification` — xem tư cách, hồ sơ xác minh, phê duyệt/từ chối.

**Quỹ cộng đồng:** `/admin/community-fund` — sổ thu chi quỹ (CommunityFundSpendRecord), chi hợp lệ (từ thiện, cứu trợ, khuyến khích).

**Quản cộng đồng:** `/admin/community/admin-panel` panel tổng + `/admin/community/fraud-flags`/`fraud-stats` xem chống gian; `/community/owner-panel` phía chủ shop.

**Vận hành module cộng đồng:** Cộng tác viên ✅ / Cơm từ thiện ✅ — hạn mức tham gia (CommunityEligibilityThresholds), quy thuộc công nạp (AppInstallAttribution). **Mua chung / Sàn việc 🗓️ chưa triển khai** — trên cổng chỉ là thẻ "Sắp ra mắt".

### 5.4 Chỉ mục trang

| Chức năng | Đường dẫn |
|---|---|
| Duyệt cộng tác viên | `/admin/collaborator-verification` |
| Quỹ cộng đồng | `/admin/community-fund` |
| Panel cộng đồng | `/admin/community/admin-panel` |
| Chống gian | `/admin/community/fraud-flags`, `/admin/community/fraud-stats` |
| Panel chủ shop | `/community/owner-panel` |
| Tin nhắn nội bộ | `/community/messages` |

### 5.5 Ranh giới quyền hạn

Hạt nhân quản "cộng đồng" và "hệ thống cộng tác viên"; nghiệp vụ pháp định HTX (duyệt gia nhập, nghị quyết phân phối, văn kiện điều lệ) thuộc Chủ nhiệm HTX.

---

## 6. SystemAdmin

### 6.1 Định vị

Quản trị tầng nền tảng: mở tenant/gian hàng, tên miền & instance, công tắc tính năng, cấu hình cổng thanh toán, thiết bị edge cell, giám sát vận hành. Toàn quyền đa tenant.

### 6.2 Cổng truy cập

Khu Admin của ShopERP (đăng nhập tài khoản SystemAdmin).

### 6.3 Quy trình thường dùng

**Mở cửa hàng cho tenant (chuỗi đầy đủ):**
1. `/admin/tenants` tạo tenant → 2. `/admin/shop-instances` gắn instance ShopERP VPS → 3. `/admin/khachlink-instances` tạo gian hàng → 4. `/admin/domains` gắn tên miền (subdomain hoặc riêng) → 5. kiểm tra gian hàng truy cập được

**Công tắc tính năng:** `/admin/valcn-features` — các tính năng VALCN v2 (phí nền tảng/ngân sách điểm/hoàn đảo); `/admin/background-services` công tắc tác vụ nền.

**Cấu hình cổng thanh toán:** `/admin/commerce-mode` → thẻ Payment Gateway — nhập merchantId/shopId/VA cho tenant (xem `Payment_Order_Tenant_Guide.md`).

**Edge cell:** `/admin/cells` — duyệt thiết bị Edge Cell/phát gói cấu hình (WireGuard mesh, NATS leaf), thiết bị báo fingerprint lần đầu → Approve → phát bundle.

**Giám sát:** `/admin/network-dashboard` bảng điều khiển kinh doanh đa tenant; `/admin/background-services` hàng đợi & nhật ký tác vụ.

### 6.4 Chỉ mục trang

| Chức năng | Đường dẫn |
|---|---|
| Tenant | `/admin/tenants` |
| Instance ShopERP | `/admin/shop-instances` |
| Instance gian hàng | `/admin/khachlink-instances` |
| Tên miền | `/admin/domains` |
| Công tắc tính năng | `/admin/valcn-features` |
| Tác vụ nền | `/admin/background-services` |
| Bảng mạng | `/admin/network-dashboard` |
| Cấu hình thanh toán | `/admin/commerce-mode` |
| Edge cell | `/admin/cells` |

### 6.5 Ranh giới quyền hạn

Chỉ đụng cấu hình tầng nền tảng & thiết bị; không thay Chủ nhiệm duyệt nghiệp vụ HTX (gia nhập, nghị quyết), không đặt hàng thay khách.

---

## Phụ lục A — Ma trận vai trò × cổng truy cập

| Vai trò | Cổng HTX | KhachLink | ShopERP | Khu Admin |
|---|---|---|---|---|
| Khách hàng | ✓ (dạo shop) | ✓ (đặt/tích điểm/ví) | — | — |
| Người bán/giao | — | ✓ (quầy/giao/ví) | — | — |
| Thành viên chính thức | — | ✓ (quyền lợi/ví) | ✓ (nếu tự kinh doanh) | — |
| Chủ nhiệm HTX | — | — | ✓ | ✓ (quản trị HTX) |
| Hạt nhân kiến tạo | ✓ (module cộng đồng) | ✓ | ✓ (nếu kiêm) | ✓ (cộng đồng/CTV) |
| SystemAdmin | — | — | — | ✓ (toàn nền tảng) |

## Phụ lục B — Loại thành viên & trạng thái hồ sơ

| `MembershipType` | Ý nghĩa | Góp vốn |
|---|---|---|
| `OfficialMember` | Thành viên chính thức | Có |
| `LinkedCapitalMember` | Thành viên liên kết có góp vốn | Có |
| `LinkedNonCapitalMember` | Thành viên liên kết không góp vốn (điển hình: người bán/giao) | Không |

Máy trạng thái hồ sơ: `Draft → Submitted → NeedInfo ⇄ Submitted → Approved / Rejected`; trạng thái thành viên: `Active → Suspended / Resigned / Terminated` (hồ sơ không xóa vật lý).
