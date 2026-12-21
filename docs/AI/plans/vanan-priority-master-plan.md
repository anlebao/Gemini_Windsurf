# VẠN AN PRIORITY — MASTER PLAN v1.0

> **SRS:** `docs/specs/SRS_VanAn_Priority_v2.0.md` (đọc trước — chứa full audit evidence §1, decisions §3, data model §4)
> **Trạng thái:** APPROVED direction 15/12/2026 — ưu tiên cao nhất, làm ngay, cards chi tiết cả 5 phases, phụ thu kéo lên Phase 2
> **Task cards:** `docs/AI/tasks/vanan_priority/task_pr*.md`
> **DOC POLICY:** file này + SRS = system design docs → commit LOCAL only, NEVER push (directive 2026-12-01)

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (import từ SRS — không tranh luận lại khi implement)

| Decision | Nội dung | Hệ quả implementation |
|---|---|---|
| **D-ID1** | Global Identity = `Customer` hiện có, canonical ở Gateway PG | KHÔNG tạo GlobalCustomer entity. Mọi entity Priority mới reference `Customer.Id` |
| **D-ID2** | Không xây auth mới | OTP/email-first/passkeys/JWT/MFA tái dùng nguyên vẹn |
| **D-VIP1** | Tenant VIP = thin layer trên Loyalty Silo | KHÔNG tạo ledger mới; `TenantVIPProfile` chỉ rank snapshot + benefit override; không đụng Alliance |
| **D-PRIV1** | Consent Engine = domain MỚI duy nhất, append-only, Gateway PG | Core effort của Phase 1 |
| **D-PRES** | BLE loại khỏi scope vĩnh viễn | Presence = QR/geofence/booking check-in + push. Không spec/code/test nào về BLE |
| **D-FEE** | Phụ thu VIP = doanh thu phí phục vụ của bên bán, dynamic config owner, KHÔNG hardcode, kéo lên Phase 2 | Checkout dòng riêng, voucher framework hiện có, reversal khi refund, versioned config |
| **D-UX1** | Premium = elevation trong cùng PWA; vanity `priority.khachvip.online` chốt | Theme tokens UI Platform, không app riêng, không CSS rời |
| **D-ARCH1** | Module trong CoreHub/Gateway/ShopERP hiện có | KHÔNG csproj host mới, KHÔNG service mới, NATS outbox hiện có |
| **D-LEGAL** | PDPD 13/2023: DPIA trước release P1, SLA 72h privacy request, minor flag, hóa đơn VAT đầy đủ | Gate của Phase 1 release |

**Sequencing chốt 15/12/2026:** Priority = objective ưu tiên cao nhất, làm ngay. Phụ thu VIP trong Phase 2 (incentive pilot cho owner shop).

---

## 2. CƠ CHẾ CHỐNG REGRESSION (áp dụng cho MỌI card — không lặp lại trong từng card)

Mỗi task card PHẢI tuân thủ — review reject nếu thiếu:

1. **Feature flag:** `ShopFeatureSettingsEntity.Priority_Enabled` (pattern `AIChat_Enabled`) + down-sync NATS `vanan.cloud.shop.feature.settings.changed` (đã có infrastructure). Mọi behavior mới gate sau flag; flag OFF = behavior y hệt hiện tại. Card phải có **regression test chứng minh flag-OFF behavior không đổi**.
2. **Additive-only migration:** chỉ ADD TABLE/ADD COLUMN nullable. Zero ALTER/DROP trên bảng production. Verify bằng migration review trong card.
3. **Single-identity pattern:** entity mới có business key VO → constructor `Id = XxxId.Value`, EF `builder.Ignore(e => e.XxxId)`. Checklist governance.
4. **Append-only:** consent/score/fee ledger — sửa sai = reversal event, KHÔNG UPDATE/DELETE history.
5. **TDD:** test viết trước; SQLite thật `Mode=Memory;Cache=Shared` cho unique/race (KHÔNG EF InMemory); bUnit cho UI Blazor; integration test qua API thật khi đụng Gateway boundary.
6. **PII mới:** `EncryptedStringConverter` pattern như `Customer.PhoneNumber`.
7. **Tenant isolation:** mọi query entity mới phải qua global query filter (`IMustHaveTenant`) hoặc platform-level rõ ràng có just-in-code comment. Release gate test: tenant A không đọc được data tenant B ở API layer.
8. **Release gates bắt buộc trước khi bật flag prod:** tenant isolation tests + consent revocation tests + ledger idempotency tests PASS (AC-02/04/05).
9. **CI là full gate** — smoke local theo deploy model 2026-12-10; `guard-check.ps1` pass mọi commit; docs-only push pass ngay.
10. **RV 5-layer sau mỗi deploy** — positive-data assert (rule T4); rollback plan ghi trong card.
11. **Metering integration:** caller mới `priority` — fail-open G9, không block nghiệp vụ khách khi metering lỗi.
12. **UI:** UI Platform components + NavMenu/Sitemap + E2E spec `6_Testing/e2e-tests/` (Gate 4) cho mọi trang mới.

