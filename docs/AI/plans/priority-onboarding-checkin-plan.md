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
