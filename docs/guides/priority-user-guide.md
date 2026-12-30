# Hướng dẫn sử dụng — Vạn An Priority

> **Đối tượng:** Khách hàng (Customer) · Nhân viên (Staff) · Chủ shop (Owner) · Quản trị hệ thống (System Admin)
> **Phạm vi:** Toàn bộ module Priority Phase 0–Phase 5 + **Phase 7 VIP Silo** (gói VIP riêng của quán) — Consent/Privacy → Priority Experience → Commercialization → Concierge → Cross-Tenant Expansion → Tenant-owned VIP packages
> **Nguồn:** SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` + `SRS_VanAn_Priority_v2.3_VipSiloMode.md` + codebase thực tế. Cập nhật 2026-12-27 (VIP Silo PR7A–F shipped + RV demo pass; `Price_Includes_Vat` flag shipped).
> **⚠️ Trạng thái UI:** các mục đánh dấu `🚧 PR5C` là tính năng backend đã hoạt động nhưng đang được bổ sung navigation/UI hoàn chỉnh — trước mắt truy cập bằng URL trực tiếp.

---

## Mục lục

1. [Tổng quan](#1-tổng-quan)
2. [Khách hàng — KhachLink PWA](#2-khách-hàng--khachlink-pwa)
3. [Nhân viên — ShopERP](#3-nhân-viên--shoperp)
4. [Chủ shop (Owner) — ShopERP](#4-chủ-shop-owner--shoperp)
5. [Quản trị hệ thống — ShopERP Admin](#5-quản-trị-hệ-thống--shoperp-admin)
6. [Câu hỏi thường gặp](#6-câu-hỏi-thường-gặp)

---

## 1. Tổng quan

**Vạn An Priority** là trải nghiệm "được ưu tiên thật" cho khách VIP, xây trên 3 trụ cột:

| Trụ cột | Ý nghĩa |
|---|---|
| **Được nhận diện** | Check-in QR/geofence → nhân viên nhận thông báo và biết trước tên hiển thị của khách |
| **Được ưu tiên** | Priority Inbox đưa khách VIP lên hàng đầu; concierge chat/voice/video 1-chạm |
| **Kiểm soát dữ liệu** | Khách quyết định chia sẻ gì, với ai — thu hồi bất cứ lúc nào (Privacy as Luxury) |

Nguyên tắc nền tảng (SRS §8): *"Luxury is service, not skin"* — cảm giác đẳng cấp đến từ dịch vụ, không phải màu sắc giao diện.

### Kiến trúc trải nghiệm 3 lớp

- **L1 — Visual elevation:** premium theme (ink + gold, serif) tự động áp dụng khi Priority Mode bật
- **L2 — Priority Hub `/priority`:** thẻ thành viên số + QR cá nhân + nút concierge
- **L3 — Service moments:** chào đúng tên, badge ưu tiên khi checkout, skip-queue — **quan trọng nhất**

### Vanity entry — ✅ ĐÃ LIVE trên demo (PR-A)

Entry chuyên cho trải nghiệm VIP đã triển khai theo đúng thiết kế "cùng một KhachLink PWA":

- **Demo:** `https://priority-demo.timlathay.com` — truy cập root tự redirect 302 vào Priority Hub `/priority`
- Domain này cũng là **điểm đến của QR/NFC tại bàn** (xem §2.3) — khách quét là vào thẳng flow priority, không lạc vào trang chủ chung
- Production: domain vanity tương đương sẽ cấu hình cùng pattern khi go-live

---

## 2. Khách hàng — KhachLink PWA

### 2.1. Bật Priority (opt-in)

1. Mở KhachLink → **Hồ sơ** (`/profile`)
2. Mục **Vạn An Priority** → xem màn giới thiệu
3. Chọn opt-in — hệ thống yêu cầu đồng ý cho các mục đích **bắt buộc**:
   - `IdentityProcessing` — xử lý danh tính để tạo hồ sơ Priority
   - `Presence` — xác định khách đang ở tenant
   - `ProfileSharing` — cho phép tenant xem hồ sơ tối thiểu
   - *(tuỳ chọn, không bắt buộc)* `Personalization` — cá nhân hoá trải nghiệm
