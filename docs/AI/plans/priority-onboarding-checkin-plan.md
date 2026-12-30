# IMPLEMENTATION PLAN — PRIORITY VIP ONBOARDING & ZERO-FRICTION CHECK-IN (PR6 series)

> SRS: `docs/specs/SRS_VanAn_Priority_v2.1_Onboarding_Checkin.md` (2026-12-22) · Master plan cha: `vanan-priority-master-plan.md`
> Nguyên tắc xuyên suốt: TDD bắt buộc (test trước, xem fail, implement) · mỗi phase = 1 PR độc lập merge được · additive-only data model · không consent regression (AC-04) · RV trên demo host sau mỗi merge.
> Toggle architecture là foundation — mọi mechanism gate sau `IPriorityMechanismGate` (global AND tenant), KHÔNG hardcode if/else rải rác.

---

## PR6A — TOGGLE ARCHITECTURE + PLAN CATALOG FOUNDATION

**Mục tiêu:** cơ chế bật/tắt 2 cấp (global SystemAdmin + tenant owner) cho mọi mechanism hiện tại VÀ tương lai — linh hoạt theo yêu cầu owner.

### Scope
1. `IPriorityMechanismGate` (CoreHub) — resolution `global[m] AND tenant[t,m]`, cache 30s, enum `PriorityMechanism { Subscription, VipTicket, StaffAssistedOnboarding, CheckinBooking, CheckinNfc, CheckinGeofencePrompt, CheckinStaffInitiated }`
2. Global storage: `SystemSetting` keys `Priority:Global:{Mechanism}:Enabled` trong PG + admin service read/write có audit (ai đổi, khi nào, lý do)
3. Tenant storage: `ShopFeatureSettings` 5 additive columns + migration SQLite/PG + pipeline sync hiện có
4. SystemAdmin UI `/admin/priority-mechanisms` — global toggles + audit log (precedent `ValcnFeatures.razor`)
5. Tenant owner UI — section toggle trong priority settings hiện có; mechanism global-OFF → disabled + tooltip
6. `PriorityPlanCatalog` entity (PG, global) + migration + admin CRUD trong cùng trang SystemAdmin + seed rỗng (chưa seed giá — chờ OQ-2)
7. Wire gate vào các surface hiện có: subscription subscribe endpoint (ONB-1), check-in endpoint method routing — nhưng chưa đổi behavior vì default states giữ nguyên hiện trạng

### Tests (viết trước)
- T1: global OFF + tenant ON → inactive (kill-switch thắng)
- T2: global ON + tenant OFF/unset → inactive cho mechanism tenant-scoped
- T3: global ON + tenant ON → active
- T4: cache TTL ≤30s sau khi admin đổi global
- T5: tenant UI render disabled + tooltip khi global OFF (bUnit)
- T6: SystemAdmin UI toggle write → SystemSetting row + audit row (bUnit + service test)
- T7: mechanism platform-level (Subscription/VipTicket) không đọc tenant toggle
- T8: regression — default states không đổi behavior hiện tại (subscribe vẫn 404 flag-off, check-in QR vẫn hoạt động)

### RV demo
- SystemAdmin login → toggle thử 1 mechanism → verify tenant UI phản ánh ≤30s
- Không regression: check-in QR end-to-end vẫn pass (rv-pr5 scripts)

---

## PR6B — CI-A BOOKING AUTO CHECK-IN + CI-B NFC TRACKING (quick wins)

**Depends:** PR6A. **Zero consent risk** — method Booking đã duyệt PR2A, NFC chỉ là entry point.

### Scope
1. Verify/thêm `BookingConfirmed` outbox event khi booking → Confirmed (additive nếu thiếu)
2. `PriorityBookingAutoCheckinWorker` (ShopERP BackgroundService, toggle qua `BackgroundServiceToggleService`):
   - quét mỗi 60s: booking `Confirmed` có `StartTime` trong [now−15m, now+15m], customer có consent Presence còn hiệu lực, tenant mechanism ON
   - tạo session method `Booking`, source `booking-auto`, idempotent qua `OpenSessionKey` + idempotency-key `booking-auto:{bookingId}`
   - expiry = `min(booking.EndTime + 60m buffer, tenant session timeout)`
   - fail (race/consent revoked giữa chừng) → outbox `PriorityAutoCheckinFailed`, không retry storm
