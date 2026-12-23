# SRS – VẠN AN PRIORITY v2.1 — VIP ONBOARDING & ZERO-FRICTION CHECK-IN

> **Addendum của SRS v2.0** (`SRS_VanAn_Priority_v2.0.md`) — không thay thế, chỉ mở rộng.
> Mọi quyết định v2.0 (D-ID1/D-PRES/D-ARCH1/D-FEE/D-LEGAL…) giữ nguyên hiệu lực.
> Nguồn: phân tích hiện trạng 2026-12-22 (verify trực tiếp code + demo host) — xem §1.
> Trạng thái: **PROPOSED — chờ owner chốt OQ** (§9) trước khi implement.

---

# 1. HIỆN TRẠNG ĐÃ VERIFY (evidence — nền của mọi quyết định)

## 1.1. Onboarding VIP hiện tại

| Cơ chế | Trạng thái thực tế | Evidence |
|---|---|---|
| Self-service opt-in miễn phí | ✅ Active duy nhất — passive discovery: khách tự vào Profile → đọc intro → bật consent từng purpose | `PriorityOptInSection.razor` mount sau loyalty-hero trên `/profile` |
| Membership subscription trả phí (PR3B) | ⚠️ **Code hoàn chỉnh nhưng FLAG-OFF** — `PrioritySubscription__Enabled=false` trên demo | `PrioritySubscriptionService.cs`, `PriorityMembershipCard`, payment link Tingee/VietQR + webhook + renewal job + grace 7d đều đã implement; lý do off: OQ-1 chưa chốt giá trị/giá |
| Kênh chủ động (staff mời/bán VIP, vé VIP, gift) | ❌ Không tồn tại | Không có code nào |

**Gap cốt lõi:** onboarding hoàn toàn passive — không có điểm chạm chủ động nào tại thời điểm khách đang hài lòng nhất (tại quầy, sau phục vụ tốt). Không có cách nào để khách TRẢ TIỀN trở thành VIP dù hạ tầng thanh toán đã sẵn sàng.

## 1.2. Check-in VIP hiện tại

| # | Cơ chế | Thao tác khách | Trạng thái |
|---|---|---|---|
| 1 | QR cửa → `/priority/checkin/{tenantId}` auto check-in khi load | Quét QR (phải biết & chủ động); login nếu chưa | ✅ Active |
| 2 | Presentation pass 120s — staff quét | Mở app → Hub → tạo pass → đưa staff quét (4-5 thao tác) | ✅ Active |
| 3 | Booking method — enum + mapping `Booking → VisitSource.Booking/Confirmed` đã có trong `PriorityVisitSessionService` | — | ⚠️ **Chưa wired** — không caller nào trong booking flow gọi |
| 4 | Legacy geofence `me/check-in` (CC-W4) | Chủ động mở trang shop | ⚠️ Chỉ ghi visit thường, KHÔNG tạo priority session |

**Gap cốt lõi:** mọi con đường đều yêu cầu khách chủ động thao tác tại cửa. Không có zero-touch path nào hoạt động. BLE bị cấm tuyệt đối (D-PRES) nên auto-detect kiểu beacon nằm ngoài phạm vi cho phép.

---

# 2. SCOPE v2.1

## 2.1. In Scope

### Onboarding (ONB)
- **ONB-1:** Kích hoạt subscription PR3B (monthly/annual) — bật flag sau khi chốt OQ-1, kèm cấu hình giá qua admin
- **ONB-2:** **Vé VIP ngắn hạn** (day-pass / week-pass) — plan type mới trong subscription service, thanh toán Tingee/VietQR, không renewal
- **ONB-3:** **Staff-assisted onboarding** — nhân viên/owner tại quầy tạo payment link VIP cho khách (bán) hoặc grant VIP có thời hạn (tặng), audit đầy đủ
- **ONB-4:** Gift VIP — mua tặng người khác qua claim code *(scope nhỏ, làm sau cùng)*

### Check-in (CI)
- **CI-A:** **Booking auto check-in** — khách có booking confirmed đến giờ hẹn → hệ thống tự tạo priority session (method Booking), zero-touch
- **CI-B:** **NFC tap** tại cửa — tag NFC chứa cùng URL với QR cửa; phần mềm đổi tối thiểu (entry point tracking `src=nfc`)
- **CI-C:** **Geofence auto-prompt** — khách đã opt-in Presence, mở app gần cửa hàng → banner/push "Check-in ưu tiên?" 1-tap
- **CI-D:** **Staff-initiated session** — staff tạo session hộ tại quầy khi khách đã là VIP member (consent analysis §4 — D-PRES compliance)