4. Sau khi opt-in: Priority Mode có thể bật/tắt tuỳ ý

**Lưu ý:**
- Opt-in là **hoàn toàn tự nguyện** — không bắt buộc để dùng app (SRS §7.1)
- **Khách dưới 16 tuổi:** chế độ `minor_restricted` — cross-tenant sharing bị chặn, privacy settings khoá ở mức bảo vệ cao nhất
- Tenant phải có feature `Priority_Enabled` do chủ shop bật thì opt-in mới có hiệu lực tại tenant đó

### 2.2. Priority Mode — bật/tắt

Trong mục Priority ở Profile:
- **Bật Priority Mode** → khách nhận diện được ưu tiên tại tenant khi check-in
- **Tắt Priority Mode** → **phiên đang mở (nếu có) đóng ngay lập tức** (AC-04). Đây là quyền kiểm soát tức thì của khách — không cần chờ checkout
- Opt-out hoàn toàn → revoke consent (append-only — lịch sử vẫn giữ trong audit, chỉ thu hồi quyền hiện tại)

### 2.3. Check-in Priority tại cửa hàng

Các cách check-in hiện có:

1. **Quét QR tại bàn/quầy (pilot chính — PR-A):** QR in tại bàn encode deep link `https://priority-demo.timlathay.com/priority/checkin/{tenantId}`. Khách quét bằng camera điện thoại bất kỳ (không cần mở app trước):
   - **Đã login:** check-in **tự động ngay khi trang load — 0 chạm**
   - **Chưa login:** chuyển qua màn login (OTP/Google), xong **tự quay lại đúng chỗ check-in** nhờ cơ chế returnUrl — không mất flow
2. **Chạm NFC tag tại bàn:** tag NFC (NTAG213/215, ghi bằng smartphone thường qua app NFC Tools) chứa cùng URL như QR — iPhone XS trở lên và Android đọc được ngay cả khi màn hình khóa, không cần cài gì thêm. Trải nghiệm premium: *chạm là xong*
3. **QR check-in cá nhân trên Priority Hub** — nhân viên quét mã của khách tại quầy (xem §3.1)
4. **Booking check-in** — đến đúng giờ đặt trước

**Lưu ý:** self check-in bằng geofence nền **không khả thi trên PWA** (hệ điều hành không cho web app theo dõi vị trí nền) — đã hoãn, chờ native app. QR/NFC tại bàn là giải pháp thay thế cho pilot.

Sau check-in thành công:
- Phiên `PriorityVisitSession` mở ra, thời hạn ~4 giờ
- Nhân viên đúng ca, đúng quyền nhận push/SignalR **trong vòng 3 giây** với thông tin tối thiểu theo sharing grant khách đã cho phép
- Nhân viên **không thấy CustomerId** — chỉ thấy Display Name, tier badge, preferences đã chia sẻ
- **Lưu ý:** opt-in chưa tự tạo sharing grant — nếu khách chưa bật grant trong Privacy Dashboard, nhân viên chỉ thấy tên generic "Khách Priority". Khách muốn nhân viên thấy tên/tier thì bật sharing grant (BasicProfile...) tại §2.7

### 2.4. Khách lần đầu — Magic QR onboarding tại quầy (PR-B)

Dành cho khách **chưa từng có tài khoản** — nhân viên tạo mã mời ngay tại quầy:

1. Nhân viên mở panel Priority onboarding (màn quầy) → chọn gói VIP → hệ thống sinh **magic QR/link**
2. Khách quét mã bằng điện thoại của mình → mở trang `/priority/magic/{token}`:
   - **Tự động đăng nhập — không cần OTP, không cần đặt mật khẩu** (tài khoản được tạo ngầm khi staff tạo link; token magic xác thực thay)
   - Màn hình hiển thị rõ **notice đồng ý chia sẻ dữ liệu** theo gói — khách xác nhận 1 chạm (auto opt-in consent bắt buộc)
   - Chuyển thẳng tới **thanh toán Tingee** cho gói VIP đã chọn
3. Thanh toán xong → khách được đưa về **deep link check-in** — check-in luôn tại chỗ, quầy nhận alert ngay → VIP active trọn vẹn trong 1 lần quét

