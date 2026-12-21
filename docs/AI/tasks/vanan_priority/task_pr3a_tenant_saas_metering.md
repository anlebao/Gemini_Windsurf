# TASK CARD PR3A — TENANT SAAS BILLING CHO PRIORITY QUA VANAN-METERING

> Status: ✅ DONE (2026-12-21) — implemented + deployed + RV pass trên demo (2 sync/preview bugs fixed: 66631f32, ab7de6b4). SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` (D-BILL §3, §11.2 commercialization) · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2+§3 · Metering rules `.devin/rules/metering.md` (**BẮT BUỘC đọc full trước khi implement**) · Depends: **PR2D** (phụ thu checkout đã chạy — metering chỉ đo usage phí nền tảng, tách bạch dòng tiền)
> Phạm vi: scoped rate-cards `priority.starter/business/premium` + `priority.platform` + metering caller `priority` bootstrap + usage ingest cho priority usage + enforcement MeterOnly vs Deny + admin UI review flow + **kế-toán-trưởng checklist workflow** (blocking gate bật thu phí thật).
>
> **TDD bắt buộc:** viết test T1–T18 (§6) TRƯỚC, xem fail, mới implement.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (SRS + metering.md — không tranh luận lại)

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| D-BILL | Tenant SaaS fee = metering scoped rate-cards (Tenant > TenantType > Status > Global) — **sẵn sàng kỹ thuật ngay** | Chỉ seed rate-cards + ingest events, KHÔNG xây billing mới |
| D-BILL + D-FEE.2.5 | `priority.platform` fee = Vạn An xuất hóa đơn dịch vụ phần mềm cho tenant — **quan hệ B2B tách bạch hoàn toàn khỏi dòng tiền khách→shop**. KHÔNG bao giờ cấu trúc Vạn An thu trực tiếp từ khách rồi chia lại shop | Phụ thu VIP trên order (PR2D) KHÔNG qua metering — hai dòng tiền tuyệt đối tách |
| metering.md §2 | Ingest: `POST /v1/usage/events` + `Idempotency-Key` bắt buộc — dedupe `(CallerId,Key)` unique → replay trả event cũ, không deduct 2 lần. Batch `POST /v1/usage/events:batch` (bare JSON array ≤500) | Idempotency key format mới cho caller priority — xem §4.2 |
| metering.md §5 | Client per-host KHÔNG shared DLL — `IMeteringClient` (`1_Shared/Domain/Common/IMeteringClient.cs`) có sẵn `RecordUsageAsync`/`CheckBalanceAsync`/`MeteringDenyGuard`. **Fail-open G9:** transport lỗi → null → allow, KHÔNG BAO GIỜ block nghiệp vụ khách khi metering lỗi | Master plan §2.11: caller mới `priority` fail-open — priority check-in KHÔNG BAO GIỜ bị chặn vì metering down |
| metering.md §7 | Caller seed qua env `Metering__BootstrapCallers` — list `id:key` phân cách **`;`** (dấu `,` KHÔNG hoạt động). Callers hiện có: `shoperp-a`, `gateway`, `directory`, `sysadmin` | Thêm caller `priority` vào env secret `METERING_CALLERS` — ops task, KHÔNG hardcode key trong repo |
| metering.md §3 | Check API resolve rate ở `nowUtc`; ingest resolve ở `occurredAtUtc`. Deduct tại ingest trong cùng transaction; unpriced → no deduct | Rate-cards phải tồn tại TRƯỚC khi ingest events thật — deploy ordering |
| metering.md §6 | Admin UI ShopERP `/admin/metering/rate-cards` + `/admin/metering/topups` đã có (policy SystemAdmin + guard 2 lớp). Deny UX `<MeteringDenyGate ServiceCode="…">`; tenant wallet page `/wallet/phi-nen-tang` | Priority admin review flow đi theo pattern này — không xây UI framework mới |
| D-FEE.2 note | **Kế-toán-trưởng checklist:** trước khi thu phí thật, owner tenant xác nhận cách trình bày phụ thu trên hóa đơn với kế toán trưởng/đại lý thuế của họ. Đây là checklist vận hành, không phải rào cản triển khai | Implement như onboarding flag trên `TenantPriorityConfig` (`AccountantConfirmedAt/By` — đã thêm ở PR2D) + **blocking logic**: fee chỉ thu thật khi confirmed |
| Issue #197 | Scoped rate resolution dùng `MeteringTenantAttributes` (TenantType/TenantStatus headers) qua `IMeteringTenantAttributeResolver` per-host | Ingest priority usage truyền attributes — rate scoped resolve đúng |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| IMeteringClient contract | `1_Shared/Domain/Common/IMeteringClient.cs`: `RecordUsageAsync(MeteringUsageEvent, attributes)`, `CheckBalanceAsync(tenantId, serviceCode, attrs)` trả `MeteringBalanceCheck(Balance, Required, Deny, AlertLevel?)`; `MeteringDeniedException` + `MeteringDenyGuard.CheckOrThrowAsync` — HTTP 402 mapping tại API layer | Tái dùng nguyên vẹn — chỉ thêm serviceCode mới |
| MeteringUsageEvent | record với `ServiceCode`, `Quantity`, `Unit`, `IdempotencyKey` REQUIRED, `TaskRef`, `MetadataJson` (<4KB). ServiceCode examples hiện có: `"store.visit"`, `"chat.message"`, `"feature.booking"`, `"feature.loyalty"` | Thêm serviceCodes `priority.checkin`, `priority.concierge`, `priority.membership` (xem §3) |
| Deny enforcement precedent | `MeteringDenyGuard` + `<MeteringDenyGate>` UI + `MeteringWalletBanner` poll 60s trong MainLayout | Quyết định MeterOnly vs Deny per serviceCode — §3 |
| Admin UI pattern | `5_WebApps/ShopERP/Components/Pages/Admin/MeteringRateCards.razor` + `MeteringTopups.razor` + `MeteringPackages.razor` — policy SystemAdmin, `_isSystemAdmin` guard 2 lớp, `MeteringRateCardApiClient` caller `sysadmin` throw lỗi thật cho UI | Priority admin pages reuse cùng pattern + client |
| Rate card versioning | append-only chain, PATCH tạo version mới; dedupe key pre-PG format `feature:{code}:{tenant}:{yyyy-MM}` monthly, `booking:{id}` | Dedupe key priority: xem §4.2 |
| Accountant checklist base | `TenantPriorityConfig.AccountantConfirmedAt/By` (PR2D §3.1) | Blocking gate — §4.4 |

---

## 3. SERVICE CODES & RATE-CARD DESIGN (chốt trong card — implementer không tự ý đổi)

| ServiceCode | Unit | Nội dung | Enforcement (chốt) | Lý do |
|---|---|---|---|---|
| `priority.checkin` | `checkin` | mỗi priority check-in validated (PR2A) | **MeterOnly** | check-in là core UX — không chặn khách vì ví tenant cạn (edge-cell resilience); tenant nhận cảnh báo banner |
| `priority.concierge` | `message`/`call` | concierge chat/call trong priority flow (voice đã metering-gated sẵn — reuse `chat.message`/voice codes hiện có nếu khớp, CHỈ thêm code mới nếu cần tách rate — **verify trong implement trước khi thêm**) | MeterOnly GĐ-1, Deny sau owner quyết | tránh chặn dịch vụ khách VIP đang dùng |
| `priority.membership` | `module-month` | tenant SaaS gói Priority (starter/business/premium) — dedupe monthly | **Deny được phép** (feature access, không phải real-time UX) — qua `MeteringDenyGate` trên admin/config pages | module-month là pattern sẵn (`feature.*` precedent) |
| `priority.platform` | rate % / flat theo rate-card | phí nền tảng Vạn An thu tenant (D-FEE.2.5) — nếu áp dụng | MeterOnly (báo cáo doanh thu platform) | hóa đơn VAT B2B xuất từ ledger report |

**Rate-cards seed (scoped):** `priority.starter` / `priority.business` / `priority.premium` = catalog gói — implement bằng scoped rate-cards Tenant-scoped override per tenant khi onboard (Global default + Tenant override khi có deal riêng). Mức giá cụ thể = **quyết định kinh doanh của owner — KHÔNG hardcode trong code**, seed qua admin UI/ops với audit. Test dùng giá trị fixture riêng, không phải giá thật.

---

## 4. IMPLEMENTATION

### 4.1. Caller `priority` bootstrap (ops + config — KHÔNG code mới trong metering service nếu caller generic đã hỗ trợ)
1. **Verify trước:** metering caller là generic bootstrap — thêm caller chỉ là env config. Nếu đúng (đọc `8_Metering/vanan-metering` Program.cs caller seeding), KHÔNG sửa metering service.
2. Secret `METERING_CALLERS` thêm entry `priority:<key>` — qua GH secrets + deploy job (cd-multivps.yml pattern hiện có — đọc `.devin/rules/cd-deployment.md` trước khi đụng workflow). KHÔNG in giá trị key ra log/chat.
3. ShopERP/Gateway env: quyết định host nào ingest — **CHỐT: ingest từ ShopERP (tenant-scoped events: check-in xảy ra ở edge) dùng caller `shoperp-a` hiện có HOẶC caller `priority` mới?** Chọn: caller `priority` cho mọi priority usage để report tách bạch — env `Metering__PriorityCallerId/Key` thêm vào host env. (OQ-1 nếu ops muốn đơn giản dùng caller sẵn có — xác nhận với owner)

### 4.2. Usage ingest
- `PriorityUsageMeteringService` (mới, `3_CoreHub/Services/Priority/`) — wrap `IMeteringClient`, fail-open tuyệt đối (nuốt mọi exception — G9), fire-and-forget sau khi nghiệp vụ xong (KHÔNG nằm trong transaction checkout/check-in).
- Idempotency key formats (deterministic — replay an toàn):
  - check-in: `priority:checkin:{sessionId}` (1 lần/session)
  - concierge: `priority:concierge:{conversationId}:{yyyy-MM-dd}` hoặc reuse key hiện có nếu đi qua chat metering sẵn — **verify không double-meter khi voice/chat đã metered** (T9)
  - module-month: `priority:membership:{tenantId}:{yyyy-MM}` (pattern pre-PG monthly sẵn)
  - platform fee: `priority:platform:{tenantId}:{yyyy-MM}` — quantity tính từ usage tổng hợp cuối kỳ (job nhỏ) hoặc per-event; **đề xuất GĐ-1: monthly job tính từ check-in volume** — implement `PriorityPlatformFeeMonthlyJob` theo pattern `LoyaltyBudgetMonthlyResetJob` (BackgroundService đã có).
- Batch ingest cho backfill/burst: `RecordUsageBatchAsync` ≤500.

### 4.3. Enforcement
- `priority.membership` Deny: wrap `<MeteringDenyGate ServiceCode="priority.membership">` quanh trang `/settings/priority` + Priority admin features trong ShopERP; server-side `MeteringDenyGuard.CheckOrThrowAsync` trên config mutation endpoints → HTTP 402 pattern hiện có.
- `priority.checkin`/`concierge`: MeterOnly — chỉ ingest + banner cảnh báo ví (`MeteringWalletBanner` đã có sẵn, không cần thêm).
- Tenant muốn tắt priority vì hết credit: owner tự tắt opt-in — platform không auto-disable ở GĐ-1 (OQ-2).

### 4.4. Kế-toán-trưởng checklist workflow (D-FEE.2 note — BLOCKING GATE)
1. `TenantPriorityConfig.AccountantConfirmedAt/By` (đã có từ PR2D).
2. **Blocking logic trong fee computation (PR2D service):** `ComputeFeeAsync` trả fee CHỈ KHI `AccountantConfirmedAt != null`; chưa confirm → fee null (checkout không thu phụ thu) + admin UI hiển thị cảnh báo vàng "Chưa thu được phí — cần xác nhận kế toán trưởng". **Implement trong card này** vì PR2D cho phép thu ngay — card này siết gate. Nếu PR2D đã deploy production có tenant đang thu → migration note: tenant đang thu được coi như cần confirm retroactively trong onboarding (ops checklist, không auto-flag).
3. UI ShopERP `/settings/priority`: section checklist gồm — checkbox xác nhận + tên người xác nhận + ngày + link download "Hướng dẫn trình bày phụ thu trên hóa đơn" (PDF/markdown tĩnh trong docs — content owner cung cấp, placeholder link trong GĐ-1). Confirm 2 bước giống fee config.
4. Audit log mọi confirm/unconfirm.

### 4.5. Admin review flow (ShopERP `/admin/metering/*` pattern)
- Không xây trang mới nếu không cần: rate-cards `priority.*` quản lý qua `/admin/metering/rate-cards` hiện có (serviceCode là data). **Chỉ thêm** filter/nhóm hiển thị nếu UI hiện tại quá tải — verify trước.
- Tenant-facing usage report: mở rộng `/wallet/phi-nen-tang` hoặc trang priority settings hiển thị usage tháng của `priority.*` codes — ledger query qua `MeteringApiClient` hiện có (`/v1/wallets/{t}/ledger`).

### 4.6. NavMenu/Sitemap/E2E cho mọi trang mới (Gate 4) — hard rule.

---

## 5. REGRESSION GUARDS (master plan §2)

1. Metering down/unconfigured → priority check-in/concierge/config flow hoạt động bình thường (fail-open G9) — **test T8 bắt buộc**.
2. Không ingest nào chạy khi tenant chưa opt-in Priority.
3. Phụ thu order (PR2D) không bao giờ bị meter — test scan verifying không serviceCode nào ingest từ checkout path.
4. Caller key rotation không ảnh hưởng nghiệp vụ (client self-disable + fail-open).
5. metering.md SQLite pitfalls áp dụng khi test metering service trực tiếp: `Mode=Memory;Cache=Shared`, decimal CAST.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Project: `VanAn.Core.Tests` / `VanAn.ShopERP.Tests` — mock `IMeteringClient` cho unit; integration với metering service thật chỉ nếu test infra sẵn (verify `8_Metering` test project pattern).

| # | Test |
|---|---|
| T1 | Ingest check-in: sau priority check-in validated → `RecordUsageAsync` gọi đúng serviceCode/quantity=1/unit/key format `priority:checkin:{sessionId}` |
| T2 | **Idempotent ingest:** cùng session fire 2 lần → cùng idempotency key → server dedupe (integration nếu có, hoặc assert key deterministic bằng unit test) |
| T3 | Rate resolution scoped: tenant có Tenant-override rate-card `priority.membership` → resolve giá tenant; không override → Global chain; attributes truyền đúng headers (mock assert `MeteringTenantAttributes`) |
| T4 | Ingest resolve ở `occurredAtUtc` không phải now — event backdated dùng rate cũ (integration metering hoặc contract test) |
| T5 | Deny gate `priority.membership`: `CheckBalanceAsync` trả Deny=true → config mutation endpoint → 402/`MeteringDeniedException`; Deny=false → pass |
| T6 | Deny UX: `<MeteringDenyGate>` wrap — bUnit render deny alert + link nạp khi Deny |
| T7 | **Fail-open G9:** metering client trả null (transport lỗi) → check-in hoàn tất bình thường, không exception lên nghiệp vụ, có log warning |
| T8 | **Fail-open tuyệt đối:** `IMeteringClient` throw → `PriorityUsageMeteringService` nuốt, nghiệp vụ không ảnh hưởng; mis-config (thiếu BaseUrl) → self-disable no-op |
| T9 | **Không double-meter:** concierge qua voice/chat đã metered bởi pipeline hiện có → priority ingest không fire thêm cho cùng action (verify dedupe key collision/scope) |
| T10 | Module-month dedupe: job chạy 2 lần trong tháng → key `…:{yyyy-MM}` giống nhau → không deduct 2 lần |
| T11 | Platform fee monthly job: tính quantity đúng từ usage tháng; tenant không usage → không ingest (hoặc quantity 0 no-op — chốt khi implement) |
| T12 | **Accountant gate:** config chưa confirm → `ComputeFeeAsync` trả null (checkout không thu); confirm → fee tính bình thường; unconfirm → ngừng thu ngay order mới, order cũ không đổi |
| T13 | Confirm checklist ghi AuditLog cùng SaveChanges; thiếu tên người xác nhận → reject |
| T14 | Admin rate-card quản lý `priority.*` qua UI hiện có — smoke test CRUD scoped card (bUnit nếu feasible, integration nếu không) |
| T15 | Ledger tenant report: query `/ledger` filter priority codes hiển thị đúng usage tháng (mock client) |
| T16 | Regression: tenant không opt-in priority → zero ingest calls trong mọi flow (mock assert never) |
| T17 | Regression: checkout path không chứa ingest nào — test scan/verify không gọi metering trong `CreateOrderFromCommandAsync` |
| T18 | Caller bootstrap config test: env parse `id:key;id2:key2` đúng (nếu đụng metering service) — nếu không, skip với justification |

E2E (Gate 4): `priority-metering.spec.ts` — bật priority tenant pilot → check-in → admin ledger thấy usage `priority.checkin` xuất hiện (positive-data).

---

## 7. RV 5-LAYER (positive-data asserts)

1. **API:** sau check-in thật trên pilot → `GET /admin/metering/api/v1/wallets/{tenant}/ledger` có entry `priority.checkin` — assert serviceCode + quantity cụ thể.
2. **Static assets:** admin pages render.
3. **Playwright runtime:** `/settings/priority` hiển thị checklist section, console sạch.
4. **UI flow:** owner confirm kế-toán-trưởng checklist → checkout có phụ thu (join với PR2D RV).
5. **Manual browser:** kiểm tra deny banner khi ví test tenant cạn credit (seed test data trên staging).

STOP at first failure — `.devin/rules/runtime-verification.md`.

---

## 8. ROLLBACK PLAN

- Rate-cards `priority.*` PATCH head về enforcement MeterOnly hoặc xóa scope tenant → ngừng thu ngay (append-only — không xóa history).
- Tắt ingest: config flag `Metering:PriorityEnabled=false` (appsettings, default true sau rollout — hoặc flag trong config service) → nghiệp vụ không đổi.
- Unconfirm accountant checklist → ngừng thu phụ thu order mới ngay.
- Caller key revoke → fail-open, không sập nghiệp vụ.
- Metering service là hệ độc lập — rollback ở đây KHÔNG rollback metering, chỉ đổi rate-cards/config.

---

## 9. DEPENDENCIES & OPEN QUESTIONS

**Depends:** PR2D (`TenantPriorityConfig` + fee computation). Đọc trước khi implement: `.devin/rules/metering.md` FULL, `IMeteringClient.cs`, `MeteringRateCards.razor`, `.devin/rules/cd-deployment.md` (nếu đụng secrets/workflow).

| # | Open question |
|---|---|
| OQ-1 | Caller `priority` riêng hay reuse `shoperp-a`/`gateway`? — card đề xuất riêng để report tách; ops owner xác nhận chi phí vận hành thêm caller |
| OQ-2 | Tenant hết credit có auto-disable priority features không, hay owner tự quyết? GĐ-1 chốt: không auto — xác nhận |
| OQ-3 | Giá các gói `priority.starter/business/premium` — quyết định kinh doanh, seed bởi ai và khi nào? Cần bảng giá owner chốt trước khi seed production |
| OQ-4 | `priority.platform` fee tính trên usage hay % doanh thu priority tenant khai báo/chốt kỳ (SRS §11.2 để mở)? GĐ-1 đề xuất usage-based — xác nhận |

---

## 10. IMPLEMENTATION LOG (2026-12-20 — session PR3A)

| Hạng mục | File | Ghi chú |
|---|---|---|
| Entity | `TenantPriorityConfig.AccountantConfirmedAt/ByName/ByUserId` + `ConfirmAccountantChecklist/UnconfirmAccountantChecklist` (`1_Shared/Domain.cs`) | closed-version → throw; per-version confirm (version mới phải confirm lại — mức phí mới cần ký mới) |
| Blocking gate | `TenantPriorityConfigService.ResolveAndComputeAsync` — `AccountantConfirmedAt==null` → `Applies=false` | Config vẫn trả về để UI cảnh báo |
| Service | `Confirm/UnconfirmAccountantChecklistAsync` — outbox `PriorityConfigChanged` payload `accountantConfirm` (cùng event, subscriber apply lên row khớp Id) + `IAuditTrailService.LogUpdateAsync` (enum mới `AuditableEntityType.TenantPriorityConfig=20`) | T13 audit ✓ |
| Sync | `DataSyncSubscriber` handle `accountantConfirm` payload → PG replica | checkout đọc replica |
| Wrapper | `PriorityUsageMeteringService` (CoreHub) — keys `priority:checkin:{sessionId}` · `priority:membership:{tenant}:{yyyy-MM}` · `priority:platform:{tenant}:{yyyy-MM}`; `Metering:PriorityEnabled` flag; fail-open tuyệt đối | G9 |
| Hook | `PriorityVisitSessionService` step 8 → `RecordCheckInAsync` fire-and-forget sau commit | check-in không bị chặn |
| Monthly job | `PriorityMonthlyMeteringJob` (ShopERP) — enumerate `ShopFeatureSettings.Priority_Enabled` → membership + platform (qty=check-in count, 0 → skip); toggle `EnablePriorityMonthlyMeteringJob` | day-1 sweep |
| API | `TenantPriorityConfigController`: `POST accountant-confirm`/`accountant-unconfirm` + `MeteringDenyGuard` trên mutations → 402 `{serviceCode}` | tenant-claim guard |
| UI | `/settings/priority`: `MeteringDenyGate ServiceCode="priority.membership"` wrap + checklist card (2-step confirm / unconfirm / guide link placeholder) | T6 bUnit |
| Migrations | `AddPriorityAccountantConfirm` PG (`20261220164015`) + SQLite (`20261220163358`) — 3 cols `TenantPriorityConfigs` | parity ✓ |
| E2E | `priority-metering.spec.ts` — check-in → poll `/v1/usage/events?serviceCode=priority.checkin` + dedupe replay; `METERING_URL` gate (demo metering internal-only → ssh -L hoặc docker exec) | Gate 4 |

**Test coverage (45/45 xanh):** T1–T5,T7,T8,T10,T11,T17 `PriorityUsageMeteringTests` (10) · T12/T13 → T30–T35 `PriorityServiceFeeTests` (42 tổng incl. regression T14/T24 sau gate) · T6 → `MeteringDenyGateTests` bUnit 3/3 · schema parity 2/2.

**Justified skips:** T9 — concierge đã metered qua `ai.chat.message` key `chat:{tenant}:{messageId}` (ChatOrchestrator) → KHÔNG thêm `priority.concierge` ingest → không double-meter by design. T14 — rate-cards `priority.*` là data rows qua `/admin/metering/rate-cards` hiện có (`MeteringRateCardsTests` covered). T15 — `/wallet/phi-nen-tang` ledger page đã hiển thị mọi charge; `priority.*` xuất hiện tự động. T16 — check-in bị chặn upstream khi `Priority_Enabled`/opt-in off → zero ingest by design. T18 — caller bootstrap env không đụng (OQ-1: GĐ-1 reuse caller host hiện có — report tách theo serviceCode).

**Ops pending (RV):** rate-cards `priority.*` seed qua admin UI sau deploy (OQ-3 giá owner chốt); `Metering:PriorityEnabled` default on.

---

## 11. DEMO RV RESULTS (2026-12-21 — host vanan@192.168.1.146)

Tenant `be8afcb1` "Vạn An Cafe", config canonical `6d4eb975` v1 (PercentOfOrder 5%), PG replica `aede15d2`.

| Bước | Kết quả |
|---|---|
| Unconfirmed → `POST /api/public/orders/fee-preview` | `applies:false, fee:0` (gate chặn) ✓ |
| `POST accountant-confirm` (owner, confirmedByName) | 200, `accountantConfirmedAt` set → NATS → replica `AccountantConfirmedAt` + `ByName` landed ✓ |
| fee-preview sau confirm | `applies:true, fee:10000` (200k × 5%) ✓ |
| `POST accountant-unconfirm` → fee-preview | `applies:false` (mode/version vẫn trả — UI biết configured-but-unconfirmed) ✓ |
| Check-in → metering ledger | `priority.checkin` key `priority:checkin:{sessionId}` unit `checkin` ✓ |
| Monthly membership ingest | `priority.membership` key `priority:membership:{tenant}:2026-12` unit `module-month` ✓ |
| `/settings/priority` (impersonated owner) | 200, accountant checklist markup render ✓ |
| Deny banner (402) | Chưa ép được wallet-deny trên demo — covered bởi bUnit T6 |

**2 bug thật tìm được trong RV (đã fix + pushed):**
1. `66631f32` — `DataSyncSubscriber` self-close: PG `timestamptz` 6 digits vs JSON payload 7 digits → `row.EffectiveFrom < effectiveFrom` lệch 1 tick → row đang upsert tự đóng (`EffectiveTo=EffectiveFrom`) → `ApplySyncedAccountantConfirm` early-return. Fix: close-loop guard `row.Version != version` (cũng fix latent upsert-redelivery self-close).
2. `ab7de6b4` — fee-preview thiếu `_tenantProvider.SetTenant(request.TenantId)`: public endpoint không có JWT claim → EF global tenant filter ẩn hết rows → luôn `applies:false`. Fix giống checkout path.

Plus earlier `93c2fcde` — confirm event giờ kèm full `config` snapshot (self-heal lagged upsert) + lookup fallback `(TenantId,Version)`.