### Toggle architecture (TGL) — xuyên suốt
- **TGL-1:** Global kill-switch per mechanism do **SystemAdmin** kiểm soát (platform-level)
- **TGL-2:** Tenant-level opt-in per mechanism do **owner shop** kiểm soát — chỉ effective khi global ON
- **TGL-3:** Admin UI cho cả 2 cấp + audit trail thay đổi

## 2.2. Out of Scope — v2.1

- BLE/beacon/camera auto-detect presence — **vẫn cấm tuyệt đối** (D-PRES v2.0)
- Auto-charge/subscription token hóa thẻ — giữ nguyên quyết định D-BILL (không stored credential)
- Thay đổi consent engine core — v2.1 chỉ consume consent hiện có, không sửa semantics
- Membership tier phức tạp hơn 2 level (Free/Premium) — enum mở rộng sau khi có data pilot

---

# 3. ARCHITECTURAL DECISIONS — v2.1

## D-ONB1: Vé VIP ngắn hạn = plan type trong `PrioritySubscription` hiện có — KHÔNG entity mới

`PrioritySubscription` (PR3B) đã có đầy đủ lifecycle: payment link → webhook confirm → active → expiry. Vé VIP chỉ là plan có `DurationDays` ngắn (1/7 ngày) + `AutoRenew=false` bắt buộc + không grace period (hết hạn = Expired luôn). Không xây entity `VipTicket` riêng — tránh duplicate lifecycle logic.

**Hệ quả:**
- Plan catalog là data (seeded/admin-configured), không hardcode trong code — xem D-TGL2
- Renewal job skip plan non-renewable; notification trước hết hạn T-2h thay vì T-ngày
- E-invoice VAT vẫn qua pipeline hiện có (D-LEGAL.4) — vé VIP là doanh thu platform Vạn An

## D-ONB2: Staff-assisted onboarding = tạo payment link hoặc grant, KHÔNG bypass payment/audit

Hai mode rõ rệt:
1. **Bán (sale):** staff tạo payment link Tingee/VietQR cho plan khách chọn → khách quét trả tiền trên Điện THOẠI CỦA KHÁCH → webhook confirm → membership active. Staff KHÔNG thu tiền mặt hộ (tránh đối soát phức tạp + rủi ro gian lận).
2. **Tặng (grant):** owner (KHÔNG phải staff thường — phân quyền) grant membership có thời hạn, bắt buộc nhập lý do; audit trail đầy đủ (ai tặng/ai nhận/lý do/thời hạn). Grant không phát hành hóa đơn (không có dòng tiền) nhưng vẫn ghi nhận vào báo cáo promotion/chi phí marketing theo quy định kế toán hiện có — **OQ-3 cần kế toán xác nhận treatment**.

**Ràng buộc:** grant có quota per tenant per tháng (default 10, configurable global) — chống lạm dụng.

## D-CI1: Booking auto check-in = scheduled transition, KHÔNG hook đồng bộ vào booking flow

Booking flow hiện tại không nên bị coupling chặt vào priority. Thiết kế:
- Khi booking chuyển `Confirmed` → outbox event `BookingConfirmed` (đã có hoặc thêm additive)
- `PriorityBookingAutoCheckinWorker` (BackgroundService, theo pattern `LoyaltyBudgetDailyResetJob`) quét booking confirmed có `StartTime` trong cửa sổ [now-15m, now+15m] → tạo priority session method `Booking` cho customer, idempotent qua `OpenSessionKey` hiện có (A5 v2.0)
- Session expiry = `min(booking.EndTime + buffer, tenant timeout)` — không dùng default 240m mù
- Khách vẫn có thể check-out chủ động; revoke consent → session đóng ngay (AC-04 hiện có)

**Consent:** khách đặt booking là hành vi chủ động tại tenant đó + đã opt-in Presence consent khi bật Priority. Method `Booking` đã nằm trong enum được duyệt từ PR2A — không cần consent mới.

## D-CI2: NFC = entry point vật lý thay thế QR, KHÔNG phải cơ chế check-in mới