**Bảo mật của magic link:**
- Token **dùng 1 lần duy nhất** (single-use) + có thời hạn — quét xong không dùng lại được
- Lưu trong hệ thống dưới dạng hash SHA-256 — rò rỉ DB cũng không lộ token dùng được
- Sau lần đầu này, khách login các phiên sau bằng OTP/Google như bình thường — tài khoản là tài khoản thật, không phải tài khoản tạm

### 2.5. Priority Hub `/priority`

"Home" của khách VIP — truy cập qua menu **"Ưu tiên"** trong KhachLink (hiện khi đủ điều kiện):

| Thành phần | Mô tả |
|---|---|
| **Thẻ thành viên số** | Display Name, rank hiện tại tại tenant, QR check-in cá nhân (TTL **120 giây**, không lưu lâu dài — hết hạn thì sinh mã mới) |
| **Nút concierge 1-chạm** | Chat/audio/video tới nhân viên đúng ca — không tự chọn staff, hệ thống route tự động |
| **Phiên hiện diện** | Đang ở tenant nào, trạng thái phiên |
| **Benefits** | Đang hưởng ưu đãi gì theo rank |
| **Lối tắt privacy** | Vào thẳng privacy dashboard |

**Hạng VIP (rank)** là per-tenant, tính từ loyalty points của tenant đó — **tuyệt đối không hiển thị điểm tổng xuyên tenant**. Hạng cập nhật theo thời gian thực qua event `VIPRankChanged` + push notification khi thăng hạng.

### 2.6. Concierge — chat/voice/video

- Nhấn nút concierge trong Hub → hệ thống cấp **call grant** server-side (TTL ngắn, target staff cố định theo routing)
- **Camera/mic KHÔNG tự bật** — chỉ acquire sau khi bạn bấm nút (theo AC-08)
- **Không ghi âm** — cuộc gọi không được lưu trữ
- Nếu staff không đúng ca/đúng quyền → hệ thống không ring; thông báo fallback

### 2.7. Privacy Dashboard — quyền kiểm soát dữ liệu

Trong `/profile`, mục **Quyền riêng tư** (Priority Privacy Section):

| Chức năng | Mô tả |
|---|---|
| **Export dữ liệu** | Tải JSON machine-readable gồm profile + trạng thái consents (PDPD portability). Miễn phí |
| **Xem/thu hồi consents** | Danh sách mục đích đã đồng ý — thu hồi bất kỳ cái nào không bắt buộc |
| **Sharing grants** | Xem đang chia sẻ gì với tenant nào |
| **Hide from tenants** | Ẩn hồ sơ khỏi tenant cụ thể |
| **Access history** | Ai đã truy cập hồ sơ, khi nào, qua endpoint nào — audit hiển thị cho chính khách |
| **Privacy requests** | Gửi yêu cầu mới (Access/Erasure/Restriction) tự phục vụ ngay trong dashboard + xem trạng thái các yêu cầu đã gửi kèm SLA badge OnTrack/DueSoon/Overdue |

**Erasure (xóa dữ liệu):** yêu cầu xóa sẽ được phân loại — hồ sơ tài chính/kế toán/hóa đơn **không hard-delete** (nghĩa vụ pháp lý) mà chuyển sang restricted processing.

### 2.8. Credentials (thông tin xác thực di động) — Phase 5

Trang `/priority/credentials` trong KhachLink:

1. **Issuer cấp credential** (ví dụ: HTX xác nhận bạn là thành viên active) — hệ thống kiểm tra bạn có đủ 2 giấy tờ vault Verified trước
2. Bạn xem danh sách credentials hiện có + trạng thái (Active/Suspended/Revoked/Expired)
3. **Tạo presentation code `VPC-...`** khi cần chứng minh cho partner khác:
   - Mã 10 phút hiệu lực, **dùng 1 lần duy nhất**
   - Đưa mã cho staff partner — họ nhập/scan để verify
   - Staff thấy: credential valid + loại + issuer — **KHÔNG thấy giấy tờ vault, KHÔNG thấy PII ngoài consent**

### 2.9. Phụ thu dịch vụ ưu tiên tại checkout

