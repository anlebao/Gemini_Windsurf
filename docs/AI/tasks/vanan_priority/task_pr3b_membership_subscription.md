# TASK CARD PR3B — PRIORITY MEMBERSHIP + SUBSCRIPTION (RECURRING BILLING)

> Status: ✅ IMPLEMENTED + DEPLOYED FLAG-OFF (2026-12-21) — code `49a448e7`/`a0200074`/`44a7750b`, 30/30 tests xanh, PG migration applied demo, RV kill-switch pass (§10). **Thu thật chờ OQ-1/OQ-4.** SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` (M4 §1.3, P2 §1.2, D-BILL §3, §11.2 commercialization) · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2+§3 · Depends: **PR3A** (metering caller + rate-cards priority đã hoạt động)
> Phạm vi: `PriorityMembership` + `PrioritySubscription` entities + renewal job + payment Tingee/VietQR qua pipeline hiện có + hóa đơn VAT qua e-invoice pipeline hiện có + grace period + downgrade + cancel end-of-period + notification trước renewal.
>
> **SRS warning:** "chỉ triển khai sau khi xác định rõ khách nhận giá trị gì từ platform (không phải từ shop)" — **product validation là điều kiện tiên quyết** (OQ-1). Card này spec kỹ thuật đầy đủ nhưng KHÔNG deploy bật thu thật khi product chưa chốt giá trị membership.
>
> **TDD bắt buộc:** viết test T1–T22 (§6) TRƯỚC, xem fail, mới implement.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (SRS D-BILL — không tranh luận lại)

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| D-BILL/M4 | Membership monthly/annual = `PrioritySubscription` entity nhỏ + renewal job — **phần mới duy nhất về billing**; metering đã có prepaid wallet nhưng thiếu subscription lifecycle (P2 gap) | Xây subscription lifecycle riêng trong CoreHub; KHÔNG sửa metering service cho subscription — metering chỉ meter usage, không quản recurring |
| D-BILL | Thanh toán = Tingee/VietQR hiện có — `PaymentGatewayService` (`3_CoreHub/Services/Payments/PaymentGatewayService.cs`: `CreateLinkAsync`, `HandleWebhookAsync` verify+dedupe, `GetPaymentForOrderAsync`) + `TingeeProvider` + `PaymentsWebhookController` | Tái dùng nguyên vẹn — payment link per renewal, webhook confirm. KHÔNG auto-charge (không lưu thẻ/token — không có cơ chế trừ tiền tự động trong hệ hiện tại) |
| D-LEGAL.4 | Hóa đơn VAT đầy đủ cho mọi khoản thu của Vạn An — pipeline e-invoice Viettel hiện có (`3_CoreHub/Services/Providers/EInvoice/`: Viettel/Misa provider + orchestrator + obligation queue) | Membership fee = doanh thu platform Vạn An → hóa đơn VAT qua pipeline hiện có trước khi thu tiền thật |
| SRS §11.3 | Không thu phí quyền riêng tư — xem/sửa/rút consent/xóa dữ liệu miễn phí ở mọi gói | Membership benefits KHÔNG bao giờ gate tính năng privacy |
| SRS §11.3 | Minh bạch phí trước xác nhận | Giá + chu kỳ + ngày renewal hiển thị rõ trước khi subscribe |
| Cancel semantics (chốt trong card) | Cancel = **end-of-period**, KHÔNG hoàn tiền phần chưa dùng (trừ khi pháp luật yêu cầu — xử lý thủ công ops) | `CancelledAt` set, `AutoRenew=false`, hiệu lực giữ đến `CurrentPeriodEnd` |
| Grace period (chốt trong card) | Renewal fail → grace **7 ngày** (configurable per plan trong code constant có tên — không phải per-tenant config GĐ-1) → sau grace: downgrade về free/none | `GraceUntil` = `CurrentPeriodEnd + 7d` |
| Renewal model (chốt trong card) | **Không auto-charge** — renewal = phát payment link mới trước hạn, khách chủ động trả. Đây là reality của Tingee/VietQR flow hiện có (không có stored credential) | Renewal job gửi notification + link; payment confirm → gia hạn kỳ mới |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Payment gateway | `PaymentGatewayService.CreateLinkAsync(...)` L62, `HandleWebhookAsync` L129 (verify+dedupe webhook), `TryHandleUrlValidation` L203, `GetPaymentForOrderAsync` L214, provider config upsert. `GatewayPayment` entity + `PaymentsWebhookController` ở Gateway | Tạo payment link cho subscribe/renewal. **Verify trong implement:** `CreateLinkAsync` hiện gắn order — subscription không phải Order, cần xem signature có tách được reference type không (OQ-3) |
| Tingee provider | `3_CoreHub/Services/Providers/Payments/TingeeProvider.cs` + `IPaymentProvider` | Provider resolution qua `PaymentProviderConfig` hiện có — platform-level config (không phải tenant) cho membership vì Vạn An là bên thu |
| BackgroundService pattern | `3_CoreHub/Services/NatsSyncWorker.cs` L23 `sealed class NatsSyncWorker : BackgroundService` + `LoyaltyBudgetDailyResetJob`/`LoyaltyBudgetMonthlyResetJob` (job định kỳ đã có precedent) | Renewal job theo pattern các job này — host ở đâu xem §4.3 |
| Push/notification | `PushNotificationService` + `NotificationCenterService` + `NotificationsHub` | Notify trước renewal (T-7/T-3/T-1 ngày), renewal success/fail, grace, downgrade |
| E-invoice | `EInvoiceProviderRegistry`/`ViettelEInvoiceProvider` + orchestrator + obligation queue | Verify trong implement cách invoice obligation được enqueue cho order — membership invoice đi theo cùng queue với loại chứng từ dịch vụ phần mềm (OQ-4) |
| Outbox/idempotency | `OutboxMessage` + `ProcessedSyncEvent` dedupe + retry backoff | Subscription state events qua outbox hiện có |
| Metering (sau PR3A) | `priority.membership` serviceCode module-month đã meter | Subscription active → ingest module-month usage đúng pattern PR3A (cross-check không double) |

---

## 3. DATA MODEL — ADDITIVE ONLY (Gateway PG — cross-tenant vì membership là global theo SRS §4.2 "Customer × global membership level")

### 3.1. `PriorityMembership` (`1_Shared/Domain.cs`)

```
public class PriorityMembership : BaseEntity   // KHÔNG IMustHaveTenant — global identity level
```

**⚠️ Tenant-scope decision:** membership là global (Customer × global level — SRS §4.2). Entity global như `LoyaltyGlobalConfig` precedent dùng `base(TenantId.Empty)`. Query platform-level phải có just-in-code comment (master plan §2.7). **Verify với architecture reviewer trước khi merge — đây là exception hiếm.**

| Field | Type | Ghi chú |
|---|---|---|
| `PriorityMembershipId` | VO | single-identity pattern |
| `CustomerId` | Guid | unique — 1 membership active/customer |
| `Level` | enum `PriorityMembershipLevel { Free=0, Premium=1 }` | GĐ-1 chỉ 2 level; mở rộng enum sau |
| `Status` | enum `PriorityMembershipStatus { Active, Grace, Expired, Cancelled }` | Cancelled = đã cancel nhưng có thể còn hiệu lực đến period end — xem state machine §3.3 |
| `StartedAt` / `LastLevelChangedAt` | DateTime | audit |

### 3.2. `PrioritySubscription`

| Field | Type | Ghi chú |
|---|---|---|
| `PrioritySubscriptionId` | VO | single-identity |
| `MembershipId` | Guid | FK logical |
| `CustomerId` | Guid | denormalized cho query trực tiếp + index |
| `Period` | enum `SubscriptionPeriod { Monthly=1, Annual=2 }` | |
| `PriceVnd` | decimal | **snapshot giá tại thời điểm subscribe** — giá catalog không hardcode, owner set qua config (xem §4.1); đổi giá không retroactive |
| `Status` | enum `SubscriptionStatus { Active, PendingPayment, Grace, Expired, Cancelled }` | |
| `CurrentPeriodStart` / `CurrentPeriodEnd` | DateTime | kỳ hiện tại |
| `GraceUntil` | DateTime? | set khi vào grace |
| `AutoRenew` | bool | default true — nhưng "renew" = phát link thanh toán (không auto-charge) |
| `CancelledAt` / `CancelReason` | DateTime?/string? | cancel = end-of-period |
| `NextRenewalPaymentId` | Guid? | link `GatewayPayment` đang chờ cho kỳ tới — dedupe renewal |
| `Version` | int | optimistic concurrency chống race renew/cancel |

### 3.3. State machine (chốt)

```
Active ──(đến hạn, chưa trả)──> Grace ──(quá GraceUntil)──> Expired → membership downgrade Free
  │                                │
  ├──(renewal paid)──> Active (kỳ mới, CurrentPeriod* dịch)
  │                                └──(paid trong grace)──> Active (kỳ mới tính từ period end cũ — không mất ngày)
  └──(cancel)──> Cancelled — hiệu lực vẫn đến CurrentPeriodEnd rồi Expired; KHÔNG phát link renewal mới