Tag NFC tại cửa ghi cùng URL `/priority/checkin/{tenantId}?src=nfc`. Khách chạm điện thoại → browser mở URL → trang auto check-in như hiện tại. **Phần mềm chỉ thêm:** tracking `src` param vào session metadata (analytics), không thay đổi logic. Vận hành: tenant tự mua tag (vài nghìn đồng/cái) + ghi URL bằng điện thoại — hướng dẫn trong docs, không cần tool riêng ở MVP.

## D-CI3: Geofence auto-prompt = 1-tap check-in, KHÔNG auto check-in ngầm

Khách đã opt-in Presence + mở app khi đang trong geofence cửa hàng → banner nổi "Bạn đang ở {tên shop} — check-in ưu tiên?" → 1 tap tạo session method `Geofence`. **Không tự động check-in không hỏi** — presence là dữ liệu nhạy cảm, việc khách xác nhận 1 tap là consent signal rõ ràng theo tinh thần D-PRES/PR1A. Dedupe 4h chặn prompt spam: đã prompt/đã check-in trong 4h → không hiện lại.

## D-CI4: Staff-initiated session — CHỈ cho khách đã là active member, KHÔNG thay thế opt-in

Consent analysis: gate hiện tại fail-closed yêu cầu khách tự opt-in Presence. Staff tạo session hộ **chỉ hợp lệ** khi:
- Khách đã có `PriorityMembership` Active (tức đã qua onboarding + consent đầy đủ), VÀ
- Khách tự xuất trình định danh (đọc sđt/đưa mã member) tại quầy — hành vi xuất trình là presence signal chủ động

Staff KHÔNG được tạo session cho khách chưa opt-in (vi phạm consent). Implementation: staff nhập sđt → hệ thống resolve customer → nếu member active + consent Presence còn hiệu lực → tạo session method `Manual`; nếu không → hiển thị "khách chưa tham gia Priority" + QR mời onboarding (kết hợp ONB-3).

## D-TGL1: Toggle 2 cấp — global (SystemAdmin) AND tenant (owner) — resolution = AND

```
mechanism_active(tenant, mechanism) = global[mechanism] AND tenant[tenant, mechanism]
```

- **Global OFF** → mechanism chết toàn platform bất kể tenant config (kill-switch cho incident)
- **Global ON + tenant OFF/unset** → tenant không dùng mechanism đó (default an toàn: tenant phải chủ động bật — **fail-closed**, trừ CI-A xem D-TGL3)
- **Không có chế độ "global force-on"** — platform không ép tenant dùng cơ chế họ không muốn

## D-TGL2: Cấu hình storage — KHÔNG entity mới cho toggle

| Cấp | Storage | Pattern precedent |
|---|---|---|
| Global (per mechanism) | `SystemSetting` key `Priority:Global:{Mechanism}:Enabled` trong PG | `Priority:{tenantId}:SessionTimeoutMinutes` (PR2A A4) |
| Tenant (per mechanism) | `ShopFeatureSettings` additive columns `Priority_CheckinBooking_Enabled` v.v. | `Priority_Enabled` hiện có — cùng cache/TTL/pipeline |
| Plan catalog (giá vé/gói) | Table mới `PriorityPlanCatalog` (xem §5) — vì cần admin CRUD + audit version | `TenantPriorityConfig` versioned precedent |

## D-TGL3: Default state khi deploy

| Mechanism | Global default | Tenant default | Lý do |
|---|---|---|---|
| ONB-1 subscription | OFF (giữ nguyên hiện tại) | n/a — platform-level | chờ OQ-1 chốt giá trị |
| ONB-2 vé VIP | OFF | n/a — platform-level | cùng OQ-1 |
| ONB-3 staff-assisted | OFF | OFF | cần training staff trước |
| CI-A booking auto | ON | ON | zero-risk: consent đã đủ, method đã duyệt — quick win |
| CI-B NFC | ON | ON | zero software risk — chỉ là entry point |
| CI-C geofence prompt | ON | OFF | tenant chủ động bật — prompt có thể gây phiền nếu shop trong mall |
| CI-D staff-initiated | OFF | OFF | nhạy cảm consent — pilot cẩn thận từng tenant |

---

# 4. CONSENT & COMPLIANCE ANALYSIS (D-LEGAL tuân thủ)