Khi order tại tenant có bật phụ thu VIP:
- Server tự nhận diện phiên VIP đang mở của bạn và áp phí vào order (`PriorityServiceFee`) — **không cần làm gì thêm**, kể cả khi bạn tự order trên app hay nhân viên lên order hộ
- Dòng **"Phí dịch vụ ưu tiên"** hiển thị riêng trên màn theo dõi order (OrderTracking) — tách bạch khỏi tiền món
- Đây là phí của **chính shop** (không phải Vạn An) — đi cùng hóa đơn order
- Mức phí do chủ shop tự thiết lập — mỗi shop khác nhau

### 2.10. Membership Priority (Premium)

Trong Priority Hub, thẻ membership hiển thị level **Miễn phí/Premium**, thời hạn, và tuỳ chọn gia hạn/hủy (hủy = hiệu lực cuối kỳ). Thanh toán qua Tingee/VietQR, có grace period và nhắc trước kỳ gia hạn.

**Các gói hiện có** (xem realtime tại API membership/plans): vé VIP tuần (pilot), VIP theo tháng (auto-renew), VIP theo năm (auto-renew + giảm giá).

Luồng mua: khách mới thường đi qua **magic QR onboarding** (§2.4) — subscribe ngay trong lần quét đầu tiên. Khách đã có tài khoản mua/gia hạn trực tiếp trong Priority Hub. **Các tính năng privacy KHÔNG BAO GIỜ phụ thuộc membership** (SRS §11.3) — quyền riêng tư là của mọi khách, không phải đặc quyền trả phí.

---

## 3. Nhân viên — ShopERP

### 3.1. Priority Inbox `/priority/inbox`

Trang chính cho nhân viên phục vụ — cần 3 điều kiện: **đúng ca (Shift)** + **được owner gắn cờ nhân viên VIP** (xem §4.5) + tenant bật Priority:

| Tính năng | Mô tả |
|---|---|
| **Danh sách phiên đang mở** | Khách VIP check-in, sắp xếp theo ưu tiên |
| **Thông báo real-time** | SignalR/push trong ≤3 giây sau check-in |
| **Theo dõi order của khách (PR-C)** | Mỗi phiên hiển thị các order liên kết: trạng thái realtime (Chờ xác nhận/Đang pha chế/Sẵn sàng/Đang giao/Hoàn tất) + tổng tiền — biết khách được phục vụ tới đâu không cần hỏi bếp |
| **Nút "Tạo order" trên phiên (PR-C)** | Bấm là mở POS order với khách của phiên đã gắn sẵn — lên order hộ khách trong vài giây |
| **Customer mini-profile** | **CHỈ hiển thị phần khách consent chia sẻ** — enforcement server-side, không bypass được (kể cả CustomerId cũng không lộ) |
| **Guidance cards** | Gợi ý phục vụ dựa trên preference labels (vd "khách thích yên tĩnh", "dị ứng hải sản") — **rule-based trước**, AI assist có label rõ ràng nếu tenant bật |

**Phân luồng cứng (PR-D):** nhân viên **chưa được cờ VIP sẽ không thấy inbox này** — không nhận alert, không được gán khách VIP. Chủ shop quản lý danh sách nhân viên VIP tại `/admin/users` (xem §4.5). Owner luôn xem được inbox để giám sát.

**Hành động trên phiên:**
- **Tiếp nhận** — nhận phục vụ khách (self-assign)
- **Assign** — owner/manager chuyển cho nhân viên VIP cụ thể
- **Tạo order** — lên order hộ qua POS, order tự liên kết phiên và áp phụ thu VIP đúng cấu hình shop
- **Mark Served** — hoàn thành, phiên đóng (`EndReason=StaffCompleted`)

**Quét mã QR check-in cá nhân:** tại màn hình **quầy (Counter/CustomerContextPage)**, staff scan mã `vanan-priority-pass:v1:...` trên Priority Hub của khách → xác nhận phiên hiện diện + mở context phục vụ.

### 3.2. Lên order hộ khách VIP (PR-C)

Luồng tiêu biểu khi khách check-in:

1. Khách quét QR tại bàn → inbox alert trong ≤3 giây
2. Nhân viên VIP bấm **"Tạo order"** ngay trên thẻ phiên → POS mở sẵn với đúng khách (badge VIP hiển thị)
3. Chọn món → xác nhận — order chạy bếp ngay, **không cần khách approve qua app** (khách quen thì nhân viên biết sẵn khách muốn gì)
4. Order **tự động liên kết phiên hiện diện** — server tự resolve, nhân viên không cần chọn thủ công:
   - Phụ thu VIP áp đúng cấu hình shop
   - Inbox hiển thị trạng thái order realtime
   - Khách thấy order của mình trên app (OrderTracking) kèm dòng phí dịch vụ ưu tiên
5. Thanh toán: khách trả trên app hoặc tiền mặt/thẻ tại quầy như POS thường

### 3.3. Tạo magic QR cho khách lần đầu (PR-B)

Tại panel Priority onboarding trên màn quầy:

1. Chọn gói VIP khách muốn mua → hệ thống sinh **magic QR** (hiển thị/in cho khách quét)
2. Khách tự quét bằng điện thoại của mình — toàn bộ phần còn lại (đăng nhập, đồng ý chia sẻ, thanh toán, check-in) khách tự hoàn tất, nhân viên không cần thao tác thêm
3. Sau khi khách thanh toán xong và check-in — phiên xuất hiện trong inbox như khách VIP bình thường

**Lưu ý vận hành:** magic link single-use + có hạn — nếu khách không quét kịp, tạo link mới (link cũ tự vô hiệu). Không cần khách có tài khoản từ trước; không cần nhập hộ số điện thoại.

### 3.4. Xác minh credential của partner `/partner/credentials/verify`

Truy cập qua link trong sitemap (hiện khi tenant bật Priority).

Khi khách đến từ partner khác (vd: member HTX A đến shop của HTX B):
1. Khách đưa mã `VPC-...` (xem §2.8)
2. Nhân viên nhập mã vào trang verify
3. Kết quả hiển thị:
   - ✅ Valid — loại credential (vd `HtxMemberActive`), issuer nào cấp
   - ❌ Invalid — sai mã / hết hạn / **đã dùng rồi** (single-use — mã dùng 1 lần rồi thì invalid ngay)
4. **Không bao giờ thấy PII** — chỉ thấy trạng thái hợp lệ + loại credential

### 3.5. Nguyên tắc nhân viên cần nhớ

- Notification chỉ gửi khi **đúng ca** — ngoài giờ trực không nhận alert (AC-07)
- Mọi thông tin khách đều đã qua sharing-grant enforcement — nếu không thấy số điện thoại thì là khách không cho phép, không phải lỗi hệ thống
- Guidance AI (nếu có) chỉ là gợi ý — rule-based constraint (vd dị ứng) là bắt buộc tuân thủ
- Cuộc gọi concierge: không ghi âm, không chụp màn hình — tôn trọng privacy của khách

---

## 4. Chủ shop (Owner) — ShopERP

### 4.1. Bật Priority cho shop

`/settings/shop-features` → toggle **Priority_Enabled**:
- Khi OFF: flow khách hoàn toàn như bình thường — Priority không xuất hiện đâu cả
- Khi ON: khách có thể opt-in và check-in priority tại shop

### 4.2. Cấu hình Priority `/settings/priority`

| Cấu hình | Mô tả |
|---|---|
| **Chế độ thu phí** (`ServiceFeeMode`) | `None` / `% theo đơn` (≤10%) / `Cố định/lượt` (≤1.000.000đ) + ô "xem thử trên đơn" |
| **Versioning** | Config **versioned append-only** — mức phí mới chỉ áp dụng từ thời điểm hiệu lực, KHÔNG retroactive. "Lịch sử version" liệt kê các version + lý do |
| **Xác nhận kế toán trưởng** | Blocking gate — phí chỉ thu trên đơn mới sau khi có xác nhận; thu hồi xác nhận ngừng thu ngay (đơn cũ giữ snapshot) |
| **AI assist** | Toggle gợi ý bằng AI trong Priority Inbox (chỉ chạy sau click nhân viên, không gửi PII định danh) |
| **Phí check-in VIP (credit)** | Phí mỗi lượt check-in trừ ví credit của khách + % giảm cho member năm (10–15%); để 0đ nếu miễn phí |