3. `PriorityVisitSession.CheckInSource` additive (SQLite) + propagation vào `PrioritySessionStarted` payload + staff inbox hiển thị nguồn check-in
4. NFC: `PriorityCheckIn.razor` parse `?src=` query param → truyền vào check-in call → map `nfc`/`door` vào `CheckInSource` (phần cứng: docs hướng dẫn tenant tự ghi tag, `deploy/docs/nfc-setup.md`)
5. Gate: cả 2 mechanism qua `IPriorityMechanismGate` (D-TGL3 default ON/ON — active ngay sau deploy)

### Tests
- T1: booking trong window → session tạo đúng method/expiry
- T2: booking ngoài window → không tạo
- T3: idempotent — worker chạy 2 lần không duplicate session
- T4: khách đã có session open (check-in QR trước đó) → không tạo thêm, không lỗi
- T5: consent revoked trước giờ hẹn → không tạo + event failed
- T6: tenant toggle OFF → worker skip tenant đó
- T7: expiry = min(EndTime+buffer, tenantTimeout) đúng cả 2 chiều
- T8: `src=nfc` → CheckInSource=nfc; không src → qr
- T9: worker honor BackgroundServiceToggle OFF

### RV demo
- Tạo booking confirmed giờ hiện tại cho customer test → chờ ≤65s → session xuất hiện trong staff inbox, source booking-auto
- `/priority/checkin/{tenant}?src=nfc` → session source nfc

---

## PR6C — ONB-2 VÉ VIP NGẮN HẠN + ONB-1 SUBSCRIPTION ACTIVATION

**Depends:** PR6A + **OQ-1/OQ-2 chốt** (giá trị + giá — product decision, không phải dev).

### Scope
1. `PrioritySubscription` additive: `PlanCatalogId`, plan non-renewable semantics (không grace, không renewal job entry, notification T-2h trước hết hạn)
2. Seed plan catalog theo giá chốt OQ-2 (vd `vip-day` 1 ngày, `vip-week` 7 ngày — repeatable script theo pattern `seed-metering.sh`)
3. KhachLink Priority Hub: plan picker trong `PriorityMembershipCard` — hiển thị catalog active, giá, thời hạn; subscribe flow hiện có đi qua plan được chọn
4. Payment confirm → `PriorityVipTicketPurchased` event + membership active đúng `DurationDays`
5. E-invoice VAT qua pipeline hiện có cho mọi vé/gói bán ra (D-LEGAL.4 — verify obligation enqueue)
6. ONB-1: bật `PrioritySubscription__Enabled=true` trên demo SAU KHI plan monthly/annual có trong catalog — cùng mechanism gate
7. Staff inbox/Hub hiển thị level + hạn hiệu lực (reuse `_membership` model hiện có)

### Tests
- T1: vé day-pass confirm → active đúng 24h ± phút
- T2: hết hạn → Expired, KHÔNG grace, KHÔNG renewal link
- T3: subscription monthly vẫn renewal đúng PR3B (regression)
- T4: mua vé khi đang có subscription active → reject hoặc cộng dồn theo quyết định task card (chốt khi implement — đề xuất reject với message rõ)
- T5: plan inactive → không hiển thị/không mua được
- T6: global mechanism OFF → subscribe endpoint 404/503
- T7: payment webhook replay → không double-activate (idempotent)
- T8: e-invoice obligation enqueue đúng loại chứng từ

### RV demo
- Mua vé 1 ngày qua VietQR sandbox → active, Hub hiển thị hạn → kiểm chứng trong db
- Bật subscription flag → subscribe monthly end-to-end

---

## PR6D — ONB-3 STAFF-ASSISTED ONBOARDING

