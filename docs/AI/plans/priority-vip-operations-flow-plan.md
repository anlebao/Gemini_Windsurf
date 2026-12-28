# VIP Operations Flow — Luồng vận hành khách VIP end-to-end

**Created:** 2026-12-24 · **Status:** APPROVED 2026-12-24 · **Supersedes:** các nâng cao còn lại của `priority-onboarding-checkin-plan.md` (M2/M4/S1/S2 defer)

## 1. Bối cảnh — vì sao plan này tồn tại

Manual test trên demo cho thấy luồng vận hành cơ bản **gãy ngay bước đầu**: khách VIP bước vào quán,
quầy đón không hề biết; cách duy nhất check-in được là nhân viên quét QR của khách. Nguyên nhân gốc:

- **R1**: geofence 1-tap yêu cầu khách mở app → login → vào store page → thấy banner → tap = 5 thao tác.
  PWA không thể đọc GPS nền — zero-touch tuyệt đối bất khả thi trên nền web thuần.
- **R2**: ngay cả khi check-in thành công, quầy không nhận được tín hiệu realtime nổi bật nào.
- **R3**: QR onboarding hiện tại chỉ là payment link trần — khách chưa cài app/chưa login thì sau
  khi trả tiền vẫn lạc lõng, không vào được hệ thống.
- **R4**: Order và session hoàn toàn tách rời — không link, không phụ thu theo session, inbox không
  thấy order của khách VIP.
- **R5**: chưa define nhân viên phục vụ VIP — không gán ai chăm sóc khách được.

**Luồng mục tiêu (theo owner):** check-in → lên order → chăm sóc theo dõi suốt quá trình ở quán →
tương tác chat/voice/video → thanh toán + phụ thu VIP → checkout → tích điểm/lưu preferences →
đánh giá nhân viên phục vụ.

## 2. Quyết định phạm vi (chốt với owner 2026-12-24)

| Quyết định | Chốt |
|---|---|
| Phạm vi đợt này | PR-A + PR-B + PR-C + PR-D |
| Presence model pilot | **"quét QR tại bàn/quầy + 1 chạm"** — chấp nhận không zero-touch tuyệt đối |
| VIP entry point | **Cách 1** — subdomain riêng trỏ cùng KhachLink, deep link thẳng priority hub |
| Order creation | **Cả hai** — staff POS tạo hộ + khách tự order, cả hai đều link session |
| Defer | E (preferences/notes timeline) · F (rating nhân viên) · M2 e-invoice · M4/S1/S2 |

## 3. PR-A — Presence + VIP entry point

### A1. VIP entry point `priority-demo.timlathay.com` (cách 1)
- DNS record + edge-nginx map → cùng KhachLink service (không app mới)
- KhachLink router đọc host: host priority-* → mặc định vào `/priority` hub thay vì home catalog
- PWA manifest/serve theo host nếu khả thi (nice-to-have, không block)
- Prod parity: `priority.timlathay.com` ghi vào runbook, pilot trên demo trước

### A2. QR tại bàn/quầy → deep link check-in 1 chạm
- Mã QR tĩnh in sẵn tại bàn encode URL `https://priority-demo.timlathay.com/checkin?tenant={id}&spot={bàn}`
- **NFC tag tại bàn — cùng deep link**: system-level tag reading (iPhone XS+/Android tự đọc, không cần app)
  → tag NTAG213 ~3-8kđ ghi bằng smartphone (NFC Tools app), on-metal tag nếu mặt kim loại,
  để mở trong pilot (lock vĩnh viễn sau khi chốt). QR + NFC cùng một URL — implement một lần.
- Khách quét → mở app (đã login) → trang check-in xác nhận 1 chạm duy nhất → session method Geofence
  source `qr-spot`; chưa login → flow login rồi quay lại đúng trang đó (returnUrl)
- Server gate giữ nguyên toàn bộ (consent/opt-in/mechanism) — QR chỉ là entry UX

### A3. Inbox realtime alert tại quầy
- Khi có session check-in mới: màn hình inbox (đang mở) hiện thông báo nổi + âm thanh nhẹ
  (SignalR hub hiện có của nền tảng, hoặc poll 10s nếu hub chưa sẵn cho surface này — quyết khi implement)
- Badge persistent cho session chưa acknowledged — không cho "chìm" khách

### Tests A
- bUnit: host priority-* → redirect priority hub; QR landing render; deep link returnUrl sau login
- Integration: check-in qua qr-spot source được ghi đúng; inbox alert event phát ra khi session mở
- RV demo: quét QR thật bằng điện thoại → 1 chạm → quầy thấy alert

## 4. PR-B — Magic QR onboarding tại quầy