### 4.3. Kế toán phụ thu — quy trình bắt buộc trước khi thu thật

Theo D-FEE (TT 219/2013/TT-BTC Điều 7):
1. Phụ thu tính thuế **theo hàng hóa/dịch vụ chính**, xuất **trên cùng hóa đơn**, dòng riêng
2. HKD (TT 152/2025): cộng vào doanh thu dịch vụ trong kỳ
3. DN (TT 200): `Nợ 111/112/131 — Có 5113 — Có 3331`
4. **Blocking gate:** trước khi bật thu thật, **kế toán trưởng tenant phải xác nhận checklist** trong hệ thống — đây là control bắt buộc, không bypass được
5. Khi refund order → phụ thu reversal tự động, không UPDATE/DELETE bút toán gốc (append-only)

### 4.4. Phí nền tảng Priority (tenant SaaS metering)

Phí tenant trả cho Vạn An khi dùng module Priority — billing qua vanan-metering:
- Gói `priority.starter/business/premium` — scoped rate-cards per-tenant, xem tại `/admin/metering-packages` (sysadmin quản lý)
- Usage được meter tự động (`priority.checkin`, `priority.membership`); thanh toán qua ví metering/Tingee hiện có
- **G9 fail-open:** metering lỗi KHÔNG BAO GIỜ chặn priority check-in của khách — hoạt động của shop không bị ảnh hưởng khi hệ thống billing có sự cố

*(Lưu ý phân biệt: đây là phí B2B tenant→Vạn An, tách bạch hoàn toàn khỏi phụ thu khách→shop ở §4.2/§4.3, và khác với membership Premium mà **khách hàng** trả — xem §2.10.)*

### 4.5. Quản lý nhân viên VIP — phân luồng cứng (PR-D)

Tại `/admin/users`, mỗi nhân viên có nút toggle **VIP**:

- **Bật cờ VIP** → nhân viên đủ điều kiện phục vụ khách VIP: nhận alert check-in, thấy Priority Inbox, được assign phiên
- **Chưa bật** → nhân viên đó hoàn toàn tách khỏi luồng VIP: không alert, không inbox, không thể được gán — kể cả khi đang trong ca
- **Owner luôn xem được inbox** để giám sát, không cần cờ

**⚠️ Bước bắt buộc khi bắt đầu dùng Priority:** phải flag **ít nhất 1 nhân viên VIP** — nếu không, khách check-in vào mà không ai nhận được alert (đúng thiết kế phân luồng, không phải lỗi).

**Khuyến nghị pilot:** chọn 1-2 nhân viên đầu ca có kinh nghiệm chăm khách quen làm nhân viên VIP; mở rộng dần khi quen vận hành.
### 4.6. Gói VIP riêng của quán — `/settings/vip-silo` (VIP Silo)

Chủ quán bán gói VIP **mang brand chính quán**, credit chỉ dùng tại quán — phù hợp mô hình "khách quen trả trước":

| Khu vực | Nội dung |
|---|---|
| **Bán gói VIP riêng** | Toggle `VipSiloEnabled` + **% quyết toán về quán** (0–100, để trống = mặc định hệ thống) → *Lưu cấu hình*. Config versioned append-only — thay đổi không retroactive |
| **Gói đang bán** | Bảng plans của quán: mã, tên, thời hạn, giá, hết hạn credit, trạng thái + nút **Ẩn** (deactivate — gói ẩn khỏi khách nhưng credit đã bán vẫn burn tiếp) |
| **Tạo gói mới** | Mã gói · tên hiển thị · giá VNĐ · thời hạn (ngày) · chính sách hết hạn credit |
| **Báo cáo nhanh** | Số liệu bán/burn của silo trong kỳ |

**Nguyên tắc:**
- Tiền khách trả **do nền tảng giữ** (D1-A) — settle về quán theo % cấu hình, chu trình quyết toán là phase sau
- Credit silo **khóa ngay lúc mua** vào tenant (`AttributedTenantId`) — khách KHÔNG thể dùng ở shop khác
- Tắt toggle chỉ ẩn gói mới — **không** mất credit khách đã mua
- SystemAdmin chỉ xem read-only trong `/admin/priority-mechanisms` — owner tự quản plans tại đây

