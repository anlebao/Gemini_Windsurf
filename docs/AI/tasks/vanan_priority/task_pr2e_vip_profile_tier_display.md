# TASK CARD PR2E — TENANT VIP PROFILE + RANK SNAPSHOT + VIP DISPLAY

> Status: 🔵 READY (2026-12-15) — SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` (D-VIP1 §3, R5/R6 §1.1, AC-05 §12) · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2+§3 · Depends: **PR2A** (PriorityVisitSession — rank events từ check-in cần session)
> Phạm vi: `TenantVIPProfile` entity (thin — rank snapshot + benefit overrides) + rank computation từ loyalty hiện có + Mission event types mới + VIP display KhachLink Profile / Priority Hub / Staff Inbox + `VIPRankChanged` event + push notification.
>
> **TDD bắt buộc:** viết test T1–T20 (§6) TRƯỚC, xem fail, mới implement.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (SRS D-VIP1 — không tranh luận lại)

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| D-VIP1 | Tenant VIP = **lớp mỏng trên Loyalty hiện có**. KHÔNG tạo ledger mới — ledger gốc vẫn là `LoyaltyRewards`/`LoyaltyPointLedgerService`/`LoyaltyIssuanceRecord` per-tenant (Silo). `TenantVIPProfile` chỉ chứa **rank snapshot + benefit override** | Không đụng Alliance. Không viết ledger logic. Không migrate điểm |
| D-VIP1 | Rank thresholds per-tenant = mở rộng `LoyaltyTenantConfig` (đã per-tenant, `Domain.cs` L3546 — **thực tế chưa version chain**, chỉ `LastChangedAt/By` audit) | Thêm rank thresholds **additive** vào `LoyaltyTenantConfig` + bảng version snapshot riêng nếu cần audit rank-version (xem §3.2 — chọn phương án trong implement theo test) |
| D-VIP1 | Rule engine = `Mission`/`MissionType` hiện có + event types mới (`PriorityCheckIn`, `BookingCompleted` nếu thiếu, `CredentialShared` defer) | **VERIFY:** `MissionType` enum (`Domain.cs` ~L1230) hiện chỉ có `PWAInstall=0, OtpVerify=1, BirthdayEntry=2, FacebookShare=3, TikTokShare=4, Custom=99` — cả `PriorityCheckIn` và `BookingCompleted` đều THIẾU → thêm additive enum values |
| SRS §9/AC-07 | VIP display rank = **per CURRENT tenant only** — TUYỆT ĐỐI không hiển thị global score/tổng điểm xuyên tenant | Mọi API display filter theo tenant context hiện tại; test chứng minh không aggregate cross-tenant |
| SRS §6 | `VIPRankChanged` event qua NATS outbox hiện có + customer notification qua push/`NotificationCenterService` hiện có (R11/R12) | Không xây notification channel mới |
| C1/D-VIP1 | Silo mode là mặc định authoritative cho Priority | Đọc `Customer.LoyaltyPoints` + `CustomerTier` (per-tenant SQLite replica) + `LoyaltyRewards` rows |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify code)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Customer loyalty | `Domain.cs` ~L898-921: `Customer.LoyaltyPoints` (int), `CustomerTier` (string "Bronze"/"Silver"/"Gold"/"Platinum"), `LoyaltyRewards` 1:N per-tenant (unique `(TenantId, CustomerId)` — comment "Loyalty Points Integrity Batch 2") | Rank computation đọc trực tiếp — KHÔNG duplicate điểm vào TenantVIPProfile |
| Loyalty ledger | `3_CoreHub/Services/ILoyaltyPointLedgerService.cs`: `AwardAsync(AwardRequest)`, `SpendAsync`, `RefundAsync`, `RevertOrderAsync(orderId, tenantId, reason)`, `GetAwardedPointsAsync`, `GetBalanceAsync(customerId, tenantId)` — idempotency + reversal đã production | Points awarding cho Mission mới đi qua ledger service này — idempotency kế thừa |
| LoyaltyTenantConfig | `Domain.cs` L3546: 1 row/tenant, `Mode`/`MaxWalletPoints`/budget caps (`MonthlyPointsBudget`/`DailyPointsBudget`/`PerCustomerDailyLimit`/`PerOrderRateCap`), setter validation + `changedBy` audit | Thêm rank threshold fields additive + setter theo cùng shape |
| Mission engine | `Domain.cs` L1143-1238: `Mission` (tenant-scoped, `MissionType`, `PointsReward`, `IsOneTime`, `DailyCap`, `Config` JSON) + `MissionCompletion` (1 record/completion) | Thêm enum values + seed/completion pipeline cho events mới — verify mission completion processor hiện có (ai gọi AwardAsync khi mission complete — tìm trong implement, vd LoyaltyRewardsService/mission service) |
| Refund reversal | `RefundOrchestrationService` + `LoyaltyIssuanceRecord` reversal đã có — refund order → điểm bị reverse tự động | Rank recompute khi reversal xảy ra — test T12 |
| Visit/check-in | `StoreVisitEvent` + `POST /api/customer-context/me/check-in` (`CustomerContextController.cs:261`) + `Booking.CheckIn()` | Hook mission events vào các flow hiện có này + `PriorityVisitSession` events từ PR2A |
| Notification | `PushNotificationService` + `NotificationCenterService` + `NotificationsHub` | Rank up → notify khách qua cả 2 kênh |

---

## 3. DATA MODEL — ADDITIVE ONLY

### 3.1. Entity mới `TenantVIPProfile` (`1_Shared/Domain.cs`)

```
public class TenantVIPProfile : BaseEntity, IMustHaveTenant
```

| Field | Type | Ghi chú |
|---|---|---|
| `TenantVIPProfileId` | VO | single-identity pattern (ctor `Id = …Value`, EF Ignore VO) |
| `CustomerId` | Guid | reference `Customer.Id` — **per-tenant scope, không global aggregate** |
| `CurrentRank` | enum/string `VIPRank { None, Silver, Gold, Platinum }` — **chuẩn hoá với CustomerTier string hiện có trước khi quyết** (OQ-1). Snapshot — recompute khi có event | Snapshot có thể stale → luôn kèm `RankComputedAt` |
| `RankComputedAt` | DateTime | thời điểm snapshot |
| `RankConfigVersion` | int/string? | version cấu hình threshold đã áp — bằng chứng "rank đúng rule version" (AC-05) |
| `BenefitOverridesJson` | string? | JSON benefit override per-tenant (owner shop set — vd ưu tiên chỗ ngồi, quà chào mừng). Null = dùng benefit mặc định theo rank. Max 4KB, validate JSON |
| `LastMissionEventAt` | DateTime? | chống replay recompute |
| Unique | `(TenantId, CustomerId)` | 1 profile/customer/tenant |

**Không chứa:** điểm (đọc từ loyalty), lịch sử điểm (ledger hiện có), global rank (cấm theo SRS).

### 3.2. Mở rộng `LoyaltyTenantConfig` (additive nullable)

| Field | Type | Ghi chú |
|---|---|---|
| `RankSilverThreshold` / `RankGoldThreshold` / `RankPlatinumThreshold` | int? | điểm tối thiểu đạt hạng. Null = không dùng rank priority (tenant chưa opt-in) |
| `RankConfigVersion` | int | tăng mỗi lần đổi thresholds — snapshot vào `TenantVIPProfile.RankConfigVersion` |
| Setter `SetRankThresholds(int? silver, int? gold, int? platinum, string changedBy)` | validation: thứ tự tăng dần nghiêm ngặt Silver < Gold < Platinum, không âm | throw ArgumentException nếu vi phạm |

### 3.3. Mission events mới (additive)

- Enum `MissionType`: thêm `PriorityCheckIn = 5`, `BookingCompleted = 6` — giá trị số mới, không đổi giá trị cũ (DB compat).
- Completion hooks:
  - `PriorityCheckInCompleted` event (PR2A phát) → consumer check mission config tenant → `AwardAsync` qua ledger service với idempotency key `mission-{missionId}-{customerId}-{sessionId}`.
  - `BookingCompleted` — verify event hiện có (`Booking.Completed` lifecycle — SRS §6 nói "Tái dùng nguyên vẹn: BookingCompleted … đã flow") → hook consumer tương tự, key `mission-{missionId}-{customerId}-{bookingId}`.
- **Idempotency:** MissionCompletion unique guard + ledger idempotency kế thừa — event replay không double-count (T9/T10).

### 3.4. Migration
ADD TABLE `TenantVIPProfiles` + ADD COLUMN nullable trên `LoyaltyTenantConfigs` (cả PG + SQLite parity). Zero ALTER/DROP/backfill.

---

## 4. IMPLEMENTATION

### 4.1. Rank computation service — `3_CoreHub/Services/Priority/TenantVIPProfileService.cs` (mới)
```
RecomputeRankAsync(tenantId, customerId) → 
  đọc LoyaltyPoints hiện tại (per-tenant) + thresholds từ LoyaltyTenantConfig
  → rank mới; nếu khác snapshot → update TenantVIPProfile + phát VIPRankChanged event (outbox)