| Mechanism | Consent basis | Risk | Mitigation |
|---|---|---|---|
| CI-A booking auto | Presence consent (đã opt-in) + booking là chủ đích | Thấp | Method `Booking` trong enum đã duyệt PR2A |
| CI-B NFC | Như QR — khách chủ động chạm | Như QR hiện tại | Không đổi |
| CI-C geofence prompt | Presence consent + 1-tap xác nhận | Trung — prompt spam | Dedupe 4h + tenant opt-in (default OFF) |
| CI-D staff-initiated | Member active + xuất trình định danh tại quầy | Cao nhất | Double-gate OFF default + audit log mọi session method Manual + rate-limit per staff |
| ONB-3 grant | Owner action, không phải customer data processing mới | Gian lậu nội bộ | Quota + audit + phân quyền owner-only |

---

# 5. DATA MODEL — DELTA (additive only)

## 5.1. `PriorityPlanCatalog` (Gateway PG — global, platform-owned)

| Field | Type | Ghi chú |
|---|---|---|
| `PriorityPlanCatalogId` | VO | single-identity pattern |
| `Code` | string(50) unique | `vip-day`, `vip-week`, `vip-monthly`, `vip-annual`… |
| `NameVi` | string(100) | tên hiển thị |
| `DurationDays` | int | 1/7/30/365 |
| `PriceVnd` | decimal | giá bán — SystemAdmin chỉnh qua admin UI |
| `AutoRenew` | bool | false cho vé ngắn hạn; true cho subscription |
| `IsActive` | bool | ẩn plan khỏi catalog mà không xóa (audit) |
| `Version` + audit fields | — | theo `TenantPriorityConfig` versioned precedent |

Query platform-level theo precedent `LoyaltyGlobalConfig` — just-in-code comment bắt buộc.

## 5.2. Mở rộng `PrioritySubscription` (additive)

- `PlanCatalogId` nullable FK logical → catalog; null = subscription legacy PR3B
- `GrantedByUserId` nullable + `GrantReason` nullable — chỉ set khi ONB-3 grant
- Không migration destructive — additive columns

## 5.3. `ShopFeatureSettings` additive columns (per-tenant toggle)

`Priority_CheckinBooking_Enabled`, `Priority_CheckinNfc_Enabled`, `Priority_CheckinGeofencePrompt_Enabled`, `Priority_CheckinStaffInitiated_Enabled`, `Priority_StaffAssistedOnboarding_Enabled` — bool default theo D-TGL3.

## 5.4. Session metadata additive

`PriorityVisitSession.CheckInSource` nullable string(20) — `qr`/`nfc`/`geofence-prompt`/`booking-auto`/`staff` — analytics phân biệt entry point (hiện `Method` enum không đủ granular: NFC và QR cùng method Qr).

---

# 6. API & UI — DELTA

## 6.1. SystemAdmin surface (global)

`GET/PUT /api/admin/priority/mechanisms` — global toggles + plan catalog CRUD. UI: trang mới `/admin/priority-mechanisms` trong ShopERP SystemAdmin area (theo precedent `ValcnFeatures.razor` — `[Authorize(Policy = "SystemAdmin")]`, IFeatureFlagService pattern).

## 6.2. Tenant owner surface

Mở rộng trang priority settings hiện có của owner: section "Cơ chế check-in" 4 toggle + "Onboarding" 1 toggle. Tenant toggle của mechanism global-OFF hiển thị disabled + tooltip "Tính năng tạm khóa bởi quản trị nền tảng".

## 6.3. Staff surface (ShopERP counter)

- `POST /api/internal/priority/staff-initiated-checkin` (CI-D) — input sđt/member code
- `POST /api/internal/priority/onboarding-links` (ONB-3 sale) — tạo payment link, hiển thị QR cho khách quét
- `POST /api/internal/priority/grants` (ONB-3 grant, owner-only)
- UI: panel trong counter context page hiện có (`CustomerContextPage.razor`)

## 6.4. KhachLink additive

- Banner geofence 1-tap (CI-C) — component trong Store page hiện có
- Catalog vé VIP trong Priority Hub (ONB-2) — reuse `PriorityMembershipCard`, thêm plan picker
- Claim gift code page (ONB-4 — cuối)

## 6.5. Worker mới

`PriorityBookingAutoCheckinWorker` — BackgroundService pattern hiện có, toggle qua `BackgroundServiceToggleService` (precedence `NatsSyncWorker` toggles).

---

# 7. EVENTS — DELTA (NATS outbox hiện có)