### 4.7. Giá bán đã bao gồm VAT — `Price_Includes_Vat`

Toggle tại `/settings/shop-features` (per-tenant, **mặc định BẬT** = giá niêm yết đã gồm VAT — đúng chuẩn bán lẻ B2C):

| Mode | Ý nghĩa | Ví dụ món 25.000đ (VAT 8%) |
|---|---|---|
| **BẬT (gross)** | Giá menu là giá cuối khách trả | Tạm tính 23.148 + VAT 1.852 = **Tổng 25.000** |
| **TẮT (net)** | Giá menu chưa gồm VAT, thuế cộng thêm | Tạm tính 25.000 + VAT 2.000 = **Tổng 27.000** |

- Mọi màn hình luôn hiển thị **3 dòng đồng nhất**: `Tạm tính (net) | VAT | Tổng` — ở giỏ hàng, checkout, theo dõi đơn, POS thanh toán và bill in
- Đổi mode chỉ ảnh hưởng đơn tạo **sau** thay đổi — đơn cũ giữ nguyên số (sổ kế toán append-only)
- Bút toán doanh thu/VAT (511/3331) luôn ghi nhận đúng theo tổng tiền thực thu

---

## 5. Quản trị hệ thống — ShopERP Admin

### 5.1. Feature flags & tenant onboarding

`/admin/tenants` → tenant detail:
- Xem subscription tier, metering usage, trạng thái onboarding
- Flag `Priority_Enabled` **không** nằm ở tenant detail — owner tự bật tại `/settings/shop-features` của tenant; mechanism toggles chi tiết tại `/admin/priority-mechanisms`

`/admin/tenant-registrations`:
- Review đơn đăng ký tenant mới (external onboarding)
- Completion checklist — khi nào tenant/HTX đủ điều kiện go-live
- Approve/Reject với lý do

### 5.2. Partner Networks `/admin/partner-networks` (Phase 5)

Truy cập qua sitemap admin. Quản lý mạng lưới đối tác khu vực:
- Tạo/sửa `PartnerNetwork` (vd: chuỗi HTX miền Tây)
- Gán tenant vào network → trạng thái **PendingApproval** — KHÔNG tự động active
- Trust policy: network trust là **opt-in** — platform baseline luôn được giữ, network trust chỉ bổ sung

### 5.3. Credential Issuers `/admin/credential-issuers`

Quản lý ai được cấp credential trong hệ thống:
- Issuer mới luôn ở trạng thái `PendingReview` — SystemAdmin review thủ công rồi mới `Official/Active`
- **Không bao giờ auto-activate** — kể cả khi HTX onboarding xong (hard stop H-6/H-7)
- HTX được trust cho `HtxMemberActive` — nhưng self-claim của HTX luôn được accept (không cần partner approval)

Admin UI đã đầy đủ: list + activate/suspend/revoke qua `/admin/credential-issuers`.

### 5.4. Privacy rights fulfillment `/admin/privacy-requests`

- Xử lý PrivacyRequest: `Submitted → UnderReview → Completed/Cancelled`
- SLA 72h — theo dõi OnTrack/DueSoon/Overdue
- Erasure: classify legal hold trước khi thực thi — financial/accounting/audit records chuyển restricted, không xóa
- `PrivacyRetentionWorker` chạy nền theo lịch — default OFF, có dry-run trước khi bật thật

Admin UI đã đầy đủ tại `/admin/privacy-requests` — workflow 72h SLA đã RV-verified từ PR1C.

### 5.5. Metering & commercialization

`/admin/metering/packages` + `/admin/metering/rate-cards`:
- Seed/quản lý scoped rate-cards `priority.starter/business/premium` + `priority.platform`
- Review wallet tenant, top-up, usage history
- `priority.platform` fee = doanh thu B2B của Vạn An — tách bạch hoàn toàn khỏi phụ thu khách→shop

### 5.6. Audit & compliance

