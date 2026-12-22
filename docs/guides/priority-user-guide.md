# Hướng dẫn sử dụng — Vạn An Priority

> **Đối tượng:** Khách hàng (Customer) · Nhân viên (Staff) · Chủ shop (Owner) · Quản trị hệ thống (System Admin)
> **Phạm vi:** Toàn bộ module Priority Phase 0–Phase 5 — Consent/Privacy → Priority Experience → Commercialization → Concierge → Cross-Tenant Expansion
> **Nguồn:** SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` + codebase thực tế. Cập nhật 2026-12-21 (PR5B pending merge).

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

### Vanity entry

Domain `priority.khachvip.online` = **cùng một KhachLink PWA**, mở thẳng vào Priority Hub với premium theme mặc định bật. Khách chưa đủ điều kiện truy cập sẽ thấy trang giới thiệu + lối gia nhập.

---

## 2. Khách hàng — KhachLink PWA

### 2.1. Bật Priority (opt-in)

1. Mở KhachLink → **Hồ sơ** (`/profile`)
2. Mục **Vạn An Priority** → xem màn giới thiệu
3. Chọn opt-in — hệ thống yêu cầu đồng ý cho các mục đích bắt buộc:
   - `Presence` — xác định khách đang ở tenant
   - `ProfileSharing` — cho phép tenant xem hồ sơ tối thiểu
   - `Personalization` — cá nhân hoá trải nghiệm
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

Có 3 cách:
1. **Quét QR tại cửa/quầy** — camera trong KhachLink, flow hiện có
2. **Self check-in geofence** — vào bán kính tenant, app tự gợi ý
3. **Booking check-in** — đến đúng giờ đặt trước

Sau check-in thành công:
- Phiên `PriorityVisitSession` mở ra, thời hạn ~4 giờ
- Nhân viên đúng ca, đúng quyền nhận push/SignalR **trong vòng 3 giây** với thông tin tối thiểu theo sharing grant khách đã cho phép
- Nhân viên **không thấy CustomerId** — chỉ thấy Display Name, tier badge, preferences đã chia sẻ

### 2.4. Priority Hub `/priority`

"Home" của khách VIP — truy cập trực tiếp hoặc qua `priority.khachvip.online`:

| Thành phần | Mô tả |
|---|---|
| **Thẻ thành viên số** | Display Name, rank hiện tại tại tenant, QR check-in cá nhân (TTL 10 phút, không lưu lâu dài) |
| **Nút concierge 1-chạm** | Chat/voice/video tới nhân viên đúng ca — không tự chọn staff, hệ thống route tự động |
| **Phiên hiện diện** | Đang ở tenant nào, trạng thái phiên |
| **Benefits** | Đang hưởng ưu đãi gì theo rank |
| **Lối tắt privacy** | Vào thẳng privacy dashboard |

**Hạng VIP (rank)** là per-tenant, tính từ loyalty points của tenant đó — **tuyệt đối không hiển thị điểm tổng xuyên tenant**. Hạng cập nhật theo thời gian thực qua event `VIPRankChanged` + push notification khi thăng hạng.

### 2.5. Concierge — chat/voice/video

- Nhấn nút concierge trong Hub → hệ thống cấp **call grant** server-side (TTL ngắn, target staff cố định theo routing)
- **Camera/mic KHÔNG tự bật** — chỉ acquire sau khi bạn bấm nút (theo AC-08)
- **Không ghi âm** — cuộc gọi không được lưu trữ
- Nếu staff không đúng ca/đúng quyền → hệ thống không ring; thông báo fallback

### 2.6. Privacy Dashboard — quyền kiểm soát dữ liệu

Trong `/profile`, mục **Quyền riêng tư** (Priority Privacy Section):

| Chức năng | Mô tả |
|---|---|
| **Export dữ liệu** | Tải JSON machine-readable gồm profile + trạng thái consents (PDPD portability). Miễn phí |
| **Xem/thu hồi consents** | Danh sách mục đích đã đồng ý — thu hồi bất kỳ cái nào không bắt buộc |
| **Sharing grants** | Xem đang chia sẻ gì với tenant nào |
| **Hide from tenants** | Ẩn hồ sơ khỏi tenant cụ thể |
| **Access history** | Ai đã truy cập hồ sơ, khi nào, qua endpoint nào — audit hiển thị cho chính khách |
| **Privacy requests** | Gửi yêu cầu Access/Export/Erasure/Restriction — SLA 72h, theo dõi trạng thái OnTrack/DueSoon/Overdue |

**Erasure (xóa dữ liệu):** yêu cầu xóa sẽ được phân loại — hồ sơ tài chính/kế toán/hóa đơn **không hard-delete** (nghĩa vụ pháp lý) mà chuyển sang restricted processing.

### 2.7. Credentials (thông tin xác thực di động) — Phase 5

Trang `/priority/credentials` trong KhachLink:

1. **Issuer cấp credential** (ví dụ: HTX xác nhận bạn là thành viên active) — hệ thống kiểm tra bạn có đủ 2 giấy tờ vault Verified trước
2. Bạn xem danh sách credentials hiện có + trạng thái (Active/Suspended/Revoked/Expired)
3. **Tạo presentation code `VPC-...`** khi cần chứng minh cho partner khác:
   - Mã 10 phút hiệu lực, **dùng 1 lần duy nhất**
   - Đưa mã cho staff partner — họ nhập/scan để verify
   - Staff thấy: credential valid + loại + issuer — **KHÔNG thấy giấy tờ vault, KHÔNG thấy PII ngoài consent**

### 2.8. Phụ thu dịch vụ ưu tiên tại checkout

Khi order tại tenant có bật phụ thu VIP:
- Trước xác nhận, checkout hiển thị dòng riêng **"Phụ thu dịch vụ ưu tiên"** với số tiền cụ thể
- Đây là phí của **chính shop** (không phải Vạn An) — đi cùng hóa đơn order
- Mức phí do chủ shop tự thiết lập — mỗi shop khác nhau

---

## 3. Nhân viên — ShopERP

### 3.1. Priority Inbox `/priority/inbox`

Trang chính cho nhân viên phục vụ — cần quyền + đúng ca (Shift):

| Tính năng | Mô tả |
|---|---|
| **Danh sách phiên đang mở** | Khách VIP check-in, sắp xếp theo ưu tiên |
| **Thông báo real-time** | SignalR/push trong ≤3 giây sau check-in |
| **Customer mini-profile** | **CHỈ hiển thị phần khách consent chia sẻ** — enforcement server-side, không bypass được |
| **Guidance cards** | Gợi ý phục vụ dựa trên preference labels (vd "khách thích yên tĩnh", "dị ứng hải sản") — **rule-based trước**, AI assist có label rõ ràng nếu tenant bật |

**Hành động trên phiên:**
- **Acknowledge** — xác nhận đã thấy khách
- **Accept** — nhận phục vụ
- **Assign** — chuyển cho đồng nghiệp khác
- **Escalate** — chuyển lên quản lý khi cần
- **Mark Served** — hoàn thành, phiên đóng (`EndReason=StaffCompleted`)

**Quét mã QR check-in cá nhân:** staff scan mã `vanan-priority-pass:v1:...` trên Priority Hub của khách → xác nhận phiên hiện diện + mở context phục vụ.

### 3.2. Xác minh credential của partner `/partner/credentials/verify`

Khi khách đến từ partner khác (vd: member HTX A đến shop của HTX B):
1. Khách đưa mã `VPC-...` (xem §2.7)
2. Nhân viên nhập mã vào trang verify
3. Kết quả hiển thị:
   - ✅ Valid — loại credential (vd `HtxMemberActive`), issuer nào cấp
   - ❌ Invalid — sai mã / hết hạn / **đã dùng rồi** (single-use — mã dùng 1 lần rồi thì invalid ngay)
4. **Không bao giờ thấy PII** — chỉ thấy trạng thái hợp lệ + loại credential

### 3.3. Nguyên tắc nhân viên cần nhớ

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
| **Phụ thu dịch vụ** (`ServiceFeeMode`) | `None` / `PercentOfOrder` (%) / `FixedPerVisit` (đ/lượt) / `FixedPerOrder` (đ/order) |
| **Effective from/to** | Config **versioned append-only** — mức phí mới chỉ áp dụng từ ngày hiệu lực, KHÔNG retroactive. Lịch sử giữ nguyên |
| **Notification policy** | Cách staff nhận alert khi khách check-in |
| **Zone config** | Khu vực/cổng check-in nếu shop lớn |

### 4.3. Kế toán phụ thu — quy trình bắt buộc trước khi thu thật

Theo D-FEE (TT 219/2013/TT-BTC Điều 7):
1. Phụ thu tính thuế **theo hàng hóa/dịch vụ chính**, xuất **trên cùng hóa đơn**, dòng riêng
2. HKD (TT 152/2025): cộng vào doanh thu dịch vụ trong kỳ
3. DN (TT 200): `Nợ 111/112/131 — Có 5113 — Có 3331`
4. **Blocking gate:** trước khi bật thu thật, **kế toán trưởng tenant phải xác nhận checklist** trong hệ thống — đây là control bắt buộc, không bypass được
5. Khi refund order → phụ thu reversal tự động, không UPDATE/DELETE bút toán gốc (append-only)

### 4.4. Membership subscription (Priority SaaS cho tenant)

- Gói `priority.starter/business/premium` — billing qua vanan-metering rate-cards scoped per-tenant
- Thanh toán qua Tingee/VietQR — link thanh toán mỗi kỳ gia hạn (không auto-charge)
- Hóa đơn VAT đầy đủ qua pipeline e-invoice Viettel hiện có
- Grace period + downgrade + cancel end-of-period + notification trước renewal
- **G9 fail-open:** metering lỗi KHÔNG BAO GIỜ chặn priority check-in của khách

---

## 5. Quản trị hệ thống — ShopERP Admin

### 5.1. Feature flags & tenant onboarding

`/admin/tenants` → tenant detail:
- Toggle `Priority_Enabled` per-tenant
- Xem subscription tier, metering usage, trạng thái onboarding

`/admin/tenant-registrations`:
- Review đơn đăng ký tenant mới (external onboarding)
- Completion checklist — khi nào tenant/HTX đủ điều kiện go-live
- Approve/Reject với lý do

### 5.2. Partner Networks `/admin/partner-networks` (Phase 5)

Quản lý mạng lưới đối tác khu vực:
- Tạo/sửa `PartnerNetwork` (vd: chuỗi HTX miền Tây)
- Gán tenant vào network → trạng thái **PendingApproval** — KHÔNG tự động active
- Trust policy: network trust là **opt-in** — platform baseline luôn được giữ, network trust chỉ bổ sung

### 5.3. Credential Issuers

Quản lý ai được cấp credential trong hệ thống:
- Issuer mới luôn ở trạng thái `PendingReview` — SystemAdmin review thủ công rồi mới `Official/Active`
- **Không bao giờ auto-activate** — kể cả khi HTX onboarding xong (hard stop H-6/H-7)
- HTX được trust cho `HtxMemberActive` — nhưng self-claim của HTX luôn được accept (không cần partner approval)

### 5.4. Privacy rights fulfillment

`/admin/privacy` (hoặc internal tooling):
- Xử lý PrivacyRequest: `Submitted → UnderReview → Completed/Cancelled`
- SLA 72h — dashboard hiển thị OnTrack/DueSoon/Overdue
- Erasure: classify legal hold trước khi thực thi — financial/accounting/audit records chuyển restricted, không xóa
- `PrivacyRetentionWorker` chạy nền theo lịch — default OFF, có dry-run trước khi bật thật

### 5.5. Metering & commercialization

`/admin/metering-packages` + `/admin/metering-ratecards`:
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

**Tôi có bắt buộc phải bật Priority không?**
Không. Priority là opt-in hoàn toàn. Không bật thì dùng app bình thường.

**Tắt Priority Mode có mất điểm không?**
Không. Mode chỉ điều khiển trạng thái phiên hiện tại. Điểm loyalty và rank vẫn giữ nguyên.

**Tôi thu hồi consent thì dữ liệu cũ có xóa không?**
Consent ledger append-only — lịch sử vẫn giữ trong audit (cho mục đích chứng minh compliance), nhưng quyền truy cập bị thu hồi ngay. Dữ liệu cá nhân theo yêu cầu xóa sẽ qua erasure workflow riêng.

**Mã VPC- tôi đưa cho staff mà bị mất thì sao?**
Mã chỉ sống 10 phút + dùng 1 lần. Đưa nhầm người cũng không sao — hết hạn tự hủy. Không chứa thông tin gì ngoài việc xác nhận credential valid.

### Nhân viên hỏi

**Tại sao tôi không thấy số điện thoại của khách?**
Khách không consent chia sẻ phone. Đây là thiết kế, không phải lỗi. Bạn có thể dùng concierge chat trong hệ thống.

**Notification không đến?**
Kiểm tra: (1) đang trong ca trực không, (2) có quyền priority không, (3) tenant có bật Priority_Enabled không. Nếu đủ cả 3 mà vẫn không nhận — báo owner kiểm tra notification policy.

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

*Tài liệu này đồng bộ với codebase tại thời điểm viết. Khi có thay đổi behavior, cập nhật theo PR tương ứng.*