| Event | Phát khi | Consumers |
|---|---|---|
| `PriorityVipTicketPurchased` | vé ONB-2 confirm payment | metering, notification, analytics |
| `PriorityMembershipGranted` | ONB-3 grant | audit, notification cho khách |
| `PriorityAutoCheckinFailed` | CI-A worker không tạo được session (race/consent revoked giữa chừng) | ops monitoring — KHÔNG retry storm, chỉ log |

Session events hiện có (`PrioritySessionStarted`…) tái dùng — thêm `CheckInSource` vào payload.

---

# 8. ACCEPTANCE CRITERIA — v2.1

| # | AC |
|---|---|
| AC-2.1.1 | Vé VIP 1 ngày: khách mua qua payment link → webhook confirm → membership active đúng `DurationDays` → hết hạn Expired không grace, không renewal |
| AC-2.1.2 | Staff tạo payment link tại quầy ≤3 thao tác; khách quét trả xong active trong ≤30s |
| AC-2.1.3 | Grant: owner-only, quota enforce, audit row đầy đủ, khách nhận push notification |
| AC-2.1.4 | Booking confirmed + đến cửa sổ giờ → session tự tạo method Booking, khách không thao tác gì; staff inbox thấy session như check-in thường |
| AC-2.1.5 | NFC tap → cùng trải nghiệm QR, session ghi `CheckInSource=nfc` |
| AC-2.1.6 | Geofence prompt chỉ hiện khi: consent Presence + tenant toggle ON + chưa prompt/checkin trong 4h; 1 tap → session method Geofence |
| AC-2.1.7 | Staff-initiated: khách chưa opt-in → từ chối + QR mời; member active → session method Manual + audit |
| AC-2.1.8 | Global OFF bất kỳ mechanism → mechanism chết toàn platform ≤30s (cache TTL), tenant toggle hiển thị disabled |
| AC-2.1.9 | Tenant OFF (mechanism global ON) → tenant đó không dùng mechanism, các tenant khác không ảnh hưởng |
| AC-2.1.10 | Mọi flow revoke consent → session đóng ngay (AC-04 regression guard) |
| AC-2.1.11 | Không PII leak: response staff không chứa customerId/fullName/phone (theo precedent masked display PR2C) |

---

# 9. OPEN QUESTIONS (chốt trước khi implement phase tương ứng)

| # | Câu hỏi | Block phase | Owner |
|---|---|---|---|
| OQ-1 (thừa kế PR3B) | Giá trị membership platform-level + giá monthly/annual? | ONB-1 | Product owner |
| OQ-2 | Giá vé VIP ngắn hạn pilot (đề xuất khởi điểm: day-pass 10-20k)? | ONB-2 | Product owner |
| OQ-3 | Treatment kế toán cho grant (chi phí marketing/promotion)? | ONB-3 grant mode | Kế toán |
| OQ-4 | Quota grant default 10/tenant/tháng có hợp lý pilot? | ONB-3 | Ops |
| OQ-5 | Geofence prompt trong mall/chung cư (nhiều tenant cùng tọa độ) — prompt tenant nào? | CI-C | Tech lead (đề xuất: tenant có distance nhỏ nhất + visit history) |

---

# 10. IMPLEMENTATION ROADMAP — tóm tắt (chi tiết: `docs/AI/plans/priority-onboarding-checkin-plan.md`)

| Phase | Nội dung | Phụ thuộc |
|---|---|---|
| **PR6A** | Toggle architecture (TGL-1/2/3) + admin UI 2 cấp + plan catalog | — foundation, làm đầu |
| **PR6B** | CI-A booking auto check-in + CI-B NFC tracking | PR6A — quick wins, zero consent risk |
| **PR6C** | ONB-2 vé VIP ngắn hạn + ONB-1 flag-on có điều kiện | PR6A + OQ-1/OQ-2 |
| **PR6D** | ONB-3 staff-assisted (sale trước, grant sau OQ-3) | PR6C |
| **PR6E** | CI-C geofence prompt + CI-D staff-initiated | PR6B + OQ-5, pilot per-tenant |
| **PR6F** | ONB-4 gift VIP | cuối — nice-to-have |

Mỗi phase = 1 PR, TDD bắt buộc theo governance, task card chi tiết tại `docs/AI/tasks/vanan_priority/task_pr6*.md` khi kickoff.