`/admin/audit-trail` + `DataAccessAudit` API:
- Mọi access vào customer profile đều ghi audit append-only: ai, khi nào, endpoint nào, kết quả gì
- Staff verify credential cũng ghi audit bắt buộc
- Tenant isolation tests + consent revocation tests = release gate trước mọi feature đọc cross-tenant data

---

## 6. Câu hỏi thường gặp

### Khách hàng hỏi

**Tôi chưa có tài khoản, nhân viên đưa QR mời thì làm gì?**
Quét bằng camera điện thoại — trang mở ra tự đăng nhập cho bạn (không cần OTP/mật khẩu), bạn chỉ cần xác nhận đồng ý chia sẻ dữ liệu và thanh toán gói VIP. Xong là check-in được ngay. Link chỉ dùng được 1 lần — đưa ai khác cũng vô ích. Lần sau bạn login bằng OTP/Google như thường.

**Tôi có bắt buộc phải bật Priority không?**
Không. Priority là opt-in hoàn toàn. Không bật thì dùng app bình thường.

**Tắt Priority Mode có mất điểm không?**
Không. Mode chỉ điều khiển trạng thái phiên hiện tại. Điểm loyalty và rank vẫn giữ nguyên.

**Làm sao tôi xóa dữ liệu cá nhân?**
Gửi yêu cầu xóa (erasure) tự phục vụ ngay trong Privacy Dashboard — yêu cầu được xử lý trong SLA 72h, theo dõi trạng thái realtime tại đó. Lưu ý: hồ sơ tài chính/hóa đơn theo luật không thể xóa cứng mà chuyển sang chế độ xử lý hạn chế.

**Tôi thu hồi consent thì dữ liệu cũ có xóa không?**
Consent ledger append-only — lịch sử vẫn giữ trong audit (cho mục đích chứng minh compliance), nhưng quyền truy cập bị thu hồi ngay. Dữ liệu cá nhân theo yêu cầu xóa sẽ qua erasure workflow riêng.

**Mã VPC- tôi đưa cho staff mà bị mất thì sao?**
Mã chỉ sống 10 phút + dùng 1 lần. Đưa nhầm người cũng không sao — hết hạn tự hủy. Không chứa thông tin gì ngoài việc xác nhận credential valid.

### Nhân viên hỏi

**Tại sao tôi không thấy số điện thoại của khách?**
Khách không consent chia sẻ phone. Đây là thiết kế, không phải lỗi. Bạn có thể dùng concierge chat trong hệ thống.

**Notification không đến?**
Kiểm tra: (1) đang trong ca trực không, (2) **đã được owner cờ nhân viên VIP tại /admin/users chưa** (từ PR-D — chưa cờ là không nhận gì hết), (3) tenant có bật Priority_Enabled không. Nếu đủ cả 3 mà vẫn không nhận — báo owner kiểm tra notification policy.

**Tôi không được cờ VIP thì có thấy khách VIP không?**
Không — phân luồng cứng: không alert, không inbox, không được assign. Nếu cần phục vụ khách VIP, nhờ owner bật cờ VIP cho bạn.

### Owner hỏi

**Phụ thu có cần xuất hóa đơn riêng không?**
Không — xuất trên cùng hóa đơn với order, dòng riêng. Thuế suất theo hàng chính (TT 219 Điều 7).

**Đổi mức phí thì order cũ có bị ảnh hưởng không?**
Không — config versioned, retroactive bị cấm. Order cũ tính theo version tại thời điểm order.

**Metering down thì khách có bị chặn không?**
Không — fail-open theo design G9. Priority check-in không bao giờ bị chặn vì metering lỗi.

### Sysadmin hỏi

**Issuer HTX mới onboarding xong có tự active không?**
Không — luôn `PendingReview`, phải SystemAdmin review thủ công. Đây là hard stop không bypass được.

**Xóa dữ liệu khách khi có yêu cầu erasure?**
Classify trước: financial/accounting/invoice/audit evidence = legal hold → restricted processing, không hard-delete. Phần còn lại xóa theo workflow.

---

*Tài liệu này đồng bộ với codebase tại thời điểm viết (2026-12-25 — sau PR-A/B/C/D spine vận hành VIP). Khi có thay đổi behavior, cập nhật theo PR tương ứng.*