---

## 3. WAVE MAP & TASK CARDS

### PHASE 1 — CONSENT & PRIVACY FOUNDATION (core new build)

| Card | Nội dung | Depends |
|---|---|---|
| **PR1A** `task_pr1a_consent_engine_core.md` | Entities `ConsentPurpose`/`CustomerConsent`/`SharingGrant` + EF config + PG migration + ConsentService (grant/revoke/check, append-only) + NATS events `ConsentGranted/Revoked` | — ✅ **DONE + RV PROD PASS 15/12/2026** (`ca8888e4`, CD `d05414e9` — 5/5 layers) |
| **PR1B** `task_pr1b_consent_enforcement_gateway.md` | Enforcement layer Gateway: service check consent+sharing trước khi trả customer data cross-tenant + fail-closed + cache TTL ngắn + invalidation on revoke + tenant isolation tests | PR1A ✅ **DONE + RV PROD PASS 15/12/2026** (`9d86cf19`, CD `c5987233` — 5/5 layers: invalidation live + TTL fallback verified) |
| **PR1C** `task_pr1c_privacy_rights_dashboard.md` | `PrivacyRequest` workflow (72h SLA) + `DataAccessAudit` + `CustomerPrivacySetting` + data export + privacy dashboard UI KhachLink (premium-styled per §8.4) + minor flag trên Customer | PR1A ✅ **DONE + RV PROD PASS 16/12/2026** (`fd791734`, CD ok — 72h SLA workflow, audit append-only live, export/settings/cancel, retention OFF) |
| **PR1D** `task_pr1d_priority_optin_flags.md` | `Customer.PriorityEnabled/PriorityMode` + `Priority_Enabled` feature setting + consent purpose seeding + onboarding intro flow KhachLink | PR1A ✅ **DONE + RV PROD PASS 16/12/2026** (`d6d804c2`, CD ok — flag OFF→403, opt-in/opt-out/mode ledger đúng, minor 409, tenant isolation) |

**Gate P1→P2:** DPIA note hoàn thành + AC-02/03/04 tests pass + RV prod (flag ON cho 1 test tenant).

### PHASE 2 — PRIORITY EXPERIENCE MVP + PHỤ THU

| Card | Nội dung | Depends |
|---|---|---|
| **PR2A** `task_pr2a_visit_session_checkin.md` | `PriorityVisitSession` + `POST /priority/check-in` wrap QR/geofence/booking check-in + `StoreVisitEvent.PrioritySessionId` + session timeout job + events | PR1B — ✅ **DONE + RV PROD PASS 16/12**  (worker expiry verified live)`1d1d7150` |
| **PR2B** `task_pr2b_staff_priority_inbox.md` | Staff Priority Inbox ShopERP + notification fan-out SignalR/push + acknowledge/assign/complete + Shift+permission gating + customer mini-profile theo sharing grant | PR2A — ✅ DONE 16/12 — RV PROD PASS `8f29c018` |
| **PR2C** `task_pr2c_premium_ux_priority_hub.md` | Premium theme variant UI Platform tokens + Priority Hub `/priority` (thẻ thành viên + QR cá nhân + concierge 1-chạm) + vanity host `priority.khachvip.online` detection + service moments (greeting reuse CC-W1, checkout badge) | PR2A ✅ **DONE + RV PROD PASS 16/12** (`cc52a249` — vanity DNS/TLS live, presentation pass mint/scan/dedup/expiry/rate-limit verified e2e) |
| **PR2D** `task_pr2d_service_fee_checkout.md` | `TenantPriorityConfig` + fee config owner ShopERP UI (versioned) + checkout surcharge line + voucher/accounting integration + refund reversal + AC-11 no-hardcode test | PR1A (chỉ cần entity base — chạy song song PR2A-C được) |
| **PR2E** `task_pr2e_vip_profile_tier_display.md` | `TenantVIPProfile` + rank snapshot từ loyalty hiện có + Mission event types mới (`PriorityCheckIn`, `BookingCompleted` nếu thiếu) + VIP display KhachLink/ShopERP | PR2A |

**Gate P2→P3:** AC-06/07/10/11/12 pass + pilot tenant thật check-in thật + RV full 5 layers.

### PHASE 3 — COMMERCIALIZATION