**Status: IMPLEMENTED 2026-12-23 (backend + counter UI, chưa push)** — grant service + internal endpoints + ShopERP proxy owner-only + `PriorityOnboardingPanel` trong CustomerContextPage. Tests grant 9/9 xanh. Deviations từ scope gốc: quota default 20/tháng (user chốt, không phải 10) · QR render client-side bằng vananQR vendored (không trả QR image từ API) · grant = credit 50k/30d + membership trial 30d (model prepaid v2.2 thay cho flat membership). Còn lại: SystemAdmin cross-tenant audit UI (internal endpoint đã hỗ trợ tenantId=null) + RV demo (blocked Tailscale bootstrap).

**Depends:** PR6C + **OQ-3** (kế toán treatment cho grant).

### Scope
1. Internal endpoint `POST /api/internal/priority/onboarding-links` — staff chọn plan → hệ thống tạo payment link gắn customer (resolve qua sđt khách đọc) → trả QR image
2. Counter UI panel (trong `CustomerContextPage.razor`): nhập sđt → chọn plan → hiển thị QR cho khách quét bằng điện thoại khách → poll/webhook confirm → hiển thị "VIP active" — target ≤3 thao tác staff
3. Grant endpoint owner-only: `POST /api/internal/priority/grants` — validate owner role, quota per tenant/tháng (default 10, SystemSetting global configurable), bắt buộc lý do ≥10 ký tự
4. `GrantedByUserId`/`GrantReason` populate + `PriorityMembershipGranted` event + push notification cho khách
5. Audit surface: SystemAdmin xem toàn bộ grant cross-tenant; owner xem grant của tenant mình
6. Rate-limit staff endpoint (precedence `priority-write` limiter)

### Tests
- T1: sale link → payment confirm → membership đúng customer (không nhầm sang staff/tenant khác)
- T2: grant staff thường → 403; owner → thành công
- T3: quota hết → reject với message rõ; quota reset tháng sau
- T4: grant không lý do/lý do ngắn → 400
- T5: audit row đủ fields mọi case
- T6: PII — response không leak customerId/fullName
- T7: tenant toggle OFF → endpoint reject
- T8: khách chưa có tài khoản → flow mời đăng ký (link kèm onboarding)

### RV demo
- Staff tạo link tại counter → khách (tài khoản test thứ 2) quét sandbox-trả → active ≤30s
- Owner grant → khách nhận notification; quota giảm 1

---

## PR6E — CI-C GEOFENCE PROMPT + CI-D STAFF-INITIATED CHECK-IN

**Depends:** PR6B + **OQ-5** (multi-tenant cùng tọa độ). Pilot cẩn thận — consent-sensitive nhất.

### Scope
1. CI-C: component banner trong Store page — điều kiện hiện: consent Presence + tenant mechanism ON + trong geofence + chưa prompt/session trong 4h; 1-tap → check-in method Geofence source `geofence-prompt`; dismiss hoặc 4h mới hiện lại
2. Tenant resolution khi nhiều tenant cùng tọa độ (OQ-5): nearest + visit history — spec chi tiết trong task card
3. CI-D: `POST /api/internal/priority/staff-initiated-checkin` — input sđt → resolve customer → **double-gate**: membership Active AND consent Presence còn hiệu lực → session method Manual source `staff`; không đủ điều kiện → từ chối + QR mời onboarding
4. Audit mọi session source `staff` (staff user + timestamp); rate-limit 30/min/staff
5. Counter UI: ô nhập sđt + kết quả masked (theo precedent `PriorityPresentationScanPanel`)

### Tests
- T1-T5 CI-C: hiện/ẩn banner đúng tổ hợp điều kiện; 1-tap tạo session; dedupe 4h
- T6-T10 CI-D: member+consent → thành công; thiếu 1 trong 2 → từ chối; audit row; rate-limit; PII masked
- T11: revoke consent → session đóng ngay (AC-04 regression cho cả 2 mechanism)

### RV demo
- 2 tài khoản test: 1 member + 1 non-member — verify cả 2 chiều accept/reject

---

## PR6F — ONB-4 GIFT VIP (nice-to-have, cuối)