> **Thiết kế chốt khi implement (2026-12-24):**
> - **Uniform consume-time subscribe**: QR KHÔNG encode payment link nữa. QR encode magic URL
>   `{MagicBaseUrl}/priority/magic/{tenantId}/{token}` — tenantId nhúng path để consume routing
>   đúng ShopERP instance multi-VPS. Subscribe xảy ra khi khách consume (client tự gọi
>   subscribe-plan bằng customer token vừa nhận) — correctness bằng token binding, không còn
>   race PG-sync, không cần lưu checkoutUrl.
> - **Bootstrap token**: `PriorityBootstrapToken` SQLite-only (theo precedent VipStaffAssignment)
>   — SHA256 hash persist, raw token trả 1 lần lúc mint, TTL 30', single-use enforce DB.
> - **Auto-provision**: customer chưa có tài khoản → tạo mới trong SQLite (KHÔNG mark Verified
>   vì chưa qua OTP — upgrade đúng flow khi OTP sau này) + CustomerCreated outbox sync PG.
> - **Loop closure**: returnUrl sau thanh toán Tingee = `/priority/checkin/{tenantId}` —
>   khách trả xong tự check-in → quầy alert realtime trong inbox (thay thế M3 polling —
>   polling theo subscriptionId không còn khả thi vì subscription chưa tồn tại lúc gen QR).
> - Config: `PriorityOnboarding:MagicBaseUrl` (demo = https://priority-demo.timlathay.com).
> - Scope note: grant flow (tặng VIP) chưa auto-provision — khách mới muốn tặng vẫn cần
>   có tài khoản trước; defer.


### Tests B
- Unit: token mint/validate/one-time/TTL
- Integration: full chain quét → auto-login → pay → active → inbox thấy
- bUnit: welcome page các trạng thái (token hợp lệ/hết hạn/đã dùng)
- RV demo: end-to-end bằng điện thoại thật

## 5. PR-C — Order ↔ session link

### C1. Link model
- Order thêm `PrioritySessionId` (nullable, additive) — migration cả PG lẫn SQLite
- Khách tự order trên KhachLink khi đang có session mở tại tenant đó → checkout tự gắn session
- Staff POS tạo order hộ: chọn khách từ inbox session đang mở → order gắn session

### C2. Inbox hiển thị order theo session
- Mỗi inbox item hiển thị orders của session: trạng thái (đang pha chế/phục vụ/xong), tổng tiền
- Nguồn dữ liệu: query theo PrioritySessionId — không cần pipeline sync mới

### C3. Phụ thu VIP áp đúng session
- Verify PR2D service fee áp cho order gắn session; fix nếu lệch (RV positive-data)

### Tests C
- Integration: khách order khi có session → order gắn đúng; không có session → null
- POS tạo hộ → link đúng; inbox projection có order status
- Regression checkout/orders hiện có không đổi

## 6. PR-D — Staff assignment + danh sách nhân viên VIP

### D1. Define nhân viên VIP
- Flag per staff user trong ShopERP tenant scope: `VipServiceStaff` (additive, settings hoặc
  cột mới — quyết khi implement theo precedent tenant staff management hiện có)
- Owner quản lý danh sách trong Settings — tick chọn nhân viên nào phục vụ VIP

### D2. Assign vào session
- Schema đã sẵn: `AssignedToStaffUserId`/`AssignedAt` (PR2B đặt trước) — thêm action assign/unassign
- Inbox: owner/staff gán session cho nhân viên VIP cụ thể; hiển thị ai đang phục vụ khách nào
- Nhân viên được gán nhận alert (in-app) "bạn phục vụ khách VIP bàn X"

### Tests D
- Unit: assign/unassign lifecycle, chỉ VipServiceStaff được gán, audit staff thực hiện
- bUnit: inbox assign flow
- Integration: assignment persist + hiển thị đúng

## 7. Thứ tự thực hiện đề xuất

| Tuần tự | PR | Lý do |
|---|---|---|
| 1 | **PR-A** | Gỡ blocker hiện tại ngay — quầy biết khách đến |
| 2 | **PR-C** | Xương sống dữ liệu — không có link thì D/chăm sóc rời rạc |
| 3 | **PR-D** | Phân luồng nhân viên chăm sóc |
| 4 | **PR-B** | Onboarding first-time — quan trọng nhưng khách quen nhiều hơn trong pilot |

(Mỗi PR: TDD tests → implement → regression → RV demo positive-data trước khi sang PR tiếp.)

## 8. Không làm trong plan này (defer rõ ràng)

- Zero-touch auto-geofence (cần native app — đánh giá lại sau pilot)
- Preferences/notes timeline (PR-E) · rating nhân viên (PR-F)
- M2 e-invoice consumer · M4 QR invite trong reject · S1/S2 nâng cao
- Video call (voice đã có nền, video đánh giá sau)

## Progress log

- 2026-12-24: **PR-A code done + pushed `1af37cd2`** — returnUrl login (PostLoginRedirect.Sanitize + 4 navigate sites + OAuth localStorage bridge), nginx/cloudflared config cho priority-demo host, 11/11 tests PASS. A3 verify-only: chain realtime inbox đã đủ từ PR2B. **Còn deploy-side**: cần SSH host để git pull config + `cloudflared tunnel route dns` — SSH key đang bị reject, chờ user.
- 2026-12-24 (2): **PR-A DEPLOYED end-to-end** — `priority-demo.timlathay.com` LIVE (DNS route qua cloudflared automation từ máy dev, tunnel ingress + nginx redirect https verified). SSH non-issue: user đúng là `vanan` không phải `ubuntu`. PR-C bắt đầu: server-authoritative session resolution (gap #1) — `PriorityOrderSessionResolver` + wire PublicOrdersController, 13/13 tests PASS.
- 2026-12-24 (3): PR-C gap#2+#3 implementation — POS `/pos?prioritySession={id}` resolve customer server-side từ session (privacy: inbox không expose customerId) + badge VIP + nút 'Tạo order' trong inbox + order status realtime per session card + `Order.LinkPrioritySession` domain method (link độc lập fee — trước chỉ persist khi fee áp). User approved defaults: inbox→tạo order, không cần customer approve, payment cả hai kênh.
- 2026-12-24 (4): PR-D implementation — `VipStaffAssignment` entity (SQLite-only edge-owned như VenueSlot) + eligibility phân luồng CỨNG (option a user chọn: không assignment → không eligible, không grace) + owner toggle trong UserManagement + inbox deny-state cho non-VIP staff (owner luôn thấy). Phát hiện inbox assign UI + eligibility shift/role đã có sẵn từ PR2B — PR-D chỉ thêm lớp VIP flag. Migration SQLite `AddVipStaffAssignment`.