GetVIPDisplayAsync(tenantId, customerId) → { rank, points (từ loyalty, không snapshot), benefits, rankComputedAt }
```
- **Pure recompute:** rank luôn derive từ điểm hiện tại + config version hiện tại — không increment logic. Recompute triggers: mission completion, refund reversal, order points award, manual owner refresh.
- Tenant chưa cấu hình thresholds → rank = null/None → display ẩn rank (không crash).

### 4.2. Mission consumers — ShopERP (tenant-scoped, đúng ranh giới)
- Hook vào `DataSyncSubscriber`/consumer NATS hiện có hoặc in-proc event từ check-in/booking completion — **verify trong implement: pattern nào ShopERP đang dùng để xử lý mission completion hiện tại (PWAInstall etc.) thì đi theo pattern đó** — không phát minh pipeline mới.

### 4.3. VIP Display
1. **KhachLink Profile** — section rank: tên hạng + điểm hiện tại + progress đến hạng kế + benefits. Chỉ khi tenant hiện tại có config. Data qua `GET /tenants/{id}/vip/me` (SRS §5.3 — implement ShopERP host, public qua YARP `/shoperp/` precedent BC2).
2. **Priority Hub `/priority`** (PR2C — card này chỉ cung cấp API + component nhỏ `VIPRankBadge` UI Platform): badge hạng trên thẻ thành viên số. Nếu PR2C chưa merge, component đặt sẵn trong `VanAn.UI.Platform` module area nhưng chưa wire.
3. **Staff Inbox** (PR2B surface — card này chỉ thêm field rank vào payload mini-profile): staff thấy rank của khách **tại tenant mình** — server-side enforcement, mini-profile chỉ gồm phần sharing grant cho phép (PR2B chịu trách nhiệm grant; card này thêm `vipRank` vào response nếu PR2B đã có, hoặc để integration note nếu chưa).

### 4.4. VIPRankChanged notification
- Outbox event `VIPRankChanged` (subject theo convention `vanan.*` hiện có — verify naming trong `OutboxMessage.cs`/NatsEventPublisher).
- Consumer → `NotificationCenterService` in-app + `PushNotificationService` — nội dung tiếng Việt: "Chúc mừng! Bạn vừa đạt hạng {rank} tại {tenantName}".
- KHÔNG notify khi rank giảm do refund (tránh negative UX) — nhưng vẫn cập nhật snapshot. (OQ-2 nếu owner muốn khác)

---

## 5. REGRESSION GUARDS (master plan §2)

1. Flag `Priority_Enabled` OFF → không recompute, không display, không mission award mới — loyalty flow hiện tại byte-identical. **Regression test T17.**
2. Tenant không cấu hình rank thresholds → mọi behavior loyalty hiện tại không đổi (T18).
3. Tenant isolation: rank tenant A không lộ qua API tenant B — AC-02 (T15).
4. Ledger không thay đổi — revert order reversal hiện có vẫn đúng như trước (T12 verify both: reversal hiện có + rank recompute).
5. Enum additive — mission cũ không ảnh hưởng.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Project: `VanAn.Core.Tests` (service/ledger — SQLite thật `Mode=Memory;Cache=Shared`) + `VanAn.ShopERP.Tests` (endpoint + bUnit).

| # | Test |
|---|---|
| T1 | `LoyaltyTenantConfig.SetRankThresholds` validation: Silver ≥ Gold → throw; âm → throw; hợp lệ → version+1 |
| T2 | RecomputeRank: điểm dưới Silver → None; đúng ngưỡng Silver → Silver; giữa Gold/Platinum → Gold |
| T3 | Rank theo đúng config version: thresholds v1 (Silver=100) → điểm 120 rank Silver; đổi v2 (Silver=200) → recompute → rank None (không retroactive protect — rank luôn theo config hiện tại, `RankConfigVersion` snapshot bằng chứng) |
| T4 | Rank up → `TenantVIPProfile` snapshot cập nhật + `VIPRankChanged` outbox event đúng payload (customerId, tenantId, oldRank, newRank) |
| T5 | Rank không đổi khi recompute → KHÔNG event duplicate |
| T6 | Mission `PriorityCheckIn`: tenant có mission active → check-in event → points award đúng `PointsReward`; tenant không config mission → no-op |
| T7 | Mission `BookingCompleted`: booking completed → award đúng |
| T8 | Mission DailyCap: cap=1 → completion thứ 2 cùng ngày không award |
| T9 | **Idempotency replay:** cùng check-in event xử lý 2 lần (retry consumer) → điểm chỉ +1 lần (key dedupe) |
| T10 | **Race:** 2 events đồng thời cùng customer (SQLite shared-cache) → không double award, không unique violation crash (xử lý graceful) |
| T11 | IsOneTime mission → completion thứ 2 bất kể ngày → không award |
| T12 | **Refund reversal:** order refund → ledger reversal hiện có chạy → recompute → rank giảm đúng; không exception khi customer chưa có profile |
| T13 | `GET /tenants/{id}/vip/me`: trả rank + điểm + benefits đúng tenant context; customer chưa có profile → rank None (không 500) |
| T14 | API response **không chứa** điểm/rank của tenant khác — assert JSON chỉ có scope tenant hiện tại |
| T15 | Tenant isolation AC-02: token customer tenant A gọi endpoint tenant B → không lộ rank tenant A; cross-tenant aggregate không tồn tại trong response |
| T16 | Benefit overrides: owner set JSON hợp lệ → display trả override; JSON invalid → reject 400; quá 4KB → reject |
| T17 | **Regression flag OFF:** `Priority_Enabled=false` → mission events không award, vip/me trả null-rank, loyalty awarding hiện tại (order points) không đổi — snapshot baseline |
| T18 | **Regression no-config:** tenant không thresholds → loyalty flow cũ byte-identical |
| T19 | bUnit rank display component: render đúng tên hạng/tiến độ; tenant no-config → ẩn section |
| T20 | VIPRankChanged → notification gọi `PushNotificationService`/`NotificationCenterService` đúng nội dung tiếng Việt (mock assert); rank giảm do refund → không push |

E2E (Gate 4): `6_Testing/e2e-tests/priority-vip.spec.ts` — owner set thresholds → khách check-in (mock priority flow) → đủ điểm → profile hiển thị rank mới.

---

## 7. RV 5-LAYER (positive-data asserts)

1. **API:** `GET /shoperp/api/tenants/{pilotId}/vip/me` với customer thật có điểm → assert rank string cụ thể + points số cụ thể khớp DB.
2. **Static assets:** component rank build không lỗi.
3. **Playwright runtime:** KhachLink Profile render section rank, console sạch.
4. **UI flow:** owner đổi thresholds qua admin → customer recompute → rank mới hiển thị.
5. **Manual browser:** kiểm tra notification in-app khi rank up trên pilot thật.

STOP at first failure — `.devin/rules/runtime-verification.md`.

---

## 8. ROLLBACK PLAN

- Flag `Priority_Enabled` OFF → rank display/award dừng ngay; loyalty hiện tại không ảnh hưởng.
- Schema additive nullable → revert code không cần rollback migration.
- Mission events đã award: không thu hồi hàng loạt — nếu bug award sai, dùng reversal entries của ledger hiện có (ops runbook, từng case cụ thể).
- `TenantVIPProfile` là snapshot derive được — worst case xóa rebuild từ loyalty (documented recovery, không phải data mất).

---

## 9. DEPENDENCIES & OPEN QUESTIONS

**Depends:** PR2A (`PriorityVisitSession` + `PriorityCheckInCompleted` event). Nếu PR2A chưa xong: implement T1-T5/T12-T20 trước (rank core không cần session), T6/T9 check-in hook sau — card chia 2 đợt được, ghi nhận khi update status.

| # | Open question |
|---|---|
| OQ-1 | `CustomerTier` hiện là string ("Bronze"/"Silver"/"Gold"/"Platinum") — VIPRank enum mới hay reuse chuỗi tier? **Đề xuất:** reuse tier values hiện có làm rank names để khỏi map 2 hệ — chốt khi bắt đầu implement, verify không conflict với tier logic cũ |
| OQ-2 | Rank giảm (refund) có notify khách không — card chốt KHÔNG; owner confirm? |
| OQ-3 | BookingCompleted event hiện đã flow qua NATS hay chỉ in-proc — verify consumer infrastructure trước khi hook (SRS §6 nói tái dùng được nhưng cần xác nhận subject cụ thể) |