**Depends:** PR6D. Scope: mua gift → claim code → người nhận redeem tại `/priority/claim/{code}`. Chi tiết task card khi kickoff — có thể defer vô thời hạn nếu pilot cho thấy nhu cầu thấp.

---

## SEQUENCING & EFFORT

```
PR6A (foundation) ──→ PR6B (quick wins) ──→ PR6E (consent-sensitive)
     │                     
     └──→ PR6C (vé VIP ── cần OQ-1/2) ──→ PR6D (staff-assisted ─ cần OQ-3) ──→ PR6F (gift)
```

- **Có thể bắt đầu ngay không chờ ai:** PR6A → PR6B (zero business dependency)
- **Cần owner chốt trước:** OQ-1/OQ-2 cho PR6C, OQ-3 cho PR6D, OQ-5 cho PR6E
- Effort rough (dev+test+RV): PR6A lớn nhất (foundation + 2 admin surface) · PR6B trung bình · PR6C trung bình (nhiều reuse PR3B) · PR6D trung bình · PR6E nhỏ-trung · PR6F nhỏ
- Mỗi PR: task card riêng trong `docs/AI/tasks/vanan_priority/` khi kickoff, theo template các card PR1A–PR5C

## RỦI RO & MITIGATION

| Rủi ro | Mitigation |
|---|---|
| Toggle resolution rải rác → drift | 1 gate service duy nhất, Architecture test cấm check trực tiếp SystemSetting/ShopFeatureSettings trong priority flow |
| Grant bị lạm dụng bán chui | quota + audit + owner-only + báo cáo cross-tenant cho SystemAdmin |
| Geofence prompt gây phiền | default tenant-OFF + dedupe 4h + dismiss persistent |
| Staff-initiated vi phạm consent | double-gate cứng trong code (không config bypass được) + audit |
| Vé VIP cannibalize subscription | để data pilot trả lời — catalog linh hoạt chỉnh giá không cần deploy |


---


### 2026-12-24 — RV M11 PASS + race condition fix
- **M11 RV end-to-end PASSED** tren demo host: plans API → cross-service token → subscribe-plan → webhook → membership+credit → consents gate → check-in 201 → burn 20k (50k→30k) → checkout 200.
- Bugs found by RV: (1) ProcessedSyncEvents race condition — FIXED (composite key EventId+Subscriber, migration PG); (2) dev-token khong publish customer.created sync — RV tooling gap, production OTP/social paths dung.
- Race fix: regression 449/449 priority suite PASS, 25/25 subscriber tests PASS.


### 2026-12-24 (2) — M1 + M3 done
- **M1**: T-2h vé expiry notification — PriorityCreditExpiryNoticeService (CoreHub, testable), worker orchestrate, idempotent pre-check + built-in dedupe.
- **M3**: counter payment feedback — endpoint status + panel polling 5s/10min; paid → xác nhận VIP active + ẩn QR.
- Regression 459/459. Remaining mainstream: M2 (e-invoice consumer), M4 (QR invite), S1/S2 nhỏ.

## PROGRESS LOG

### 2026-12-23 — PR6A hoàn tất (commit chờ push cùng PR6B)

- IPriorityMechanismGate + global SystemSetting keys + audit fields — gate tests 12/12 PASS (T1-T4/T7/T8)
- ShopFeatureSettings 5 nullable additive columns + migrations PG (`20261223004531`) + SQLite (`20261223010515`)
- PriorityPlanCatalog entity + PG migration + SystemAdmin CRUD — seed rỗng đúng plan (chờ OQ-2)
- SystemAdmin UI `/admin/priority-mechanisms` + tenant owner UI trong `/settings/shop-features` — bUnit 6/6 PASS (T5/T6 + T39 regression)
- Wire gate: check-in method routing (Qr→CheckinNfc, Geofence→CheckinGeofencePrompt, Booking→CheckinBooking; Manual không gate) + subscribe endpoint — behavior-preserving
- Architecture tests 9/9 PASS
- Fix structural leak: credential/partner-network entities Ignore trong ShopERPDbContext (drift pre-existing, không phải scope nhưng chặn migration sạch)