PendingPayment = trạng thái subscribe lần đầu chưa trả — TTL 72h (pattern metering topup lazy expiry) → Expired
```

- **Re-subscribe sau Expired:** tạo subscription mới (không revive cái cũ — history append-only giữ nguyên).
- **KHÔNG UPDATE business history:** mọi transition ghi audit; period cũ không bao giờ bị rewrite sau khi đóng.

### 3.4. Migration
ADD TABLE `PriorityMemberships` + `PrioritySubscriptions` (PG Gateway; nếu cần mirror SQLite cho display thì additive tương tự + parity test). Unique partial index: 1 active subscription per membership.

---

## 4. IMPLEMENTATION

### 4.1. Pricing catalog (KHÔNG hardcode)
- Config `PriorityMembership:MonthlyPriceVnd`/`AnnualPriceVnd` trong appsettings/platform config — **giá trị thật owner quyết (OQ-1)**; code đọc config, validate > 0 khi bán thật. Snapshot vào `PriceVnd` lúc subscribe. Test dùng fixture riêng.

### 4.2. Subscription service — `3_CoreHub/Services/Priority/PrioritySubscriptionService.cs`
```
SubscribeAsync(customerId, period) → tạo membership nếu chưa có + subscription PendingPayment + payment link (PaymentGatewayService)
HandlePaymentConfirmedAsync(gatewayPaymentId) — idempotent: webhook dedupe kế thừa + check NextRenewalPaymentId/subscription state → activate/gia hạn
CancelAsync(customerId, reason) → end-of-period semantics
GetMyMembershipAsync(customerId) → display KhachLink
```
- Idempotency: `HandlePaymentConfirmedAsync` theo payment id — replay webhook không gia hạn 2 lần (T8). State guard: chỉ transition hợp lệ.
- Kỳ mới tính từ `max(now, CurrentPeriodEnd cũ)` — trả trong grace không mất ngày (T11).

### 4.3. Renewal job — `PrioritySubscriptionRenewalJob : BackgroundService`
- **Host:** Gateway PG là source of truth cho subscription → job chạy ở Gateway host (verify precedent job nào đang host ở Gateway — nếu chưa có pattern thì host ShopERP system scope là sai vì data PG; OQ-2). Pattern `NatsSyncWorker`/`LoyaltyBudget*Job`: timer loop, batch size nhỏ, catch-per-item, không crash job vì 1 item lỗi.
- Lịch: chạy 1h/lần.
  1. `CurrentPeriodEnd - now ≤ 7d` + chưa có `NextRenewalPaymentId` + AutoRenew + chưa Cancelled → tạo payment link renewal + notify khách (T-7). T-3/T-1: nhắc lại nếu chưa trả (dedupe bằng notification log hoặc `NextRenewalPaymentId` + timestamps — đơn giản: chỉ nhắc tại mốc, track `LastRenewalReminderAt` additive field).
  2. Qua `CurrentPeriodEnd` chưa trả → Status Grace + `GraceUntil` + notify.
  3. Qua `GraceUntil` → Expired + membership downgrade + notify.
- **Renewal idempotency:** unique `NextRenewalPaymentId` + state check trong cùng transaction — job chạy trùng (multi-instance/restart) không tạo 2 payment links (T9/T10).

### 4.4. Payment integration
- Subscribe/renewal đều qua `PaymentGatewayService.CreateLinkAsync` — **verify signature:** nếu bắt buộc orderId thì cần mở rộng cho reference type `priority-subscription` (additive — tham số optional hoặc overload, không phá call-site hiện có). Webhook confirm flow hiện có `PaymentsWebhookController` → `HandleWebhookAsync` đã dedupe — hook subscription handler vào resolution theo reference.
- VietQR manual fallback: nếu tenant-pattern manual confirm áp dụng cho platform payment thì admin confirm endpoint — **đề xuất GĐ-1: chỉ Tingee webhook, manual confirm qua SystemAdmin endpoint có audit** (OQ-3).
- Invoice VAT: sau payment confirmed → enqueue e-invoice obligation theo pipeline hiện có (verify orchestrator interface trong implement). Nội dung: "Phí dịch vụ phần mềm Vạn An Priority — kỳ {tháng/năm}" — buyer là customer cá nhân (hóa đơn bán lẻ) — **OQ-4 về mẫu hóa đơn cần kế toán platform xác nhận**.

### 4.5. Display & gating
- KhachLink Profile/Priority Hub: membership card hiển thị level + hạn + nút gia hạn/hủy. UI Platform components.
- Priority features gate: `Membership.Level == Premium` unlock benefits platform-level (cụ thể benefits = product decision OQ-1 — code chỉ expose `Level` qua API, consumers gate sau).
- **Privacy features KHÔNG BAO GIỜ gate theo level** — test T20 scan/assert.
- Cancel UI: confirm modal nói rõ "vẫn dùng đến hết {CurrentPeriodEnd}, không hoàn tiền phần còn lại".

### 4.6. Metering cross-check
Subscription Active → đúng pattern PR3A ingest `priority.membership` module-month? **CHỐT: KHÔNG** — `priority.membership` ở PR3A là phí TENANT SaaS; subscription ở card này là khách trả platform — hai dòng khác nhau, membership của khách không meter vào ví tenant. Test T21 assert không nhầm.

---

## 5. REGRESSION GUARDS (master plan §2)

1. Khách không subscribe → mọi Priority feature free-tier hiện tại không đổi — regression journey mass-market (SRS §8.5).
2. Payment pipeline hiện có (order checkout) không bị ảnh hưởng — webhook resolution mới chỉ thêm case, không sửa case order.
3. Job OFF (config `PrioritySubscription:RenewalJobEnabled=false` default true sau rollout — có kill switch) → không side effect.
4. Schema additive — không backfill, không ALTER.
5. Membership global entity — architecture test/assert không lọt tenant filter sai.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Project: `VanAn.Core.Tests` (service/job — SQLite thật `Mode=Memory;Cache=Shared` cho unique/race) + bUnit `VanAn.Core.Tests` cho KhachLink components.

| # | Test |
|---|---|
| T1 | Subscribe happy path: membership tạo + subscription PendingPayment + payment link request đúng amount/period; subscribe lần 2 khi đang active → reject rõ ràng |
| T2 | Giá snapshot: subscribe ở giá config X → đổi config giá Y → subscription giữ X; renew kỳ mới áp giá hiện hành (documented behavior) |
| T3 | Payment confirm → Active + period dates đúng (monthly = +1 tháng, annual = +1 năm — edge: ngày 31/1 + 1 tháng theo `AddMonths` chuẩn .NET, documented) |
| T4 | PendingPayment TTL: quá 72h không trả → Expired khi đọc (lazy expiry pattern metering topup) |
| T5 | Cancel: Active → Cancelled + AutoRenew false + vẫn active đến period end; sau period end → Expired; không payment link renewal nào được tạo sau cancel |
| T6 | Cancel idempotent: cancel 2 lần → không lỗi, không đổi state |
| T7 | Re-subscribe sau Expired → subscription MỚI, cái cũ nguyên vẹn (history) |
| T8 | **Payment webhook dedupe:** cùng webhook fire 2 lần → gia hạn đúng 1 kỳ duy nhất (không +2 tháng) |
| T9 | **Renewal idempotency:** job chạy 2 lần liên tiếp → chỉ 1 payment link renewal (`NextRenewalPaymentId` guard) |
| T10 | **Race renew/cancel:** concurrent cancel + job renewal cùng subscription (SQLite shared-cache, 2 tasks) → deterministic: hoặc cancel thắng (không link mới) hoặc link đã tạo nhưng không charge thêm — không corrupt state, Version optimistic concurrency respected |
| T11 | **Grace:** quá hạn chưa trả → Grace + GraceUntil +7d; trả trong grace → Active, kỳ mới tính từ period end cũ (không mất ngày); quá grace → Expired + membership downgrade |
| T12 | Downgrade: membership level về Free, `LastLevelChangedAt` cập nhật, event outbox phát |
| T13 | Notification T-7/T-3/T-1: job tạo đúng reminder mỗi mốc 1 lần (dedupe — chạy lại job không spam); payment pending mới nhắc, đã trả không nhắc |
| T14 | Notification nội dung tiếng Việt đúng: tên gói, số tiền, hạn, link thanh toán |
| T15 | Webhook sai reference/unknown payment → handler bỏ qua gracefully (không 500 — pattern webhook hiện có) |
| T16 | API `GET my membership`: customer token đúng → đúng data của mình; customer khác → không lộ (isolation — dù global entity vẫn per-customer scoped) |
| T17 | Anonymous/expired token → 401 pattern hiện có |
| T18 | Regression: order payment webhook flow (Tingee order hiện có) vẫn xử lý đúng sau khi thêm subscription case — integration test pattern `PaymentGatewayTests` hiện có mở rộng |
| T19 | Job kill-switch OFF → zero payment links/notifications tạo ra |
| T20 | **Privacy never gated:** scan/assert privacy endpoints (`/privacy/*` PR1C) không check membership level — test đi qua privacy controller không có dependency membership |
| T21 | **Không meter nhầm:** subscription activate → không ingest `priority.membership` (đó là tenant SaaS code) — mock IMeteringClient assert never với key tenant-module-month |
| T22 | bUnit: membership card render level/hạn; cancel modal hiển thị đúng end-of-period date; nút gia hạn ẩn khi đã có pending payment |

E2E (Gate 4): `priority-membership.spec.ts` — subscribe → mock payment confirm → active → cancel → vẫn active đến hết kỳ hiển thị đúng.

---

## 7. RV 5-LAYER (positive-data asserts)

1. **API:** subscribe customer test trên staging → payment link thật tạo ra (assert link URL hợp lệ + amount đúng config) — có thể dùng payment nhỏ thật 1.000đ nếu Tingee sandbox không có.
2. **Static assets:** membership UI render.
3. **Playwright runtime:** profile page membership section, console sạch.
4. **UI flow:** cancel qua UI → API xác nhận `CancelledAt` set + `CurrentPeriodEnd` hiển thị đúng ngày cụ thể.
5. **Manual browser:** verify notification renewal reminder trên pilot sau khi seed subscription sắp hết hạn.

STOP at first failure — `.devin/rules/runtime-verification.md`. RV thu tiền thật CHỈ sau khi OQ-1/OQ-4 chốt.

---

## 8. ROLLBACK PLAN

- Config `PrioritySubscription:Enabled=false` → subscribe endpoint 404/disabled, job không chạy, membership display ẩn. Subscription đang active vẫn honored đến hết kỳ (đã thu tiền).
- Schema additive — revert code không rollback migration.
- Payment webhook subscription case có bug → disable case handler, xử lý confirm thủ công bằng admin endpoint (có audit) cho các payment bị kẹt.
- Hoàn tiền ngoại lệ (pháp luật yêu cầu): ops manual qua Tingee dashboard + ghi reversal note — không có code auto-refund GĐ-1.
- Hóa đơn đã phát hành không rollback được — điều chỉnh theo quy trình e-invoice hiện có.

---

## 9. DEPENDENCIES & OPEN QUESTIONS

**Depends:** PR3A. Đọc trước implement: `PaymentGatewayService.cs` full, `PaymentsWebhookController.cs`, `NatsSyncWorker.cs`, e-invoice orchestrator, `.devin/rules/metering.md` §3 (topup lazy expiry pattern).

| # | Open question — BLOCKING trước khi bật thu thật |
|---|---|
| OQ-1 | **Product validation (SRS yêu cầu):** khách nhận giá trị gì từ membership platform-level (không phải từ shop)? Giá monthly/annual cụ thể? — chưa chốt thì chỉ deploy code với flag OFF |
| OQ-2 | ✅ RESOLVED 12-21: host ở **Gateway** — precedent `LoyaltyBudgetMonthlyResetJob` cùng CoreHub, `IBackgroundServiceToggleService` runtime toggle + config `PrioritySubscription:RenewalJobEnabled` |
| OQ-3 | ✅ RESOLVED 12-21: `GatewayPayment` mở rộng additive `ReferenceType`/`ReferenceId` + `CreateForSubscription`; `CreateSubscriptionLinkAsync` dùng platform-level `PaymentProviderConfig` (TenantId.Empty); webhook branch theo `IsSubscriptionPayment` → `ConfirmPaymentAsync`; manual confirm path KHÔNG cần GĐ-1 (Tingee webhook đủ) |
| OQ-4 | Mẫu hóa đơn VAT cho membership (bán lẻ cá nhân vs B2B) — kế toán platform xác nhận trước khi thu thật (D-LEGAL.4). **Hook sẵn:** `EmitPaidAsync` enqueue `PrioritySubscriptionPaid` outbox event — consumer e-invoice nối vào đây khi OQ-4 chốt |
| OQ-5 | Grace 7 ngày + nhắc T-7/T-3/T-1 — owner confirm hay muốn khác? (config `PriorityMembership:GraceDays`/`ReminderOffsetsDays` — đổi được không cần code) |

---

## 10. IMPLEMENTATION RESULTS (2026-12-21)

### Files delivered
- `1_Shared/Domain.cs` — `PriorityMembership` + `PrioritySubscription` + enums (`Level`/`MembershipStatus`/`SubscriptionPeriod`/`SubscriptionStatus`) ~L7726; `GatewayPayment` + `ReferenceType`/`ReferenceId`/`CreateForSubscription`/`IsSubscriptionPayment`; `OutboxMessage.EventTypes` + `PrioritySubscriptionPaid`/`PriorityMembershipChanged`
- `3_CoreHub/Infrastructure/Configurations/PrioritySubscriptionConfiguration.cs` + `PaymentGatewayConfiguration.cs` (ReferenceType max 40, ReferenceId index); `IVanAnDbContext`/`VanAnDbContext` DbSets; `ShopERPDbContext` DbSets + `Ignore` (PG-only — no SQLite migration)
- `3_CoreHub/Services/Priority/PrioritySubscriptionService.cs` — subscribe (pending dedupe T1c, re-subscribe expired → new row), `HandlePaymentConfirmedAsync` (idempotent, pending→Activate / active-grace-cancelled→Renew nối từ `CurrentPeriodEnd` cũ), `CancelAsync` end-of-period, `GetMyMembershipAsync` lazy-expiry; emit `PrioritySubscriptionPaid` + `PriorityMembershipChanged` qua `IOutboxRepository`
- `3_CoreHub/Services/Priority/PrioritySubscriptionRenewalService.cs` + `PrioritySubscriptionRenewalJob.cs` — hourly cycle: pending TTL sweep → cancelled-past-end expire → grace expire+downgrade+notify → active quá hạn → Grace+GraceUntil+notify → AutoRenew: link (PendingGatewayPaymentId guard) + reminders T-7/T-3/T-1 dedupe `priority-renewal-d{N}-{yyyyMMdd}`; kill switches `PrioritySubscription:RenewalJobEnabled` + toggle service
- `3_CoreHub/Services/Payments/PaymentGatewayService.cs` — `CreateSubscriptionLinkAsync` (platform `PaymentProviderConfig` TenantId.Empty) + webhook branch `IsSubscriptionPayment` → `IPrioritySubscriptionService.ConfirmPaymentAsync` (order path untouched)
- `2_Gateway/Controllers/PriorityMembershipController.cs` — `GET me` / `POST subscribe` / `POST cancel`, X-Customer-Token boundary, `priority-write` rate limit, flag-off → 404/503 `membership_disabled`; DI Program.cs
- `5_WebApps/KhachLink/` — `Components/PriorityMembershipCard.razor` (level/hạn/pay-pending/subscribe/cancel modal end-of-period text) + `Services/Http/PriorityMembershipHttpService.cs` + nhúng `Pages/PriorityHub.razor` (cả nhánh eligible lẫn acquisition)
- `docker-compose.gateway.yml` + `deploy/demo/docker-compose.demo.yml` — `PrioritySubscription__Enabled`/`RenewalJobEnabled` env, **default `false`** (OQ-1)

### Migration
`20261221035703_AddPrioritySubscription` — additive: `PriorityMemberships` (unique CustomerId), `PrioritySubscriptions` (partial unique MembershipId WHERE Status IN 0,1,2), `GatewayPayments` + `ReferenceType`/`ReferenceId` + index. Applied demo PG 12-21.

### Test status — 30/30 xanh
- `PrioritySubscriptionTests` **25/25**: T1a–T19b — subscribe/pending-dedupe/reject/re-subscribe, price snapshot, activate period monthly+annual, lazy expiry 72h, cancel end-of-period + idempotent, webhook replay no double-extend, job idempotent link, cancel→no-link, grace→paid keeps days (kỳ nối `CurrentPeriodEnd`), grace→expired→downgrade+outbox event, reminders dedupe T-7/T-3/T-1, VN content, unknown payment graceful, customer isolation, both kill-switches, privacy-never-gated scan, no-`priority.membership`-ingest assert
- `PriorityMembershipCardTests` (bUnit) **5/5**: T22 render level/hạn, cancel modal end-of-period date, pending-payment hides renew, free→subscribe CTA, null→fail-open
- Regression: `Priority|PaymentGateway` suites **340/340** xanh
- E2E spec `priority-membership.spec.ts` — dev-token gated, self-skip ngoài RV window

### Bugs found & fixed in-session
1. `Renew()` tính kỳ mới `max(now, oldEnd)` → mất grace days → sửa nối từ `CurrentPeriodEnd` cũ (card T11 literal)
2. `ShopERPDbContext` thiếu `DbSet` impl cho `IVanAnDbContext` member mới (CS0535) → DbSet + `Ignore` PG-only precedent
3. `PriorityMembershipCard` thiếu `@using Composite` → RZ10012 `VanAnModal` render raw markup (bUnit pass giả) → `44a7750b`
4. Kill-switch key lệch card (`PriorityMembership:Enabled` → `PrioritySubscription:Enabled`) + `me` chưa ẩn khi flag off → controller check trả 404
5. `PriorityMembershipController` rate-limit policy `priority-sensitive` không tồn tại → `priority-write` (precedent `PriorityOnboardingController`)

### RV demo 12-21 (flag OFF per OQ-1)
| Check | Result |
|---|---|
| Migration applied | `PriorityMemberships`/`PrioritySubscriptions` + `ReferenceType`/`ReferenceId` cols ✓ |
| `PrioritySubscription__Enabled=false` env | ✓ (compose scp'ed — host `/home/vanan/repo` KHÔNG phải git checkout, phải scp file) |
| `GET me` + customer token | **404** `membership_disabled` ✓ |
| `POST subscribe` | **503** `membership_disabled` ✓ |
| No token | reject ✓ |
| dev-token window | open/close đúng governance — log `task_card_04_dev_otp_gate.md` |

### Go-live checklist (khi OQ-1/OQ-4 chốt)
1. Set giá `PriorityMembership:MonthlyPriceVnd`/`AnnualPriceVnd` (appsettings gateway + prod compose env)
2. Seed `PaymentProviderConfig` row `TenantId.Empty` (platform Tingee config — Vạn An là payee)
3. `PRIORITY_SUBSCRIPTION_ENABLED=true` + `PRIORITY_SUBSCRIPTION_JOB_ENABLED=true` trong `.env` (prod + demo)
4. E-invoice consumer subscribe `PrioritySubscriptionPaid` outbox event (hook `EmitPaidAsync` đã sẵn)
5. RV §7 đầy đủ: subscribe → link thật → webhook → active → cancel UI → reminder notification