| Card | Nội dung | Depends |
|---|---|---|
| **PR3A** `task_pr3a_tenant_saas_metering.md` | Scoped rate-cards `priority.*` cho tenant SaaS + `priority.platform` fee + metering caller `priority` + admin UI review + kế-toán-trưởng checklist workflow (D-FEE.2 note) | PR2D — ✅ **DONE + RV DEMO PASS 21/12** (`8eb1baf6`/`93c2fcde`/`66631f32`/`ab7de6b4` — gate block↔unblock cả 2 chiều, metering ledger `priority.checkin`+`priority.membership` live; rate-cards chờ owner chốt giá OQ-3) |
| **PR3B** `task_pr3b_membership_subscription.md` | `PriorityMembership` + `PrioritySubscription` + renewal job + grace/cancel + hóa đơn VAT pipeline | PR3A — ✅ **IMPLEMENTED + DEPLOYED FLAG-OFF 21/12** (`49a448e7`/`a0200074`/`44a7750b` — 30/30 tests, migration applied demo, RV kill-switch pass; **thu thật chờ OQ-1/OQ-4** → go-live checklist §10 task card) |

**Gate P3→P4:** billing chạy thật trên pilot, không double charge (AC-10), hóa đơn VAT phát sinh đúng.

### PHASE 4 — CONCIERGE NÂNG CAO

| Card | Nội dung | Depends |
|---|---|---|
| **PR4A** `task_pr4a_concierge_voice_video.md` | Wire vanan-voice vào priority flow (gọi nhân viên/quản lý từ Hub + từ Priority Inbox) + escalation routing theo Shift/permission + context verify `Conversation.TenantId` | PR2B, PR2C — ✅ **DONE + RV DEMO PASS 21/12** (`c960261e`/`e4629fad` — 43 tests xanh, grant E2E 200 + revoke + fail-closed consent/verifier SQL live trên demo; Playwright call-flow + T21–T25 CI còn lại) |
| **PR4B** `task_pr4b_contextual_guidance.md` | Rule-based guidance từ `CustomerPreferenceLabel` + templates tiếng Việt + dismiss-able; TenantAI assist (opt-in, chỉ trên data được consent) | PR2B — ✅ **DONE + RV DEMO PASS 21/12** (`e9c5f966`/`70283cc9` — 32/32 tests, rule cards live + revoke→403 no-cache, AI degrade an toàn no-persistence; AI flag OFF mặc định, Playwright/browser RV + go-live LLM key còn lại) |

### PHASE 5 — CROSS-TENANT EXPANSION

| Card | Nội dung | Depends |
|---|---|---|
| **PR5A** `task_pr5a_credentials_issuers.md` | `GlobalCredential` + issuer model (Self/Tenant/Partner/Official verified) + credential sharing grant flow + verification workflow | P1 complete |
| **PR5B** `task_pr5b_htx_partner_expansion.md` | HTX deployment trên Membership aggregate hiện có + external tenant onboarding + regional network config | PR5A |

---

## 4. OPEN QUESTIONS (implementer STOP và hỏi nếu card chưa trả lời)

| # | Câu hỏi | Trạng thái |
|---|---|---|
| Q1 | Replication `Customer` canonical PG → per-tenant SQLite: có cần sync mới không hay order/loyalty flow hiện tại đã đủ? | Trả lời trong PR1A analysis — audit cho thấy customer sync đã có qua order sync; confirm trước khi assume |
| Q2 | Session timeout mặc định cho `PriorityVisitSession`? | Đề xuất 4h + configurable per-tenant — chốt trong PR2A |
| Q3 | Ceiling kỹ thuật phụ thu percent? | Đề xuất 10% — chốt trong PR2D |
| Q4 | Premium theme áp cho tier nào trở lên khi không qua vanity entry? | Đề xuất: Priority Mode ON là đủ (không phụ thuộc tier) — chốt trong PR2C |
| Q5 | `priority.khachvip.online` cần DNS/cert riêng trên VPS nào? | Ops checklist trong PR2C — khachlink VPS hiện có, thêm server block nginx |

---

## 5. NGUYÊN TẮC EXECUTION SESSION

1. Một session = một card (hoặc một phần rõ ràng của card) — không làm ngang nhiều card.
2. Đọc card trước khi implement — card là source of truth chi tiết; SRS là source of truth quyết định.
3. Mọi deviation so với card → cập nhật card trước, implement sau.
4. Kết thúc mỗi card: update `project_state.md` + card status + commit docs LOCAL (không push docs).
5. Hard stops của governance áp dụng nguyên vẹn — đặc biệt: Domain pure, không business logic trong controller/hub, UI Platform bắt buộc.