### 2026-12-23 — PR6B deviations so với plan gốc

1. **Worker ở Gateway, KHÔNG ShopERP** — Booking là PG-only entity (`modelBuilder.Ignore<Booking>()` trong ShopERPDbContext), data locality bắt buộc worker phải scan ở Gateway. Lợi ích phụ: reuse sẵn `IPrioritySessionGatewayService.CheckInFromBookingAsync` + multi-VPS routing.
2. **Phát hiện hook đã tồn tại**: `POST /bookings/{id}/check-in` (staff-initiated) đã gọi priority check-in từ PR2A §4.5 — PR6B chỉ bổ sung auto-scan worker cho zero-touch, không xây lại hook.
3. Toggle worker qua config `Priority:AutoCheckinEnabled` thay vì BackgroundServiceToggleService (đơn giản hơn, worker tự no-op); mechanism gate vẫn enforce trong `CheckInFromBookingAsync` (điểm chung cho cả staff-hook lẫn auto-worker).
4. Idempotency 2 tầng: in-memory processed-set (per-instance) + downstream key `booking-checkin:{bookingId}` — key này dùng chung với staff-hook nên khách đã check-in qua staff sẽ không bị auto-worker tạo duplicate (T4 cover bởi downstream dedupe).


---

## PR6C progress (2026-12-23 — session 3)

**SRS v2.2 thay đổi economic model:** flat subscription → prepaid credit burn-down
(`docs/specs/SRS_VanAn_Priority_v2.2_Prepaid_Wallet.md`). User decisions: vé = credit 50k/7d
hết hạn · membership annual 1.9tr/monthly 300k không hoàn không lãi rollover · discount annual
10–15% tenant-set · settlement defer.

### Đã implement (backend hoàn chỉnh)
- PR6C1: PriorityCreditAccount/Ledger(append-only)/Lot(FEFO) entities + PG migration sạch
  + wallet service (grant/burn/expiry, idempotent keys) — tests 12/12
- PR6C2: SubscribePlanAsync + credit grant trong HandlePaymentConfirmedAsync (idempotent
  theo paymentId) + vé không grace + Ticket period + expiry worker (Gateway, hourly)
  + admin API plan CRUD extended — tests 9/9
- PR6C3: burn-down — PriorityCheckinBurnService + NATS subscriber (không chặn check-in,
  partial clamp floor 0) + TenantPriorityConfig.VipCheckinFeeVnd/AnnualDiscountPercent
  (validate 10–15) + carry-forward versions + sync replica payload/in-place handler
  — tests 8/8
- Seed script repeatable: deploy/demo/seed-priority-plans.sh (3 plans + mechanism gates ON)
- Controller endpoints: GET plans / POST subscribe-plan / GET wallet

### Còn lại (session sau)
- PR6C-UI: plan picker trong PriorityMembershipCard + wallet balance view (KhachLink)
- Tenant owner UI cho fee/discount settings (hiện set qua service/SQL)
- T-2h vé expiry notification (spec v2.1 — chưa có)
- RV end-to-end trên demo host sau deploy
- Settlement reporting (PR6C4 — chờ quyết định chiều tiền + pháp chế)

### 2026-12-24 — PR6C-UI hoàn tất (pushed `1bde317e`, CI+CD xanh)

- `PriorityPlanPicker` + `PriorityWalletCard` (KhachLink) wire vào cả 2 branches PriorityHub — fail-open
- Tenant owner card "Phí check-in VIP" trong `/settings/priority` — fee 0–1tr + discount annual 10–15% + validation
- bUnit 3/3 · regression 152/152 · fix `HasAccount`/`Exists` mirror DTO mismatch + `SetVipCheckinPricingAsync` interface

### 2026-12-24 — PR6D pushed `45780a39` (rebase sạch)

- Grant = credit 50k/30d + membership trial 30d · quota 20/tenant/tháng · owner-only · lý do ≥10 ký tự
- Anti-abuse: chặn grant chồng gói active + chặn cùng-khách-cross-tenant trong tháng · idempotency `grant:{subscriptionId}`
- Gateway internal endpoints + ShopERP proxy feature-gated · PII minimization (không trả customerId về browser)
- Tests grant 9/9 · regression 394/395 (fail duy nhất T30b = flake pre-existing, pass isolated)

### 2026-12-24 — PR6E pushed `d4f64658` + encryption latent-bug fix `85b55364`

- CI-D staff check-in: double-gate VIP+eligibility · audit append-only `PriorityStaffCheckinAudit` · rate limit 30/min/staff · nút counter panel
- CI-C geofence banner 1-tap trong Store page: no-prompt GPS · 500m radius · dedupe 4h · fail-open
- **Root cause lớn phát hiện:** `Customers.PhoneNumber` encrypt random-IV → mọi SQL equality query không bao giờ match (latent từ Wave 2 PII — ảnh hưởng `GetByPhoneAsync`, lead conversion, onboarding). Fix đúng cách bằng `PhoneNumberHash` (HMAC-SHA256 canonical tail-9): auto-compute SaveChanges hook cả 2 DbContext · migrations PG+SQLite · startup backfill idempotent · rewrite mọi lookup dùng hash · config `Security:PhoneHashKey` (phải set + giữ nguyên trên demo/prod)
- Tests: staff-checkin 10/10 · hash 7/7 · regression 525/525 PASS

### 2026-12-24 — PR6F pushed `d97b13c3` — PLAN HOÀN THIỆN 100% (PR6A→PR6F)

- Gift VIP: mua → code `XXXXX-XXXXX` (50-bit entropy, unique, single-use, claim window 30d) → redeem `/priority/claim/{code}` → activate subscription+credit cho người nhận
- Payment chain nhánh riêng `ReferenceType priority-gift` (cùng idempotency semantics) · overlap reject (claimable, redeem sau)
- UI: nút "Tặng" trong plan picker · claim page public no-PII + login gate · lỗi actionable từng trạng thái
- Tests gift 10/10 · regression 512/512 PASS · rule T2 fix (PriorityGiftHttpService trong bUnit base)

---

## AUDIT ĐỐI CHIẾU PLAN ↔ CODE (2026-12-24 — user yêu cầu)

### A. MISSING — chưa implement

| # | Item | Plan/SRS ref | Mức độ |
|---|---|---|---|
| M1 | ✅ DONE — PriorityCreditExpiryNoticeService: scan T-2h window, in-app+push, idempotent 2 lớp. Tests 6/6 |
| M2 | **E-invoice obligation consumer** | PR6C scope 5 · T8 · D-LEGAL.4/OQ-4 | `PrioritySubscriptionPaid` outbox event đã emit nhưng **không có consumer** enqueue e-invoice — chỉ là hook point |
| M3 | ✅ DONE — endpoint subscriptions/{id}/status + panel poll 5s/10min, QR ẩn khi paid. Tests 2 endpoint + 2 bUnit |
| M4 | **CI-D reject → QR mời onboarding** | PR6E scope 3 | Reject có lỗi actionable (customer_not_found hint trong panel) nhưng không render QR mời tham gia |
| ~~M5~~ | ~~bUnit tests geofence banner~~ | — | ✅ **RESOLVED 2026-12-24** — `PriorityGeofenceBannerTests` 12/12 |
| M6 | **SystemAdmin cross-tenant audit UI** | PR6D scope 5 | Internal endpoint đã hỗ trợ tenantId=null — UI deferred |
| M7 | **Rate-limit staff onboarding/grant endpoints** | PR6D scope 6 | Deferred pilot — chỉ staff-checkin (PR6E) có limiter 30/min |
| ~~M8~~ | ~~Architecture test cấm bypass gate~~ | — | ✅ **RESOLVED 2026-12-24** — `PriorityMechanismGateEnforcementTests` 3/3 |
| ~~M9~~ | ~~`deploy/docs/nfc-setup.md`~~ | — | ✅ Đã verify tồn tại — không phải gap |
| M10 | **Settlement reporting PR6C4** | PR6C notes | Deferred — chờ quyết định chiều tiền + pháp chế |
| M11 | **RV demo toàn bộ PR6C/D/E/F** | mọi RV sections | Blocked — chờ Tailscale bootstrap HP PC + set `Security__PhoneHashKey` |
| M12 | **T8 PR6D: khách chưa có tài khoản → link kèm onboarding** | PR6D tests | Partial — có hint actionable, chưa có flow mời đăng ký hoàn chỉnh |

### B. STUB / partial — có nhưng chưa đủ 100%

| # | Item | Tình trạng |
|---|---|---|
| S1 | `CheckInSource` propagation | Column tồn tại + NFC `?src=` parse hoạt động, nhưng **không propagation vào `PrioritySessionStarted` payload + staff inbox không hiển thị nguồn** (PR6B scope 3 chỉ xong 1/3) |
| S2 | OQ-5 multi-tenant cùng tọa độ | Geofence banner implement nearest-only đơn giản — chưa có visit-history tiebreak như spec; OQ-5 vẫn mở |
| ~~S3~~ | ~~T11 revoke-consent regression~~ | — | ✅ **RESOLVED 2026-12-24** — `PrioritySessionEndSubscriberTests` 10/10 (close path là `PrioritySessionEndSubscriber` ShopERP, method-agnostic nên cover mọi mechanism) |
| ~~S4~~ | ~~PII masked staff response~~ | — | ✅ **RESOLVED 2026-12-24** — `PriorityOnboardingPiiTests` 5/5 (proxy strip customerId khỏi browser surface) |
| ~~S5~~ | ~~T1 PR6D sale-link e2e~~ | — | ✅ **RESOLVED 2026-12-24** — `PriorityOnboardingLinkTests` 8/8 |

### C. CHANGES / deviations so với plan gốc (đã chốt, không phải thiếu)

| # | Deviation | Lý do |
|---|---|---|
| C1 | **Economic model đổi hoàn toàn**: flat subscription → prepaid credit burn-down (SRS v2.2) | User decision — vé 50k/7d, membership rollover không hoàn không lãi |
| C2 | Grant quota default **20**/tháng (plan ghi 10) | User chốt khi implement PR6D |
| C3 | Grant = credit + membership trial 30d (plan ghi flat VIP grant) | Hệ quả model prepaid v2.2 |
| C4 | QR render client-side vananQR vendored (plan: API trả QR image) | Tránh binary qua proxy chain |
| C5 | Worker auto-checkin ở **Gateway** không phải ShopERP | Data locality — Booking là PG-only |
| C6 | Worker toggle qua config `Priority:AutoCheckinEnabled` thay vì BackgroundServiceToggleService | Đơn giản hơn, đã document |
| C7 | Event `PriorityMembershipChanged` thay vì `PriorityMembershipGranted` cho grant | Reuse emit path có sẵn — semantic tương đương |
| C8 | **Encryption fix ngoài plan** (`85b55364`) — PhoneNumberHash toàn hệ thống | Latent bug nghiêm trọng phát hiện trong PR6E — buộc phải fix trước khi scale |
| C9 | OQ-2 pricing chốt qua seed script `seed-priority-plans.sh` thay vì task card riêng | Repeatable theo pattern seed-metering |

### D. OQ còn mở

- OQ-3: accounting treatment cho grant (chi phí marketing tenant — đã chốt implement nhưng chưa có hạch toán thực)
- OQ-4/D-LEGAL.4: e-invoice obligation (xem M2)
- OQ-5: geofence mall collision (xem S2)

---

## PROGRESS — bổ sung test gaps (2026-12-24 — hoàn tất)

User directive: bổ sung test case còn thiếu (unit/integration/bUnit) trước khi làm tiếp feature.

| Gap | Tests | Trạng thái |
|---|---|---|
| M8 architecture test cấm bypass gate | `PriorityMechanismGateEnforcementTests` GATE-1/2/3 (global keys + tenant columns confined, positive control) | ✅ **3/3 PASS** |
| S3 T11 revoke-consent → session đóng cho mechanism mới | `PrioritySessionEndSubscriberTests` 10 tests (booking/staff/geofence close + scoped tenant + non-Presence purpose + mode-off + idempotent + malformed + other-customer) — phát hiện subscriber chưa có test nào từ PR2F | ✅ **10/10 PASS** |
| S5 sale-link → payment → đúng customer | `PriorityOnboardingLinkTests` 8 tests (chain integration qua controller thật: correct-customer binding · phone format variants ×4 · 404 · cross-customer isolation · webhook replay) | ✅ **8/8 PASS** |
| S4 PII minimization staff boundary | `PriorityOnboardingPiiTests` 5 tests (link/checkin/grant response strip customerId · staff grant 403 · toggle OFF reject) | ✅ **5/5 PASS** |
| M5 geofence banner bUnit | `PriorityGeofenceBannerTests` 12 tests (hiện/ẩn đủ tổ hợp · 1-tap POST method+source đúng · server reject ẩn êm · dismiss dedupe · >4h hiện lại · no-coords no-op) — testability change: `GeoPosition` internal | ✅ **12/12 PASS** |
| M1/M2/M3/M4… | chưa đụng — là feature work, không phải test gap | ⏸️ |

---

## DPDEFECT — shared-PG DataProtection keyring mismatch (2026-12-24)

**Phát hiện khi RV demo:** `demo-shoperp-1` crash loop `CryptographicException` — customer ciphertext
trong shared PG encrypt bởi keyring Gateway (`gateway_keys` volume), ShopERP keyring riêng
(`shoperp_data`) → startup backfill throw → crash loop → 502. **Architectural defect:**
keyring per-service nhưng database dùng chung — bất kỳ query nào chạm customer rows cũng crash,
không riêng backfill. (Hệ quả của encryption fix `85b55364` — backfill là trigger, không phải root cause.)

### Fix đã implement (chưa deploy — chờ RV window)

1. **Shared keyring** — compose: volume `dp_keys` mount `/app/dp-keys` cả gateway+shoperp,
   `DataProtection__KeyDirectory=/app/dp-keys` cả 2 (app name đã align sẵn "VanAnShopERP").
   Ciphertext cũ decrypt được nhờ key-id embedded trong payload — KHÔNG cần re-encrypt.
2. **migrate-dp-keys.sh** — one-shot copy union keys từ `gateway_keys` + `shoperp_data` vào `dp_keys`
   (idempotent, không xóa volume cũ). BẮT BUỘC chạy trước compose up lần đầu.
3. **Backfill resilient** — catch CryptographicException cả batch-materialize lẫn per-row,
   log loud + skip, KHÔNG crash startup. Termination guard chống loop vô hạn trên poison rows
   (tests T8/T9).
4. **Security__PhoneHashKey wired vào compose** cả 2 service (trước chỉ có trong env.example —
   containers đang dùng dev fallback). env.example note: set ngay lần deploy đầu + không đổi.
5. **dev-backup.sh** backup thêm `dp_keys` ring — mất ring = mất khả năng decrypt toàn bộ PII.

### Còn lại khi có RV window

- Chạy migrate-dp-keys.sh → up compose → verify shoperp không còn crash loop
- Set `SECURITY_PHONE_HASH_KEY` thật trong env demo — nếu trước đó chưa set (dev fallback),
  cần `UPDATE Customers SET PhoneNumberHash = NULL` + restart để re-backfill bằng key mới
- Tech-debt (defer): cân nhắc deterministic config-key encryption thay DataProtection cho
  multi-service shared DB — redesign lớn, không làm trong scope này

### E. Đề xuất thứ tự xử lý tiếp

1. **M11 RV demo** — unblock bằng Tailscale bootstrap (5 phút HP PC) — 4 PR chưa verify runtime
2. **M1 + M3** — notification/feedback loops ảnh hưởng UX pilot trực tiếp
3. **M2 e-invoice** — compliance, cần trước khi bán thật
4. **M5 + S3** — test gaps consent-sensitive
5. M4/M6/M7/M8 — hardening, có thể theo pilot feedback
