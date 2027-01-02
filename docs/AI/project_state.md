# Project State
> **HANDOFF MỚI NHẤT**: `docs/AI/qc-assets/HANDOFF-2026-12-26.md` — F18 fix uncommitted trong working tree, T28 flake chưa phân loại.


> **Mục đích:** Single Source of Truth cho AI về trạng thái dự án. BẮT BUỘC đọc đầu mỗi phiên.
> **Archived:** 2026-09-06 → 2026-12-20 (bulk compression 573→<300 lines; full snapshot of old file preserved) — see `docs/AI/project_state_archive.md`

---

## 0. Maintenance Rules

1. One-and-only-one: Mỗi section chỉ tồn tại 1 lần.
2. No contradiction: Một hạng mục chỉ có 1 trạng thái.
3. Ground Truth first: Verify path/branch với codebase trước khi ghi.
4. Now over History: Section 2-4 chỉ mô tả việc ĐANG làm và KẾ TIẾP. Việc xong gom vào archive.
5. Actionable Next Actions: Xóa action đã quá hạn/sai bối cảnh.
6. Stamp every edit: Cập nhật Section 10 mỗi lần sửa.

---

## 1. Project Overview

**Dự án:** Vạn An Ecosystem — kế toán HKD (TT 152/2025/TT-BTC) + commerce platform (KhachLink) + Directory + ShopERP admin.
**Stack:** .NET 8 — EF Core — SQLite + PostgreSQL — Blazor Server (ShopERP) / WASM (KhachLink PWA) / SSR (Directory) — SignalR — YARP Gateway — NATS — xUnit — Playwright.
**Modules:** `1_Shared` (Domain) · `2_Gateway` (YARP, Order Creator + Routed Async Delivery, Option C) · `3_CoreHub` (in-process services) · `5_WebApps/{ShopERP,KhachLink,Directory}` · `UI.Platform` · `8_Metering` · `9_TenantAI/vanan-ai` · `10_Voice/vanan-voice` · `11_ATRS/vanan-atrs` · `6_Tests`.
**Hard stops:** Domain PURE · `AccountingEntry` immutable · KhachLink HTTP-only · ShopERP SQLite (Business) + PG (Accounting) · UI Platform components only.

**Environments:**
- **Prod multi-VPS (GCP `vanan-prod`):** 5 instances — `vanan-gateway` (136.85.94.119) · `vanan-shop-a` · `vanan-metering` (internal :5050) · `vanan-khachlink` (136.85.111.51 — timlathay.com IP thật) · `vanan-khachlink-20260815-timlathay-com`. SSH: `gcloud compute ssh <INST> --zone <Z> --project vanan-prod`. CD: `cd-multivps.yml` on `main`.
- **Demo/Dev host (on-prem HP 4GB/70GB, Debian 13):** `vanan@192.168.1.146` SSH key `~/.ssh/vanan_demo_key`, repo `~/repo`, env `~/repo/deploy/demo/.env.demo`, 16 containers `demo-*-1` qua Cloudflare Tunnel `vanan-demo`. Domains `*-demo.timlathay.com`. Docs: `deploy/demo/README.md` + `windows/mass-provision.md` (obstacle registry O1–O24).
- **Deploy model:** GitHub CI = full gate duy nhất; pre-push smoke `ci-smoke.ps1` (docs-only pass ngay); `SMOKE_TESTS=1`/`CI_FULL=1`/`--no-verify` theo governance.
- **Repo private** `anlebao/Gemini_Windsurf` — access qua `gh` account `anlebao`; nếu 403/404 trace auth trước khi đổi workflow.

---

## 2. Current Objective

**🔴 BCT COMPLIANCE (thông báo website TMĐT Bộ Công Thương cho tenant — NEW 2026-12-27, concierge-first APPROVED).** Docs: `docs/specs/SRS_BCT_Compliance_v1.0.md` · `docs/AI/plans/bct-compliance-master-plan.md` · `docs/AI/tasks/bct_compliance/task_bct_concierge_mvp.md` · skill `.devin/skills/thong-bao-website-bct/` (verified dhigh.net, Sở CT Nghệ An). **Model:** cloud sessions G1→G2→G3 tuần tự (1 PR/phase, branch `feat/bct-compliance-*`) ∥ local: ops tooling + RV. **G1+G2+G3 ĐÃ MERGE main + cherry-pick develop + DEPLOYED demo + RV PASS (2026-12-27):** G1 #225 (`859eb25f`→dev `9f0bee3f`) · G2 ShopERP form #227 (`236da9ca`→dev `85371e4c`, resolve conflict menu+ComponentTestBase) · G3 KhachLink #228 (`0126471e`→dev `2da3eee5`) · tools #226 (`b643a08f`→dev `0ad8b0bf`). **RV demo: 16 PASS+4 struct** — seed tenant `van-an-trading` (`a5b6c7d8-1234-5678-9abc-def012345678`, domain `trading-demo.timlathay.com`): disclosure no-leak CCCD/STK ✓ · 10 pages ✓ · auth matrix 401/owner-CCCD ✓ · admin masked `********1122` ✓ · status→Confirmed → badge+link render footer ✓ · tenant không profile → không footer ✓ · WASM marker utf-16 ✓. Gotcha: `.env.test` URL trỏ PROD — sweep phải override `GW_URL`/`KL_URL`; `/tmp` khác shell giữa exec calls; .NET wasm grep phải UTF-16LE. Còn: checkout-consent live E2E (cần cart), ShopERP form L4 (cần login). Local done: `tools/bct/` (generate-pages/audit-site/capture-pages + dossier-map + SOP) + `6_Testing/rv-scripts/bct-rv-sweep.mjs` — **chưa commit**. Devin Cloud env: blueprint verify build Linux 0-error (đã vá powershell MS-repo + dotnet-ef pin `8.*`); GH_TOKEN trong org secrets.

**🔴 VANAN DEMO → DEV ENVIRONMENT (session 2026-12-20 — IN PROGRESS).** Demo host HP giờ làm luôn dev environment. **Core inner-loop DONE:** `deploy/demo/dev-deploy.sh` (artifact-deploy <4 phút thay vì CI 15–25 phút: publish → scp → mount → restart) + `docker-compose.artifacts.yml` (mount override opt-in) + `dev-backup.sh` (pg_dump ×2 + shoperp keys, cron 02:00 rotate 7d). Plan `docs/AI/plans/dev-environment-plan.md` (`c03ed9e9`) — Phase 2 done, Phase 3 partial (backup), còn lại deferred. **Deferred:** `develop` branch + `cd-dev.yml` (build tag `dev`, pull-based `dev-watch` timer), dev-snapshot/restore, reset-seed, Dozzle logs, PG forward, `dev-otp-window` script, host hardening (cloudflared restart, repo sync guard, disk monitor).

**🔴 VANAN PRIORITY — SRS v2.0 + plan + 15 cards `docs/AI/tasks/vanan_priority/`.** **☁️ CLOUD SESSION RULE (user directive 2026-12-22): `devin --cloud` PHẢI kèm `--model swe-2.1` (family SWE-2.1 — Free tier, 262K context)
- **USAGE-LIMIT LESSON (2026-12-22):** cloud sessions mac dinh co per-message on-demand limit ($1) — session bi pause moi ~20-40 phut, phai nudge tay. Fix: mo session page, click "raise or remove the limit" -> Remove limit (per-session). Luu y: toggle "Use for future sessions" trong dialog do luu vao Devin settings cho session moi. Khi launch session cloud moi, kiem tra/remove limit ngay dau session de khong bi gian doan.; các session PR5A/PR5B/fixes theo pattern này.** Phase 1 (PR1A consent engine/PR1B enforcement/PR1C/PR1D) + PR2A/PR2B/PR2C ✅ RV prod. **PR2D fee ✅ `162f0c95` + PR2E VIP ✅ `cca69e84`/`e17b6ebd` + PR2F session-close ✅ `686867df` (RV demo 12-20: mode-off→Cancelled/PriorityModeOff ~13s, opt-out→Cancelled/ConsentRevoked ~9s, check-in→403)**. **PR3A metering/accountant-gate ✅ DONE `8eb1baf6`+`93c2fcde`+`66631f32`+`ab7de6b4` — deployed + RV demo 12-21: gate unconfirmed→applies:false → confirm→sync replica→applies:true fee=10000 (200k×5%) → unconfirm→applies:false; metering ledger `priority.checkin`+`priority.membership` ✓; UI /settings/priority render ✓. RV found 2 bugs: timestamptz 6-vs-7-digit self-close trong close-loop (guard `Version != version`) + fee-preview thiếu `SetTenant` (EF filter ẩn rows).** **PR3B membership/subscription ✅ `49a448e7`+`a0200074`+`44a7750b` — entities+service+payment-link (GatewayPayment ReferenceType)+renewal job (Gateway-hosted)+controller+KhachLink card (T22 bUnit)+25/25 tests xanh; deployed demo với `PrioritySubscription__Enabled=false` (OQ-1) — RV kill-switch: me→404, subscribe→503, migration applied.** **PR4B contextual guidance ✅ `e9c5f966`+`70283cc9` (RV demo 12-21: rule cards live 3-cards positive assert, revoke→403 no-cache, AI degrade `unavailable` no-persistence — 2 RV bugs fixed: consent flag `IgnoreQueryFilters` + TenantAI bootstrap caller `priority-guidance`; AI flag OFF default, `dev-deploy.sh tenantai` added).** **PR4A concierge voice/video ✅ `c960261e`+`e4629fad` (RV demo 12-21: intent E2E 200 grant `3051f37c` voiceContext=priority, routing `on_shift` via PR2B-gap `IPriorityStaffRoutingService` mới, consent 403→grant→200, idempotent same-grantId, revoke→Status3, verifier SQL fail-closed trên PG thật; voice container `ContextVerifySql__priority` wired; 43 tests xanh, T21–T25 Testcontainers CI-gated; OQ-1..4 product + Playwright call-flow còn lại).** **Phase 4 xong cả 2 cards.** Open: token portability multi-VPS · Q2 session timeout 4h · Q3 ceiling phí 10% · Q4 theme elevation · Q5 nginx priority.khachvip.online. Ops: `Customers.PhoneNumber` encrypted at-rest — cấm UPDATE plaintext.

**🔵 BREAKFAST COMBO — ✅ BC0–BC2 deployed + fixes live → ▶ BC3 PILOT.** SRS `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md`. Còn: full purchase→redeem E2E trên tenant thật + **Tingee merchant account (ops prerequisite)** + manual test quét QR combo-buy trên camera thật (fix `acd73419` deployed chưa verify). ⚠️ `.env.test` `KHACHLINK_URL` vẫn trỏ `diemthuong2.khachvip.online` (instance DISABLED) — đổi sang `commienphi.timlathay.com`/`shopai.timlathay.com`.

**🔵 EDGE-CELL MODEL — S1 deployed + S2 Phase A mini-cell ✅ RV (main `0e386b06`).** Simulation-first S0–S5. S2 decisions locked (WG hub e2-micro · GCS backup+retention lock · relay GCP SG). Next: latency probe → D-3 chốt · S5 cell factory zero-touch (bare PC + USB → Active). Docs local-only. Card: `task_edge_cell_s2_virtual_edge_lab.md`.

**🔵 INTERACTION ECOSYSTEM — I0–I4.5 shipped + UX-C KEEP IA + I5 concierge→platform-ai deployed.** Bottleneck = shop reply 12.8%. Next: I5 card (community + shop-side salience/reply lever + tenant-AI offerings knowledge + "Dịch vụ" tab unified search) · I6 proactive+voice/video. Backlog: Web Push verify · seed FeaturedProducts prod.

**🟡 VANAN UNIVERSAL AI ASSISTANT — SRS v2.0 + plan + cards; W0 audit + W1 link/QR done.** Next waves W2 Widget → W6 Voice/Agent per `docs/AI/plans/universal-ai-assistant-master-plan.md`.

**🔵 VOICE SERVICE — P1–P5 automated done + deployed, chat-first call E2E 7/7 prod.** Next: **manual real-call RV (user device)** → P5 B3/B4 ≥100 calls Gate 1 → P6 rollout. Deferred: video rate-cards · coturn max-bps · turns TLS.

**🟡 ZERO-COST IDENTITY (L0–L3) — plan approved + cards ready.** Next order: **ID-P1 → MFA-1 (admin TOTP) → P4 (email-first OTP + OtpService hardening) → AF1 → ID-P2.** Q2 `email_verified=true` + Q3 Zalo defer đã chốt.

**🟡 VẠN-AN TENANT AI (`vanan-ai`) — P0..P10 done + deployed `23b061a2`.** Còn: CP1 deploy cần user provision VPS + secrets (VPS_TENANTAI_*, CtxSigningSecret, TENANTAI_PG_PASSWORD, bootstrap keys).

---

### 2027-01-02 — QC-lead Business Formation/ĐKDN (BizReg) ✅ GO có điều kiện

- **Scope:** 3 guides (onboarding + sysadmin + BCT regression) — plan `docs/AI/plans/bizreg-formation-qc-test-plan.md` · report `docs/AI/reports/bizreg-formation-qc-report-2027-01-02.md` · evidence `docs/AI/qc-assets/bizreg-qc-findings-log.md`.
- **PASS toàn bộ spine:** claim→approve→tenant live (B3) · case lifecycle ×4 loại hình TNHH1/HKD/HTX/Amendment (B4 — state machine + gates + pack + provision→Active tenant + sync-tenant) · membership + vault reuse IDOR-guarded (B5) · mail lane webhook forge đủ 3-tier match + classify + apply `Source=mail:` (B6) · PII boundary 10/10 (B7) · negatives (B8) · BCT audit-site live **0 FAIL** 12/12 legal pages + badge (B9) · ops checklist (B10).
- **Findings:** BUG-B4-1 [P2] validate≠pack completeness · BUG-B6-1 [P2] MST `-NNN` branch format unmatchable trong mail fallback · BUG-B4-2 [P3] domain-validation → generic 500 envelope · **GUIDE-BUG fixed**: HTX ≥7 → **≥5** (Luật HTX 17/2023).
- **Ops:** OCR env absent (503 by-design) · `IdentityDocs:EncryptionKey` unset → vault plaintext (opt-in decision) · dev-watch re-enabled · **DevToken__Secret đã gỡ khỏi `.env.demo` + endpoint 404** (backups `.env.demo.bak.*` còn giá trị cũ — rotate nếu cần).

### 2027-01-01 — Customer Privacy Visibility (PV0–PV2) ✅ SHIPPED + DEPLOYED + RV GREEN (`14f20def`→`2534da43`)

- **Master plan + 3 task cards:** `docs/AI/plans/customer-privacy-visibility-master-plan.md` + `docs/AI/tasks/customer_privacy/` (PV0 audit PASS V1–V13). **Không đụng Domain, không migration** — `DataAccessAudit.ActorUserId` đã có sẵn column, chỉ chưa từng được ghi.
- **PV1 (audit "ai xem gì"):** `actorUserId` optional param xuyên chuỗi ShopERP `PrioritySharedProfileClient` → `BuildSharedProfileAsync` → enforcement ghi `ActorUserId` vào audit. `PrivacyRightsService` batch-resolve `AccessorTenantName` + `ActorLabel` (owner/staff qua `UserTenants`). History UI render vi: "Nhân viên — <Tên shop> xem Hồ sơ cơ bản — Được phép/Đã chặn".
- **PV2 (per-tenant matrix):** `GET /api/v1/priority/privacy/tenants` (union grant tenants + consent-scope tenants → status granted/no_grant/hidden_global per category) + toggles → POST/DELETE `/sharing/grants` (server auto-ensure consent purpose C6) + NavMenu link `/privacy` (`nav-privacy` + mobile item) cho mọi user đăng nhập. Page `/privacy` đã có từ trước (full dashboard; `/profile` chỉ compact teaser).
- **Tests:** `PrivacyVisibilityMatrixTests` 9/9 · `PriorityPrivacySectionTests` 13/13 · ShopERP 931/931 · guard-check PASS · E2E spec Gate 4 `priority-privacy-tenant-matrix.spec.ts`.
- **RV demo `privacy-visibility-rv.sh`: 17 PASS · 3 PASS-STRUCT · 0 FAIL** — 401 gating, token mint, customer sync SQLite→PG, opt-in, grant create/revoke/re-grant, matrix tenant name "Vạn An Trading Co.", shared-profile Allowed+fields, audit ActorUserId + Denied(2) post-revoke, actorLabel "Chủ shop", WASM marker, `/privacy` 200.
- **3 bug thật tìm ra qua RV (fixed `a1155e0c`, `7634f616`, `2534da43`):**
  1. `InternalCustomerTokenController.by-device` tạo stub customer SQLite **không enqueue `CustomerCreated`** → khách ATRS-21 passkey login vĩnh viễn không sync PG → opt-in/shared-profile 404 (cùng class dev-token fix `7a1c315a`). Fix: enqueue `CustomerCreated` (TD-CUSTSYNC-001 pattern).
  2. **Stale-allow privacy window:** `PriorityAccessDecisionCache` positive TTL 30s, `InvalidateCustomer` chỉ được gọi qua NATS invalidation subscriber (~1s sau outbox publish) → post-revoke shared-profile vẫn 200+profile trong window. Fix: controller gọi `InvalidateCustomer` sync sau mọi mutat­ion (grants create/revoke, opt-in/opt-out/mode).
  3. **Year-rollover 2027 flakes (real bugs):** `PriorityGrantService` quota + same-month guard đếm theo `CreatedAt` (wall clock) thay vì `CurrentPeriodStart` (grant effective time) → fixed `(CurrentPeriodStart ?? CreatedAt)`; voucher test hardcode `PC-2026-00001` → compute `DateTime.UtcNow.Year`; `InternalCustomerTokenControllerTests` ctor args + outbox assert.
- **Hạn chế còn lại (documented):** audit chỉ phủ đường Gateway (shared-profile/credential/self-service) — đọc local trong ShopERP POS (SQLite replica) không ghi audit; `PriorityProfileViewed` event dead (ShopERP emit, không consumer) — future scope để phủ "staff mở khách trong POS".
- **Hạn chế đã ghi trong plan:** audit chỉ phủ Gateway PG path; đọc local POS SQLite không audit; `PriorityProfileViewed` event chưa có consumer (future).

### 2026-12-27 — VIP SILO MODE shipped + RV demo PASS

- **PR7A–PR7F merged develop `97f56694`** (docs `494302e5`, SRS `docs/specs/SRS_VanAn_Priority_v2.3_VipSiloMode.md` + plan + 6 task cards `task_pr7a..f`): domain foundation (`PrioritySalesMode`, `VipSiloEnabled`, catalog TenantId scope, lot/sub stamps, resolver) → tenant plan CRUD (PG trực tiếp qua internal API, KHÔNG SQLite→sync) → buy flow (`issuingTenant`/`scopedBalance`/`ScopedTenantId`) → burn ordering 2-tầng + eligibility filter → KhachLink UI (picker group, shop CTA `PrioritySiloCta`, wallet breakdown) → ShopERP `/settings/vip-silo` + admin oversight. ~107 tests mới xanh.
- **RV demo PASS toàn chain**: silo plan `rv-silo-tuan` 45k/7d mua qua Tingee → webhook forged (HMAC-SHA512 `ts:body`) → payment paid, sub Active + `ScopedTenantId` stamped, lot `AttributedTenantId=be8afcb1` → opt-in + check-in → **burn -10k trừ đúng silo lot (45k→35k), platform lot untouched** → `scopedBalance.byTenant` + `scopedTenant` trên membership/me đều đúng.
- **Bugs found + fixed trong RV**: ① dev-token path tạo customer nhưng **bỏ qua CustomerCreated outbox** → không sync PG → opt-in/check-in 404 "Customer not found" (fix `7a1c315a` — extract `EnqueueCustomerCreatedAsync` dùng chung cả 2 path; RV unblock bằng backfill 1 OutboxMessages row). ② **Incident self-inflicted**: compose tay quên `IMAGE_TAG=dev` → `.env.demo` default `:latest` downgrade gateway+shoperp về image Dec-17 thiếu priority controllers → mọi route rơi vào YARP fallback → loop khachlink 502. Fix: recreate `IMAGE_TAG=dev`; docs hardened `dbc04e2c` (pin tag + hard rule + nginx `nginx -s reload` sau recreate — O27).
- **Deferred**: CTA `[data-testid="priority-silo-cta"]` + full buy flow **đã verify browser thật 2026-12-27** (store→/priority→Mua→Tingee checkout 45k live→webhook→membership Premium+wallet 45k hiện UI); owner page `/settings/vip-silo` verify bằng mắt cần local Debug (dev-login `#if DEBUG`) hoặc owner login thật; settlement payout flow = phase sau.
- **Ops gotcha mới**: sqlite3 không có trong container shoperp — write thẳng volume `/var/lib/docker/volumes/demo_shoperp_data/_data/vanan_shoperp.db` qua `sudo sqlite3` trên host. OutboxMessages Status 0=pending, 2=synced. `dev-otp-window.sh <minutes>` = cách chuẩn mở RV window.

### 2026-12-27 (cuối session) — F25 VAT fix + checkout flash fix + full lifecycle RV

- **F25 `Price_Includes_Vat` shipped `35bbc258`** (CI xanh, CD deploy + RV pass): bug thật — `CartItem` coi UnitPrice=gross, `OrderItem` coi net → khách thấy 25k bị charge 27k. Fix = flag per-tenant trong `ShopFeatureSettings` (**default gross**), convert gross→net 1 lần tại `OrderService` boundary (formula/domain/accounting/e-invoice không đụng, đơn cũ self-consistent). Display contract đồng nhất 3 dòng `Tạm tính (net) | VAT | Tổng`: Cart/Checkout/CartDrawer/OrderTracking/POS Create+Payment (PrintBill đã đúng sẵn). Tests 9/9 (`VatPricingTests` + OrderService 2 mode). **RV demo đối soát đầy đủ**: đơn `01a2b6fb` → `completed+Paid` 25,000 = giá menu; bút toán 511=23,148.15 · 3331=1,851.85 · 632=17,500 — cân tuyệt đối. Đơn cũ `01a2b66d` 27k giữ nguyên.
- **Toast "Không thể tạo đơn hàng" fixed `46e59299`**: bug thật — `else` cuối Checkout.razor render alert lỗi trong suốt init window (trước `showGuestForm=true`) → flash lỗi giả ~1s mỗi lần vào checkout. Fix: extract `InitializeCheckoutFormAsync()` + `_checkoutInitDone` (try/finally) — alert chỉ hiện khi init xong mà không có form; trong lúc init hiện spinner.
- **502 `/api/v1/priority/*` — KHÔNG phải bug**: audit nginx+gateway logs 24h → mọi client path map đúng route gateway; toàn bộ 502 cluster trong window upstream recreate (deploy/RV) — là artifact của incident `IMAGE_TAG` đã fix `dbc04e2c`, không phải unmatched route. Backlog optional: client-side backoff on 5xx.
- **VIP Silo readiness**: PR7A–F + F25 + toast fix đều trên `develop`, CI xanh, RV demo 100% vòng đời. **Sẵn sàng merge develop→main — chờ user.** Staff JWT forge gotcha: `$Jwt__Secret` trong heredoc python bị expand rỗng → dùng `printenv Jwt__Secret`.
- **Docs**: `docs/guides/priority-user-guide.md` +§2.9 VIP Silo, §2.10 membership (đổi số), §4.5 `/settings/vip-silo`, §4.6 `Price_Includes_Vat`; 6 task cards PR7 → DONE; master plan → SHIPPED.

### 2026-12-23 — PR6A + PR6B pushed `c024259c` (SRS v2.1 VIP onboarding & zero-friction check-in)

- **SRS v2.1 + plan** `1088a00b` — 4 onboarding mechanisms (ONB-1..4) + 4 check-in upgrades (CI-A..D), toggle architecture 2 cấp linh hoạt (global SystemAdmin AND tenant owner), open questions OQ-1/2/3/5.
- **PR6A toggle architecture** `7a8c929d`: `IPriorityMechanismGate` (cache 30s, fail-closed, kill-switch ≤30s) + SystemSetting PG keys + ShopFeatureSettings 5 nullable additive columns (migrations PG+SQLite) + `PriorityPlanCatalog` entity + SystemAdmin UI `/admin/priority-mechanisms` + tenant owner UI trong `/settings/shop-features` (global OFF → disabled+tooltip) + wire gate vào check-in method routing + subscribe (behavior-preserving). Tests: gate 12/12, bUnit 6/6, architecture 9/9.
- **PR6B zero-touch check-in** `2c69c9b0`: `PriorityBookingAutoCheckinWorker` (Gateway — Booking PG-only) scan ±15min window → auto check-in method Booking, idempotency chung key với staff-hook → không duplicate. `CheckInSource` chain end-to-end (`?src=nfc` → persist + staff inbox hiển thị nguồn). NFC setup docs `deploy/docs/nfc-setup.md`. Tests: chain 5/5, regression 14/14 + 357/357 core priority suite.
- **Deviations** (ghi trong plan file): worker ở Gateway thay ShopERP (data locality); toggle worker qua config thay BackgroundServiceToggleService.
- **LESSON — đừng edit files khi pre-push smoke đang build:** MSBuild glob evaluate lúc build start → file tạo giữa chừng không vào compilation → CS0234 ghost error, smoke fail mất 10 phút. Lần 2 fail vì CS0854 Moq optional args (integration tests không build trong targeted verify) — lesson: sau khi đổi signature interface public, build LUÔN cả integration test project trước khi push.
- **Next:** PR6C (vé VIP + subscription activation) — **blocked OQ-1/OQ-2** (giá trị membership + giá vé, product decision). PR6D blocked OQ-3. PR6E/F chưa block.

### 2026-12-22 (bổ sung cuối ngày) — PR5C MERGED + SW mobile-cache fix + voice concierge fix

- **#206 MERGED vào develop** (squash, 13:09) sau khi CI xanh trên `ae1e69e8`. VanAn Priority UI completion xong.
- **#207 MERGED** — fix mobile nav vỡ (bullet list trơn): root cause KHÔNG phải css server-side mà là SW SWR revalidation không nằm trong `event.waitUntil` → mobile kill SW trước khi heal → cache css cũ vĩnh viễn. Fix: network-first cho mọi static asset + cache write trong waitUntil + bump v7. User xác nhận phone hết lỗi.
- **Voice concierge end-to-end**: 2 lỗi thật đã fix — VoiceCallPanel default relative `/hubs/voice` (nginx vanity domain không route) + concierge target=null (calls never ring). Deploy verified: negotiate 200.
- **SysAdmin demo password** reset về `Demo@2026` trực tiếp trong SQLite volume (bcrypt $2a$). Bài học: KHÔNG docker cp đè file sqlite đang mở (inode/WAL corruption) — update tại host path `/var/lib/docker/volumes/...` với sqlite locking chuẩn.
- **PIPELINE HOÀN TẤT**: cd-dev success → drift cleanup done (cả 3 containers về image chain, SW v7 serve từ image; phát hiện+fix thêm O27 nginx stale-IP sau recreate) → **#208 merged develop→main (squash)**. VanAn Priority Phase 5 hoàn chỉnh trên main. Còn treo: voice concierge manual end-to-end test bởi user.

### 2026-12-22 — PR5C handoff cloud → desktop + RV xanh + findings fixed

- **HANDOFF**: 2 cloud session (fix-7-findings `fd30d743`, pr5c-ui `139b083c`) đã stand-down; execution chuyển về desktop. Tất cả work đã push: #205 merged, #206 head `cd32dbd7`.
- **RV demo host xanh hoàn toàn**: rv-pr5b 16/16 PASS, rv-pr5b-htx 11/11 PASS. Không có product regression — 3 fail trước là RV script lỗi thời (HTX issuer validation từ #205 hoạt động đúng; network OR-semantics đúng spec). Script đã sửa: seed HTX tenant Type=5 + network isolation cleanup.
- **Devin Review findings**: 3/5 fixed trong `bf68e1ac` (concierge voice target=null — calls never rang; privacy CompleteAsync side-effect ordering; PartnerCredentialVerify dead page). 2 yellow deferred → task card PR5C mục follow-up.
- **UI verification** (cloud session, real stack): tất cả PR5C surfaces pass end-to-end. Defect duy nhất: localStorage key mismatch (`79e8bf4a` fixed). Pre-existing: Priority Hub contrast — follow-up candidate.
- **Lỗi T2-rule**: voice fix thêm @inject IConfiguration nhưng quên register trong bUnit tests → 6 CI fails. Fixed `17301ea2`+`cd32dbd7` (37/37 local pass). Bài học: inject mới PHẢI kèm test registration cùng commit.
- **Pipeline còn lại**: CI xanh trên `cd32dbd7` → merge #206 → cleanup artifact drift (unmount dev-artifacts, demo về image chain) → merge develop→main.

## 3. Current Status
- **2027-01-02 (ACCOUNTING QC LOOP — CLOSED, verdict GO có điều kiện):** QC-Lead full nghiệp vụ kế toán trên HP demo host, 4 QC tenant regime (qc-dn TT133/hkd TT152/htx TT71/dnsn TT58 seeded `qc-seed-accounting.sh`, owner `qc-owner-*`/`Demo@2026`). Plan `docs/AI/plans/accounting-qc-test-plan.md` · report `docs/AI/reports/accounting-qc-report-2027-01-02.md` · ledger `docs/AI/qc-assets/accounting-qc-findings-log.md`. Kết quả: AT-001→023 PASS (46 JE × 4 tenant 0 unbalanced, locked-period/dup/cross-tenant enforce server-side, FIFO công nợ đúng, regime matrix 4/4 sổ đúng mẫu). **4 bugs fixed+RV:** B3-1 P0 OrderCreated thiếu routingKey (`301df1e2`) · B4-1 P1 order-cogs Có {cash}→C111 thay vì C156 → placeholder `{inventory}` (`a7316c0c` + DB patch `UPDATE AccountMappingRules`) · B6-1 P1 ValidateFormula substring-order SUM_ACCOUNT_BY_INDUSTRY (`bae31d49`) · B6-2 P1 pre-agg chỉ HKDGroup → DNSN books all-zero (`a7316c0c`+`d8fc16ff` Lazy<TemplateFactory> ×3 host). **Ops gotchas MỚI:** dev-artifacts bind-mount `/app` che binary image `:dev` (verify mtime trong `dev-artifacts/<svc>`, sync = `docker cp` từ image hoặc `dev-deploy.sh`) · dev-watch `up -d` chỉ demo.yml → strip artifacts mount (converge về image path) · orders payload `vatRate` fraction numeric(5,4) + `sourceType` pos/checkout/booking · owner JWT mint: HS256 python3 + `JWT_SECRET_KEY` `.env.demo` trên host. P2 open: order-level return flow, domain-reject→4xx mapping, book-gen exception swallow, IndustrySector chưa gán khi post entries. dev-watch.timer đã re-enable; cd-dev `53243594023` rebuild `:dev`@`d8fc16ff` cho parity.
- **2026-12-29 (COD RISK CONTROL + COMMS MATRIX — 8/8 cards merged main, 3-lane parallel subagents):** **cod_risk_control** 5 cards → PR #231 `5aa8b972` (G1 COD-outstanding cap gate `AcceptOrderAsync` + G2 `RemittanceSlaJob` hourly flag/suspend) · PR #232 `7dcce8d6` (G4 missing-ProductCostPrice warn→block `Reseller_RequireCostPrice` + G5 OwnerTenantId fallback chain) · PR #233 `b4f5e847` (G3 ShipperBond=16/BondForfeit=17 + deposit/forfeit + bond-gate `Community_RequireShipperBond` OFF-default + forfeit-first trong SLA job + admin bond endpoints + Wallet UI; 124/124 tests). **comms_matrix** 5 cards → PR #234 `d6b8b039` (LEGACY-HUB USAGE telemetry + `LiveChatHub.JoinLive` existence-gate `IsViewableAsync` + runbook `docs/ops/voice-call-enablement.md`) · PR #235 `58070cec` (`RealtimeSubjectType.Salesman=7` — SubjectId=SalesReferral, authorize-first, spam-gate `ReferredCustomerId!=null`, canonical thread customer-initiator, 207/207) · PR #236 `0bc11051` (shop staff vào Order comms — tenant-aware `CanAccessAsync` overload mở chat+tracking+call, ShopERP Detail "Liên lạc" card + shipper-GPS poll 15s, 170/170). Decisions đã chốt: D1 buyer thấy tin staff (3-party thread) · Q1 salesman được nhắn khách đã-mua-qua-referral · TURN = ops thật. **Ops/residual:** G6 einvoice issuer identity verify chưa làm · salesman entry-point UI trên SalesDashboard (chỉ có API) · `TrackJoin` rate-limit · legacy hub removal chờ 30d zero-joins telemetry · TURN provisioning + live `ContextVerifySql` pins. Docs status `d62d9b05`.
- **2026-12-27 (VIP SILO — 6 PR merged develop + RV demo PASS + browser RV):** `494302e5` docs (SRS v2.3 + master plan + 6 task cards) → PR7A–F `4be414c6`…`97f56694` (domain, plan CRUD PG-direct, buy/stamp, burn 2-tầng, KhachLink UI, ShopERP owner page). RV chain trên demo: buy `rv-silo-tuan` → Tingee webhook forge → sub active + lot silo `6af37902` → check-in burn đúng silo lot (45k→35k, platform untouched) → `scopedBalance`/`scopedTenant` đúng. Browser RV: CTA `?tenant=` → picker 2 nhóm + ĐỀ XUẤT → wallet breakdown → subscribe-plan → checkoutUrl → **trang Tingee thật 45,000đ**. **Bugs found+fixed:** `7a1c315a`+`6a5d1971` dev-token outbox (staged-không-save — EnqueueAsync không tự SaveChanges, caller owns UoW) · `4d1cbcc6`+`3c93128f` **F23 literal bindings ×7** (string param `="_field"` = literal text — wallet ẩn, Mua 401, CTA `_store.Name`; root cause report "Mua gói lỗi") · `1d9e7039` T2 DI tests · outbox republish loop (manual-row Id lowercase vs EF uppercase — normalized). **Gotcha mới:** unmatched `/api/v1/priority/*` path → YARP↔khachlink loop 502 · opt-in ở `/api/v1/priority/opt-in` (KHÔNG `membership/`) · dev-token customer phone DataProtection-encrypted trong sqlite (WHERE plaintext trật) · `IOutboxRepository.EnqueueAsync` KHÔNG SaveChanges — caller phải commit · dev-token secret đọc qua `docker exec printenv DevToken__Secret` trong window · PG user `vanan_admin` db `VanAnCoreHub` (KHÔNG postgres). **Còn:** e2e spec priority-vip-silo-owner chạy khi ShopERP DEBUG · merge develop→main chờ user.
- 2026-12-24: Test gaps plan priority bổ sung xong (35/35 + arch 3/3 + hash 9/9 + regression 449/449) — commit `1018223c`. DPDEFECT shared keyring fix (demo shoperp crash loop) đã implement trong cùng commit — chờ RV window: chạy `migrate-dp-keys.sh` → up compose → verify. Chi tiết: plan file section DPDEFECT.


- **✅ COD RISK CONTROL (Reseller Cấp-1 gaps G1–G5) — 3 lanes parallel, ALL merged main `b4f5e847` (2026-12-29).** BOM `docs/specs/BOM-community-commerce-v2.md` + plan/cards `docs/AI/tasks/cod_risk_control/`. Lane B PR #231 (`5aa8b972`): G1 COD outstanding cap `Community_MaxCodOutstanding` (3tr, 0=off) trong `AcceptOrderAsync` chỉ đơn COD (`PaymentStatus!="Paid"`) + G2 `RemittanceSlaJob` hourly (SLA `Community_RemitSlaHours` 48h, `FraudFlagType.RemittanceOverdue=8` + suspend Shipper role). Lane A PR #232 (`7dcce8d6`): G4 `ResellerPricingException` missing-cost block + G5 OwnerTenantId fallback trong `SnapshotCommerceModeAsync`. Lane C PR #233 (`d3c2fa75`): G3 shipper bond — `ShipperBond=16`/`BondForfeit=17`, `AvailableBalance −= bondHeld` cả GetWallet+RequestWithdrawal, gate `Community_RequireShipperBond`+`Community_ShipperBondAmount` (OFF default), forfeit-first trong SLA job → PlatformWallet, admin `api/admin/community/{id}/bond` deposit/release/GET, Wallet.razor "Ký quỹ COD". 124/124 tests. **Residual: G6 einvoice-issuer verify (Phase V card #5 — chưa làm) + G7 enhancements.** Rollout ops: bật RequireShipperBond sau khi seed bond cho shipper hiện hữu.
- **✅ PRIORITY QC FIX BATCH C1–C7 (2026-12-28) — committed develop `907ed498` trong worktree `Gemini_Windsurf-pr5` (đã push — nằm trong `46e945b2`).** 5 items approved từ QC report `docs/AI/reports/priority-qc-report-2026-12-28.md`: C1 role-gate `PUT features` (Owner/SysAdmin + chặn cross-tenant) · C2 eligibility enforce API-layer (`RequireVipEligibleAsync` trên inbox + mutations + token/push/presentation-checkin, Owner bypass) · C3 `StaffAssistedOnboarding` flag hết write-only (gate panel + ShopERP controller + Gateway internal) · C4+C5 single price source = `PriorityPlanCatalogs` (`SubscribeAsync(period)` → adapter → `SubscribePlanAsync`; PlanCode+credit cho legacy path) · C6 sharing-grant create/reactivate auto-grant consent purpose → Preferences audit đúng · C7 `v@(h.Version)`. Tests: Core 513/513 + ShopERP 167/167 xanh (đã vá ctor tests, SQLite decimal-ORDER-BY, double-seed guard, bUnit gate mock + thêm C3 regression test). Demo PG: 2 pending test subs 12-28 đã soft-expire (Status=3). **RV demo PASS (2026-12-28):** C1 staff PUT features → 403 · owner own-tenant 200 · cross-tenant 403 · C2 non-eligible staff inbox → 403, owner bypass 200 · C3 flag OFF → `onboarding_disabled` 404 (staff+owner) · flag restore OK.
- **✅ BCT COMPLIANCE G1+G2+G3 + QC FIX K1–K6 DONE (2026-12-28).** QC pass theo user guide phát hiện K1–K5 + K6 (stub pages) → fix PR #229 (`8edd47c1`→dev `46e945b2`) deployed demo: owner-only legal-profile (staff 403 ✓) · 12 canonical legal pages (footer render theo `pageKeys` ✓) · combo-buy consent gate ✓ · friendly validation ✓ · K6 re-seed 12 trang NĐ30 thật qua `generate-pages.mjs` ✓. `audit-site.cjs` demo = **0 FAIL**. Report `docs/AI/reports/bct-qc-report-2026-12-28.md`. Còn: G0 business (đối chiếu luật + giá concierge + chọn tenant pilot) → G4.
- **✅ VANAN DEMO HOST LIVE + DEV-ENV READY (2026-12-20).** Full chain `*-demo.timlathay.com` qua CF tunnel → 16 containers healthy. RV sweep 26+17 PASS 0 FAIL. **Session fixes:** O22 env inline-comment pollution (DevToken was LIVE — fixed `92d42837` + fail-closed verified) · O23 khachlink-nginx thiếu `/api/`+`/hubs/` → SignalR 405, order-status sync chỉ 1 chiều (fixed `5bda3f71`, negotiate 200) · cart badge MainLayout `5c697111` (deployed + badge=1 verified) · O24 ATRS WebAuthn Origins thiếu demo domains → passkey login 400 (fixed `e50fb22d`, 5 origins allowlisted, evil.example.com vẫn 400) · **Brevo mail live end-to-end**: account mới `dkkd.vanan@gmail.com` free tier 300/ngày, restricted key `vanan-demo-smtp`, domain `mail.timlathay.com` authenticated (7 DNS records Cloudflare), sender `noreply@mail.timlathay.com` verified, smoke mail vào inbox thật — `BREVO_API_KEY`+`BREVO_SENDER_EMAIL` trong `.env.demo` host (key cũ truncated đã delete). **Seeded:** KhachLinkInstance diemthuong2-demo + metering 100k credits + 2 tenants/5 users/9 products.
- **⚠️ Demo gotchas:** scripts host cần `sed -i 's/\r$//'` sau scp (CRLF) · health check cần retry loop · `~/repo` trên demo KHÔNG phải git repo (chỉ config/deploy/nginx — đồng bộ file bằng scp khi đổi, verify 2026-12-28) · `demo-khachlink-1` đang artifact-mount — revert = compose up không `-f artifacts.yml` · `DevToken__Secret` trống (governance — dev-token 404) · **artifact dir mount shadow file-mount `appsettings.demo.json`** — dev-deploy giờ tự overwrite (fix `e17b6ebd`) · bcrypt phải `$2b$` (BCrypt.Net reject `$2a$` → SaltParse 500) · sqlite3 UPDATE qua 2-shell quoting ăn `$` — pipe SQL qua stdin file · demo sysadmin pass đã reset → `RvDemo2026!x` (RV-only, KHÔNG commit) · demo tenant `be8afcb1-bdd3-4f24-9147-c1568c90b9b9` Priority_Enabled=1 + VIP thresholds 100/500/2000 (pilot) · PG `Customers.DeviceId` cần set cho my-stores (dev-token mint trước khi gán → re-resolve ok).
- **✅ ATRS — Waves 1–5 + Wave 16 guest device identity ALL DEPLOYED + RV PASS.** Wave 5d notifications + metrics, W5c security policy maker-checker, guest recovery cap 3/day. Next: Wave 5 phần còn lại → Wave 6 (ATRS-14 hardening + ATRS-15 rollout).
- **✅ HTX ECONOMIC ENGINE + ADMISSION RULES (2026-12-24/25) — seed full chuỗi kinh tế demo + RV member statement PASS; admission rules DEPLOYED develop `c84b7774` + RV approve-flow PASS đầy đủ.** HTX tenant `3c0b2535-7366-40ea-9e46-6c68bfac5180` seeded đầy đủ: 5 members (4 official + 1 linked), vốn góp 65tr, 9 orders classified (usage 75tr), resolution 2026-Q4 thặng dư 30tr, distribution run **Paid** (voucher `PC-2026-00001` thật + 4-eyes enforced), quỹ chung 9.75tr. **Economic engine UI hiện SystemAdmin-only (pilot ghi hộ)** — Owner HTX chỉ có htx-profile + applications. **Admission rules 3-phase merged main:** `d00987c8` domain `HtxAdmissionRuleSet`+evaluator (15 tests) · `6ea3cf4a` enforcement trong `ApproveAsync` + override audit (9 tests) · `6b6804e8` CRUD service+controller+UI config+rule-check dialog (8+3 tests) · `f1557e4e` fix pre-existing CI fail `BizRegSeed_Backfills` (test seed v1 legacy thay vì SeedVersion — BR-12 versioned-insert semantics). Design: capital commitment nhập post-approve · region rule = soft warning · non-retroactive · Owner HTX tự cấu hình · no-rules→backward compatible. Docs: `docs/guides/htx-user-guide.md` (10 chương, verify theo code thật) · task cards + STRATEGY.md trong `docs/AI/tasks/htx_economic_ui/`. ⚠️ Gotcha: `docker compose` trên demo PHẢI kèm `--env-file deploy/demo/.env.demo` (thiếu → gateway crash Jwt__Secret rỗng).
- **✅ ENTRY POINTS RETENTION — W1+W2+W3 100% done + deployed + RV pass.** `hoptacxa.timlathay.com` live. M1 sàn việc + M2 mua chung ⏸ deferred (user 2026-11-15). Ops còn: hoptacxa icon/branding.
- **✅ CAFE TAKEAWAY — W0–W5 code done + deployed; pivot multi-storefront `/store/{slug}/order`.** Next: L4 RV pilot thật (flag ON, place-order e2e) · FR-PM8 KPI events · W6 dashboard · gates D11/D2/PM7 theo data pilot.
- **✅ CE-2.4 + CE-2.5 membership/collaborator self-service — deployed + RV prod pass.** Residual: `CollaboratorJoinRequest.CustomerId` còn FK cứng kiểu cũ; customer NATS sync miss vào PG chưa điều tra.
- **🚧 BUSINESS REGISTRATION (`feat/bizreg-automation`, worktree `Gemini_Windsurf-bizreg`) — BR-1..BR-6 + BR-9 Phase 1-4 done, merged + deployed.** portal-fill.js v4 (DN/HKD/HTX maps). **Còn:** RV thật trên cổng cần session VNeID của user · mail lane live (3 mail ingested) · L4/5 UI RV cần dev-token window.
- **🚧 GUARD OFFLINE-FIRST + DELIVERY EVIDENCE — merged + deployed (flags OFF).** D1 evidence + D2 clip + D3 video + D4/D5 owner review code done + RV API pass. **Còn:** edge box ffmpeg + `record:true` + clip RV e2e · camera packing thật · shipper upload QR · rate-cards đã seed MeterOnly. ⚠️ WASM trimmed PHẢI `NullabilityInfoContextSupport`. ⚠️ R2 lifecycle `expire-delivery-evidence-30d` đã set.
- **🚧 DV-1 CUSTOMER DOCUMENT VAULT — code done (Phase 0–3: vault dedup + presign-at-read + AES-256-GCM opt-in + retention worker dry-run + admin review UI).** Còn: RV prod migration + Phase 3 bật encryption key khi muốn.
- **✅ ACCOUNTING SPLIT — SRS v1.1 FR-1..4 done (acc VM backup GCS + reconcile runbook).** **⏰ CLEANUP DEADLINE 2026-03-02:** slim VanAnDbContext + drop 18 bảng accounting legacy + PendingInvoiceQueue. Trước đó: F2 degrade test (cần user duyệt).
- **⚠️ Pre-existing issues:** `metering.khachvip.online/health` 000 + voice 404 (ngoài scope, check riêng) · CI `DirQr` 3 fails (`c6728837`) · flake `RealtimeChatPanelKnowledgeSuggestTests` · `AM-S24` impersonation (đã fix assert 2026-12-16).

---
- **2026-12-22 — PR5C review follow-up (2 deferred findings) MERGED vào develop (`0cce5fc6`)**: ① cash customers giờ thấy "Phí dịch vụ ưu tiên" trên OrderTracking (tracking projection expose `PriorityServiceFee` đã persist sẵn); ② admin privacy review có cột "Lời nhắn khách" (CustomerNote qua `PrivacyRequestDto` + mapping). Tests: 7/7 PublicOrdersController + 4/4 bUnit privacy. CI + CD Dev xanh; demo host auto-update image mới. Lưu ý: Accounting Tests workflow bị cancel do timeout 40min pre-existing (đã document trong workflow, không liên quan change).

- **2026-12-25 — PR-B magic QR onboarding MERGED develop (`14a5b732`) — hoàn tất spine A+C+D+B** theo `priority-vip-operations-flow-plan.md`: A (entry priority-demo LIVE + returnUrl login + OAuth bridge) `1af37cd2`/`e46c257a` · C (server-side session auto-resolution + staff lên order hộ từ inbox + inbox order tracking) `3e4aa99a` · D (phân luồng cứng VipStaffAssignment) `e3f9e538` · B (PriorityBootstrapToken single-use TTL + mint/consume + magic page auto-login không OTP + auto opt-in + subscribe lúc consume + returnUrl về check-in) `14a5b732`. Tests: 467/467 core + 166/166 ShopERP + 9/9 bootstrap + 40/40 onboarding chain. **⚠️ Ops: owner PHẢI flag ≥1 nhân viên VIP tại /admin/users sau deploy** (PR-D hard routing — inbox rỗng nếu không có ai được flag). Còn: CI/CD xanh → images deploy → RV e2e spine trên demo host (quét QR → check-in → alert → order hộ → fee 20k → checkout + magic QR first-time).

## 3b. HTX QC Pass theo user-guide (2026-12-25) — coverage ~95%, 14 tickets filed

**Batch fixes merged main:** batch 1 `fix/htx-qc-p1` (PR #223: #218 UI tạo tenant HTX, #219 Razor literal, #220 maker-checker fail-loud, #221 flag-stamping, #222 fund auto-post+delete draft NQ) · batch 2 `fix/htx-qc-batch2` (PR #224: #210 OTP verification thật, #213 anti-gaming 409, #215 member registry UX + edit capital, #216 dropdown HTX, #217 FormatApiError). User guide updated `b30f170e`. **⏸️ CD prod DEFERRED — GCP `vanan-prod` billing OFF (VPS suspended, prod down) — chờ user re-enable rồi `gh run rerun`.**

**Dashboard member Phase 1 ✅ `c3627ef2` (2026-12-26):** money story waterfall trên `/coop/statement` — `MemberMoneyStoryDto` + run mới nhất/Estimated-theo-NQ + TNCN/thực nhận + points context (UsageWeight/LaborWeight/TotalUsage/TotalLabor) + marginal simulator. 13/13 MemberStatement + 7/7 CoopStatement tests. Task card `docs/AI/tasks/htx_economic_ui/task_htx_member_dashboard.md` — Phase 2 (action center+notif) + Phase 3 (GroupOffer) chưa làm.

**Member-as-User Phase 1 ✅ `a57be166` + Phase 2 🚧 `222c05db` (2026-12-26/30):** member có login thật — `UserRole.HtxMember=8` + `Member.MemberUserId` + `MustChangePassword` + migration `20261226183919_AddMemberUserAccount` (PG). Provision `POST /{id}/account` (+`/reprovision` reset cùng user row) → `mem-{membernumber}` + `Demo@2026` + forced change đầu login. Member endpoints `/api/membership/members/me` + `/api/member/me/statement|transactions` (policy `HtxMember`). P2 shipped: officer member-row actions trên `/admin/membership` (Cấp TK/Reset MK/Xem hộ modal) + `GET /{id}/statement` officer-scoped + `/htx/me` landing tối thiểu (policy `HtxMemberOnly`, Sitemap redirect, nav "HTX của tôi" ẩn merchant screens) + `MemberPortalApiClient` + `deploy/demo/CREDENTIALS.md`. 18/18 MemberStatement + 3/3 bUnit. **Surface chốt:** portal `hoptacxa.timlathay.com` = canonical member surface (OTP) — action center + GroupOffer build ở đây, KHÔNG ShopERP dashboard. **Chờ deploy:** provision e2e + seed 2 officer + 3 member accounts (instance `hoptacxa` ĐÃ có trên demo — verify 2026-12-28, #209 closable). ⚠️ `DemoUserConfiguration` shared PG+SQLite — kiểm tra ShopERPDbContext cần SQLite migration cho `MustChangePassword` hay không.

QC test toàn bộ guide `docs/guides/htx-user-guide.md` trên demo. **14 issues vào Project #2 Backlog**: #209 P1 (demo thiếu instance HTX → portal entry không render) · #210 P0 (guest chưa OTP nộp hồ sơ được Level1Otp) · #211 P2 (thiếu CharterUrl) · #212 closed (accounts) · #213 P1 (duyệt đơn khi đã là member → 500) · #214 P2 (UI polish) · #215 P1 (members page thiếu tên/JoinedAt/edit capital) · #216 P2 (governance trống + RV tenant artifacts — root cause corrected: 4 tenants trùng tên thật trong DB) · #217 P1 (error lộ raw JSON + internal URL — systemic, fix ở API client layer) · **#218 P1 (KHÔNG có UI tạo tenant HTX — cả 2 form hardcode Company/HKD → toàn bộ 7.1 không self-service được)** · #219 P2 (Razor email-pattern bug `v@d.TemplateVersion` render literal — fix `v@(d.TemplateVersion)`) · **#220 P1 (maker-checker VÔ HIỆU — cùng 1 sysadmin generate+approve được; guard domain tồn tại nhưng identity propagation không ổn định: Computed≠Approved user id cho cùng 1 người; cần investigation JWT sub cho platform admin)** · **#221 P1 (order flag-stamping chỉ resolve member qua tenant-ownership, bỏ sót individual members + không check MembershipType → hạch toán sai 511/512 hệ thống — root cause của mọi reconcile mismatch)** · #222 P2 (fund auto-posting gap + draft NQ không xóa được + clarify sàn quỹ validation).

**PASS đáng chú ý**: full chain 7.3 chạy được end-to-end trên UI thật (draft NQ → Kiểm tra validation pháp lý 5 cảnh báo chính xác → approve → generate run → approve run → voucher PC-2026-00002 tự sinh → mark Paid) · cross-system consistency tuyệt đối (statement↔patronage↔fund↔run khớp từng đồng) · config Điều lệ validation+versioning+audit · governance nhiệm kỳ/chức danh mutation pass (đã seed Nhiệm kỳ I + Chủ tịch HĐQT cho demo) · dossier generation sinh .docx thật với hash + disclaimer pháp chế · guard CE-1.2/CE-3 immutability chặn đúng · admission rules override audit persisted.

**Demo data thay đổi trong QC (append-only, KHÔNG xóa)**: capital entry 1tr MEM-HTX-000006 · thu PlatformFee 500k · NQ draft 2027-Q1 (5% — có cảnh báo, cố ý không approve) · NQ 2027-Q2 approved + run Paid với voucher PC-2026-00002 (evidence cho #220 — giữ lại) · fund entry +2tr Q2 · config version mới effective 2026-12-25 (same values) · nhiệm kỳ I 2026-2030 + chức danh Chủ tịch HTX-2026-0001.

**Chưa test được**: 7.4 dissolution execution (destructive — chỉ verify UI presence) · maker-checker positive 2-user (demo chỉ có 1 sysadmin) · fresh-order flag test (moot — #221 đã explain) · validation <5 members negative (cần HTX có profile nhưng ít member — code xác nhận tồn tại ở NewHtxStrategy G10).

## 4. Next Actions

| # | Việc | Context |
|---|---|---|
| 0 | ~~Customer CRM L1+L2+L3 (CRM-0..5)~~ ✅ DONE 2027-01-01 — `ea27f8ec`+`2f706b09`, deployed demo + **RV browser PASS**: retention strip 6 chips (Khách mới 50) · tag filter→50 rows · Customer 360 (8 đơn thật, ghi chú, điểm) · promo perf "0/1 · 0 quay lại (0%)" · recipient→customer link 2 chiều · composer "Thưởng kèm" Không/Điểm/Voucher · migration drift-stripped (không drop bảng credential) · PromoCampaignJob toggle-check ERR = pre-existing (ko mint được admin token trong background). **QC theo guide v1.4 (`03dbcbd7`): 12 PASS·2 FAIL·1 BLOCKED → fix `3bc3cb81` deployed + re-verify PASS:** BUG-1 HIGH cross-tenant leak (ShopERPDbContext ko có global TenantId filter → CustomerRepository scope theo ITenantProvider khi HasTenant — list 56→50, IDOR 360 blocked) + BUG-2 default "Sinh nhật tháng này" làm list trống (→ default "Tất cả") · +6 tenant-scope tests. **Tenant-leak audit CLOSED `f1be156b`** — cùng pattern `ScopeToCurrentTenant` áp cho PromoCampaign/Redemption/Mission/LoyaltyRewards/PushSubscription/Order repos + Combos/CustomerOrders/CustomerContext controllers (+15 tests, 15/15); TD-TENANT-LEAK-001 superseded. **BLOCKER-1 CLOSED `c97ec6a9`** — background toggle check fail-open khi Gateway admin token ko mint được (kill-switch, ko phải security gate; +2 tests). **E2E ĐÓNG VÒNG trên demo (2027-01-01):** job gửi 2 campaign thật 21/21 · points +10 qua Gateway ledger (balance 7330) · voucher CMP-* Active +30d + RedemptionRecord Fulfilled/Campaign/0pts + recipient.VoucherId · post-scoping campaign Completed 1/1 · UI list 50 + campaigns 2 rows giữ đúng tenant. QC verdict nâng **GO** | `docs/AI/tasks/customer_crm/` |
| 0 | ~~Customer Privacy Visibility PV0–PV2~~ ✅ DONE 2027-01-01 — deployed demo + **RV 17 PASS·0 FAIL** + 3 RV-found bugs fixed (`a1155e0c`,`7634f616`,`2534da43`); CD Multi-VPS SSH timeout = infra flake (prod VPS down) | `docs/AI/tasks/customer_privacy/` |
| 0 | ~~Priority C1–C7~~ ✅ DONE 2026-12-28 — push `46e945b2` + deploy + RV PASS (C1/C2/C3); C4–C7 service-level đã cover bằng tests | develop `46e945b2` |
| 0.5 | ~~BCT Compliance G1–G3 + QC fix~~ ✅ DONE 2026-12-28 — audit demo 0 FAIL; còn G0 business + G4 pilot | task card `docs/AI/tasks/bct_compliance/task_bct_concierge_mvp.md` |
| 1 | **HTX member-as-User Phase 2** — ShopERP `/htx/me` dashboard + nav filter + officer actions + seed creds doc · sau đó dashboard P2/3 (action center, GroupOffer) · **CD prod blocked: GCP billing `vanan-prod`** | xem mục 3b |
| 1 | ~~HTX admission rules~~ ✅ DONE 2026-12-25 — develop `c84b7774` + RV pass | backward-compat 200 · rule-check blocker · 409 enforcement · override+audit persisted · rule CRUD round-trip — chi tiết task card |
| 2 | **VANAN PRIORITY PR3C+** | cards `docs/AI/tasks/vanan_priority/` — PR2D/E/F/PR3A done + RV demo |
| 3 | **BC3 combo pilot** | Tingee merchant + purchase→redeem e2e + QR camera test; đổi `.env.test` KHACHLINK_URL |
| 4 | **Dev-env deferred items** | theo `docs/AI/plans/dev-environment-plan.md` Phase 3–4 khi cần |
| 5 | **Identity roadmap** | ID-P1 → MFA-1 → P4 → AF1 → ID-P2 (cards approved) |
| 6 | **BizReg portal RV thật** | cần user VNeID session trên dkkd.gov.vn |
| 7 | **Voice manual real-call RV** | user device, 2 browser; sau đó ≥100 calls pilot |
| 8 | **Edge-Cell latency probe → D-3** | WG tunnel RTT/loss giờ cao điểm |
| 9 | **Guard/delivery edge ops** | ffmpeg record:true + clip e2e + camera thật |
| 10 | **TenantAI CP1 deploy** | cần user provision VPS + secrets |
| 11 | **DV-1 RV prod** | migration apply + smoke |
| 12 | **Cafe takeaway L4 pilot** | flag ON thật trên Vạn An Cafe |
| 13 | **⏰ 2026-03-02 cleanup** | F2 degrade test trước; slim DbContext + drop legacy tables |

**Ops notes:** owner JWT mint on-box = openssl HS256 + `JWT_SECRET_KEY` từ `.env.gateway` · metering sqlite3 trên `vanan-metering` host `/var/lib/docker/volumes/vanan-metering_metering-data/_data/metering.db` · BCrypt chỉ nhận `$2a$` (`$2b$`→500) · `$2a$` hash không inline qua ssh (shell ăn `$`) — scp script · rv account `rv-sysadmin@vanan.vn` disposable · dev-token window: inline env → verify 404 sau + log `task_card_04`.

---

## 5. Active Architecture Decisions

| Decision | Lý do |
|---|---|
| Gateway = Order Creator + Routed Async Delivery (Option C) | Multi-VPS, PG source of truth, NATS routed by ShopInstanceId |
| ShopERP = SQLite (Business) + PG (Accounting) | ADR-001 accounting always online |
| `AccountingEntry` immutable + Reversal | Audit trail |
| Loyalty Alliance = Option B (HTTP proxy + cache) | ShopERP không connect PG trực tiếp |
| Accounting GIỮ centralized trong edge-cell | §16.9 — KHÔNG shard xuống box |
| Directory SSR separate container | <1s SSR load cho Directory-profile |
| Demo host = dev environment | artifact-mount inner loop <4 phút, CI-image giữ cho demo/delivery |

**Deployment Modes:** SaaS (`docker-compose.prod.yml`) ‖ Edge (`docker-compose.edge.yml`) ‖ Demo (`deploy/demo/docker-compose.demo.yml` + `.artifacts.yml` opt-in).

---

## 6. History Log

See `docs/AI/project_state_archive.md` (full history + 2026-12-20 pre-compression snapshot) + `git log`.

---

## 7. Active Files Reference

| File | Role |
|---|---|
| `deploy/demo/{dev-deploy,dev-backup}.sh` + `docker-compose.artifacts.yml` | Dev inner-loop (NEW 2026-12-20) |
| `docs/AI/plans/dev-environment-plan.md` | Dev-env plan (Phase 2 done, rest deferred) |
| `deploy/demo/windows/mass-provision.md` | Demo clone runbook + obstacle registry O1–O24 |
| `6_Testing/rv-scripts/demo-rv-{sweep,internal}.{mjs,sh}` | Demo RV suite |
| `tools/bct/` + `6_Testing/rv-scripts/bct-rv-sweep.mjs` | BCT ops tooling + RV sweep (untracked) |
| `docs/AI/tasks/bct_compliance/` + `docs/specs/SRS_BCT_Compliance_v1.0.md` | BCT card + spec (approved 2026-12-27) |
| `docs/AI/tasks/vanan_priority/` | Priority cards (15) — next PR2D |
| `docs/AI/tasks/identity/` | Identity cards (ID-P1/MFA-1/P4/AF1 approved) |
| `docs/AI/tasks/edge_cell_model/` | S0–S2 cards |
| `docs/AI/tasks/business_registration/` | BR-1..BR-6 + BR-9 portal-fill |
| `docs/specs/SRS_*` | Specs (Priority v2.0, Breakfast Combo, EdgeCell, Guard, Voice, Identity, BizReg…) |

---

## 8. Architecture Quick Reference

```
SaaS:  KhachLink(5002) → Gateway(5001) → ShopERP(5003) → SQLite
                            ↓ [CoreHub in-proc] → PostgreSQL
Edge:  Server A: ShopERP+SQLite+NATS-worker ⇄ Server B: Gateway+PG+KhachLink
Demo:  CF tunnel → nginx → demo-* containers (gateway, shoperp, khachlink,
       directory, atrs, voice, metering, tenantai, postgres, nats, sqlite…)
```

**Auth:** Cookie (Blazor Server) + JWT Bearer + customer token + passkey (ATRS). `DevLoginController` `#if DEBUG` cho E2E.

---

## 9. AI Health Check

- **Assumptions:** 0
- **Verified Facts:** Branch `main` @ `b26eb13d` · demo host dev-env live · Devin Cloud blueprint builds clean (Linux) · BCT G1 cloud session running
- **Open Questions:** 4 (metering/voice health prod · token portability multi-VPS · Turnstile keys chưa config · PlatformAccountingTenantId chưa config)
- **Gate 6:** ✅ CLEAR

---

## PR6F STATUS — 2026-12-24 (ONB-4 gift VIP, backend+UI xong chua push)

DONE:
- PriorityGiftCode entity (global, PG-only): code XXXXX-XXXXX alphabet khong nham lan
  (32 chars, 50 bits entropy), single-use, claim window 30d, lazy expiry.
- PriorityGiftService: create (mechanism gate + plan validate) -> payment link ref
  PG{giftId} -> webhook confirm -> claimable -> redeem kich hoat subscription+credit
  cho NGUOI NHAN (mirror purchase activation, overlap reject already_subscribed).
- GatewayPayment.CreateForGift + ReferenceType priority-gift + webhook dispatch nhanh
  rieng trong PaymentGatewayService (serviceProvider optional pattern nhu subscription).
- Endpoints: POST /api/v1/priority/gifts, GET /{code} public no-PII, POST /{code}/redeem
  — X-Customer-Token boundary, rate-limit priority-write.
- KhachLink UI: nut "Tang" trong PriorityPlanPicker (hien ma + link thanh toan inline,
  ma luu trong notification inbox), trang /priority/claim/{code} public info + redeem.
- Migration PG 20261224000224 sach (1 table + 3 index).

TESTS: 10/10 PriorityGiftTests (create format+pending · payment confirm+replay · redeem
happy full chain subscription/credit/membership · wrong code · twice rejected · expired ·
pending-payment reject · active-sub reject gift van claimable · mechanism gate · info
no-PII normalize). Builds Gateway+KhachLink+CoreHub xanh.

## PHONE-HASH FIX — 2026-12-23 (latent encryption bug fix dung cach)

ROOT CAUSE: Customers.PhoneNumber encrypt random-IV DataProtection -> ciphertext khac
nhau moi lan encrypt -> MOI SQL equality khong bao gio match. Latent tu Wave 2 PII —
anh huong GetByPhoneAsync, lead conversion, onboarding/staff-checkin resolution.

FIX (DONE, chua push):
- Customer.PhoneNumberHash = HMAC-SHA256 hex cua canonical tail-9 digits (bat bien
  giua cac format 0xxx/84xxx/+84xxx) — deterministic lookup key, non-unique index.
- PhoneHashAccessor (static, pattern DataProtectionProviderAccessor) — key config
  Security:PhoneHashKey (env Security__PhoneHashKey), dev fallback deterministic.
  PRODUCTION PHAI SET key + giu nguyen — doi key = invalidate toan bo column.
- SaveChanges hook auto-compute o CA VanAnDbContext (PG) lan ShopERPDbContext (SQLite).
- Backfill startup idempotent (Gateway PG + ShopERP ca 2 stores) — rows legacy null
  hash duoc va; rows phone invalid (<9 digits) van null (khong lookup duoc — dung).
- Lookups rewrite: CustomerRepository.GetByPhoneAsync, staff-checkin, onboarding
  controller — exact-match 1 hash value. LeadConversion toi uu tu full-scan sang hash.
- Migrations PG 20261223230159 + SQLite 20261223231242 (sach: 1 col + 1 index).

TESTS: 7/7 PhoneHashLookupTests (auto-compute/multi-format/wrong-phone/update recompute/
edge cases/null-hash/backfill) + regression 525/525 priority+customer+lead PASS.

DEPLOY NOTE: env.demo.example da co comment huong dan Security__PhoneHashKey.

## PR6E STATUS — 2026-12-23 (CI-C geofence + CI-D staff check-in, commit d4f64658)

DONE:
- CI-D: PriorityStaffCheckinService (double-gate VIP+eligibility, audit append-only,
  rate-limit), internal endpoint, ShopERP proxy+panel "Check-in ho", migration PG
  AddPriorityStaffCheckinAudit. Tests 9/9.
- CI-C: PriorityGeofenceBanner trong Store.razor — no-prompt geolocation, 500m,
  dedupe 4h, fail-open an. vananPWA.getPositionIfGranted.
- Regression priority suite 404/404 PASS.

ROOT-CAUSE FIX QUAN TRONG (latent bug toan he thong):
- Customers.PhoneNumber encrypt random-IV DataProtection -> MOI SQL equality tren
  cot nay khong bao gio match (verified empirically — ke ca GetByPhoneAsync hien co).
- Fix hien tai: full-scan decrypt in-memory + match tail-9 digits (pilot scale nho).
- TECH-DEBT: hash-lookup column (HMAC deterministic) cho scale — migration + backfill
  + tat ca write paths. Nen lam truoc khi customer base lon len.

TREO: RV demo host (Tailscale bootstrap) — gom PR6C+PR6D+PR6E. Con lai: PR6F.

## 10. Maintenance Log

> Full log: `docs/AI/project_state_archive.md`

* **2026-12-28 (HTX docs↔code↔demo đối chiếu + fix + deploy):** review 15 findings → implement: PR #230 merge develop→main `56f9cb16` (đồng bộ member-as-User P1/P2 + BCT lên main; Priority C1–C7 lên main) · `44502b9d` charity link config-driven (`HtxPortal:CharityStorefrontUrl`, demo → `trading-demo`) + members endpoint check HTX Tenant.Active + guide v1.1 · develop FF `56f9cb16` → CD Dev build :dev → demo host auto-pull, gateway/shoperp/khachlink restart · seed 2 tenant-member (Vạn An Cafe + Trading) vào HTX `3c0b2535` → `memberCount=2` · RV pass: portal "Cửa hàng thành viên" 2 cards `/store/van-an-{cafe,trading}`, charity link đúng demo domain, `/api/membership/members/{id}/account` + `/htx/me` live (302→Login).
* **2026-12-29 (comms QC pass — manual end-to-end trên demo `:dev`):** personas thật (buyer/shipper/staff/salesman) qua UI — verified: 3-party order thread · staff "Liên lạc" card + shipper GPS map · buyer tracking (map + live ping) · salesman↔referred-customer thread (spam-gate `ReferredCustomerId!=null` deny 403 · third-party deny 403) · LEGACY-HUB telemetry firing. **Bugs found → PR #237 `f7b42f2e` merged:** B1 `my-deliveries` thiếu `IgnoreQueryFilters` → [] → shipper page không resume/GPS chết sau reload · B2 `orders/{id}/tracking` chỉ đọc DeliveryTaskId-keyed pings → `shipperLat:null` (fix match cả SubjectType=Order) · B7 status pushes chỉ lên legacy `/hubs/location` → mirror sang `loc_Order_{id}` + gỡ legacy conn khỏi OrderTracking.razor · B8 shipper vị trí raw-coords → ghim 🛵 + tuổi ping tương đối. **Backlog (chưa fix):** B4 shipper page hard-require geolocation · B5 shipper chat "Offline (HTTP only)" 1 lần · B6 đơn DELIVERY thiếu DeliveryLat/Lng · B3-diagnosis: "Phiên đã hết hạn" = Blazor circuit-rejected sau container restart (không phải JWT). Gotcha: KhachLink identity key = `customer_token` (không phải `customerToken`) — swap sai key → tin stamp nhầm persona.
* **2026-12-29 (cod_risk_control + comms_matrix — 2 plans hoàn tất):** 8 cards merged main qua 6 PRs (#231–#236) — 3-lane worktree parallel (`-laneA/B/C`, `-comms/comms2/comms3`), mỗi lane 1 background subagent, merge qua `gh api` (worktree chặn `gh pr merge`). COD: cap+SLA-job+shipper-bond+cost-price-block+tenantid-fallback. Comms: staff-join-order-comms + salesman subject + legacy-hub telemetry + livechat gate + voice ops runbook.
* **2026-12-28 (HTX docs↔code↔demo audit + unify merge):** đối chiếu `docs/HopTacXa` với codebase + demo host → 15 sai lệch · merge develop→main (`2ef4f12d`, 21 conflicts resolved, build 0-err, tests 257/257) · fixes `44502b9d` (charity link config-driven, members endpoint tenant-status, portal guide v1.1) · instance hoptacxa đã có trên demo (#209 closable) · `~/repo` không phải git repo.
* **2026-12-28 (HTX deploy + seed + RV pass):** PR #230 merged → main/develop đồng bộ `56f9cb16` → CD Dev build :dev → dev-watch auto-pull, gateway/shoperp/khachlink restart · seed 2 tenant-member (Vạn An Cafe + Trading) vào HTX `3c0b2535` → `memberCount=2`, portal "Cửa hàng thành viên" 2 cards · charity link → `trading-demo` (scp `khachlink-appsettings.demo.json` lên host — `~/repo` không tự sync) · member-as-User endpoints live · `7a1bb6ef` page title portal theo instance Label (editable /admin/khachlink-instances).
* **2026-12-28 (Priority QC fix batch C1–C7):** implement 5 items approved trên develop `907ed498` (worktree pr5) — security C1/C2, flag-gate C3, single-price-source C4+C5, consent/audit C6, Razor C7 · tests 680 xanh · demo PG 2 pending test subs expired · chờ push + deploy + RV.
* **2026-12-27 (BCT COMPLIANCE kickoff):** khảo sát repo skill `thong-bao-website-bct` → cài vào `.devin/skills/` · SRS + master plan + task card approved `b26eb13d` (concierge-first, tenant Vạn An, KhachLink storefront) · Devin Cloud blueprint verify: Linux build VanAn.sln 0-error, vá powershell MS-repo + dotnet-ef `8.*` · dispatch G1 cloud session `68c80276` (Domain+Gateway) · local: `tools/bct/` + RV sweep script (untracked).
* **2026-12-27 (VIP Silo done + 4 bug fixes từ RV):** feature/vip-silo → develop FF `97f56694` (PR7A–F, ~107 tests mới) · RV API chain PASS toàn bộ trên demo · browser RV (Devin tab) verify CTA/picker/wallet/checkout · fixes `7a1c315a` `6a5d1971` `4d1cbcc6` `3c93128f` `1d9e7039` · QC env plan + 3 task cards `47870d9c` · deploy lessons `f5022ef5` · CI đỏ 2 commit do T2 (đã fix).
* **2026-12-24 (HTX economic seed + admission rules feature):** seed full chuỗi kinh tế HTX demo + RV member statement pass (positive+negative asserts) · user guide 10 chương verify-theo-code · RV audit phát hiện + sửa 8 findings (2 false-positive do grep methodology — URLs nằm trong API client không phải razor) · admission rules 3-phase merged main (`d00987c8`/`6ea3cf4a`/`6b6804e8`) + bizreg test fix `f1557e4e` · chờ CI xanh → cherry-pick develop.
* **2026-12-21 (PR3A/PR3B/PR4B + realtime fix):** Priority Phase 3 done flag-off + PR4B RV pass — details in section 2. Realtime chat ShopERP↔KhachLink domain-agnostic fix `201969e3` (`Gateway:BaseUrl` config override, no domain hardcode).
* **2026-12-20 (DEMO → DEV ENV + session fixes):** dev inner-loop core shipped (`082247b2` + plan `c03ed9e9`) · O22 env comment-pollution + DevToken LIVE fix (`92d42837`) · O23 order realtime sync fix (`5bda3f71`) · cart badge `5c697111` · O24 WebAuthn demo origins (`e50fb22d`) · Brevo account+domain+sender verified end-to-end (`c4919e22`) · **state file compressed 573→~150 lines + full snapshot archived.**
* **2026-12-19 (VANAN DEMO HOST LIVE):** Debian 13 unattended trên HP 4GB + CF tunnel · mass-provision + firstboot + make-demo-usb v3 · RV sweep 26+17 PASS · seeding done (instance + metering 100k + tenants).
* **2026-12-15 (PRIORITY SRS v2.0 + 13 cards):** consent engine PR1A–D implemented + RV prod; PR2A/B/C done 16/12.

> **Last Updated:** 2027-01-02 · **Current Branch:** `main` @ `c7d5b19e` (Accounting QC loop closed — 4 P0/P1 bugs fixed+RV, verdict GO có điều kiện) · `develop` synced


---

## PR6D STATUS — 2026-12-23 (staff-assisted onboarding ONB-3, backend+UI xong chưa push)

### User decisions đã chốt (không hỏi lại)
- Grant = **credit 50k/30d + membership trial 30 ngày** (cả 2)
- Quota **20 grants/tenant/tháng** (không phải 10 như plan gốc), owner-only, reason ≥10 ký tự
- Configurable qua SystemSettings: `priority.grant.monthly_quota` / `priority.grant.credit_vnd` / `priority.grant.credit_days` / `priority.grant.membership_days`

### Đã implement (CHƯA COMMIT)
1. `PriorityGrantService` (CoreHub) — quota enforcement per tenant/tháng, abuse guards (already_active, already_granted_this_month cross-tenant), grant → membership Premium Active + sub Active 30d + wallet.GrantPromotionalAsync (idempotent grant:{subId}) + EmitMembershipChanged + notification
2. Wallet: `GrantPromotionalAsync` — lot kind Adjustment, key `grant:{grantId}`
3. Gateway `InternalPriorityOnboardingController` [InternalApiKey]: POST onboarding-links (resolve customer by phone — digits tail-9 match) + POST grants + GET grants/quota + GET grants (tenantId rỗng = cross-tenant cho SystemAdmin)
4. ShopERP `PriorityOnboardingController` [Authorize Owner,Staff]: thin proxy, grant owner-only (403), feature-gate Priority_Enabled (T7), PII minimization — không trả customerId về browser (T6)
5. `PriorityOnboardingGatewayClient` fail-safe + DI cả 2 phía
6. Counter UI `PriorityOnboardingPanel.razor` wired vào CustomerContextPage: SĐT → plan buttons → QR (vananQR vendored) + owner grant section có quota badge — self-contained fail-open
7. Migration `20261223131815_AddPriorityGrantAudit` (PG) — 3 cột nullable, verified sạch
8. Tests `PriorityGrantTests` 9/9 xanh: happy path audit đầy đủ · reason ngắn · quota exceeded · quota per-tenant · reset tháng sau · already_active · grant-tháng guard · audit list filter · credit idempotent

### Còn lại
- SystemAdmin cross-tenant audit UI (internal endpoint đã sẵn)
- Rate-limit staff endpoint (plan item 6 — deferred, internal+auth boundary đã đủ cho pilot)
- T1 sale-link confirm E2E + T2 role-matrix bUnit — có thể bổ sung
- RV demo (blocked Tailscale bootstrap như PR6C)

### Lesson mới
- `dotnet ef migrations add` cho PG context: `--project 3_CoreHub --startup-project 2_Gateway --context VanAn.CoreHub.Infrastructure.VanAnDbContext --output-dir Infrastructure/Migrations` (multi-context → bắt buộc --context)
- Phone matching VN: digits-only + so 9 số cuối (bất biến 0xxx/+84xxx/84xxx)

## RESUME POINT — 2026-12-23 (PR6C prepaid wallet, user tắt máy giữa chừng)

> **✅ HOÀN TẤT + PUSHED `442e788b` (2026-12-23).** Toàn bộ backend PR6C1-3: wallet/grant/burn/expiry + plan purchase + NATS burn subscriber + tenant pricing sync + expiry worker + admin API + seed script. Tests 29/29 xanh (wallet 12 + purchase 9 + burn 8). Còn lại: (1) RV demo host sau deploy — seed plans + e2e mua vé → check-in trừ credit; (2) PR6C-UI plan picker KhachLink + wallet view + tenant owner fee/discount inputs (defer); (3) flake T41/T28b fail intermittent full-suite parallel nhưng pass 6/6 isolated — pre-existing parallelism bug (rule T3), cần xử lý riêng.
>
> **PR6C-UI (2026-12-23 chiều):** plan picker + wallet card KhachLink (self-contained, fail-open) + tenant owner VIP pricing inputs `/settings/priority` + interface `SetVipCheckinPricingAsync`. bUnit 3/3 xanh (render/save-persist/validation — seed tenant FK lesson). KhachLink không có bUnit infra — UI thin, logic server đã cover 29/29. Demo RV vẫn blocked: không có đường remote vào HP PC (SSH LAN-only by design, VPS prod khác hệ) — chờ Tailscale bootstrap 1 lần.


### User decisions đã chốt (QUAN TRỌNG — không hỏi lại)
- Vé pilot = **credit trả trước 50k, hết hạn 7 ngày** — cùng model ví với membership (user chọn qua ask_user_question)
- Membership: annual 1.9tr / monthly 300k — nạp credit, KHÔNG hoàn tiền, rollover, KHÔNG x1.5 (đã hủy), KHÔNG lãi
- Discount: annual passholder giảm 10–15% phí check-in, mức do tenant thiết lập
- Settlement Vạn An ↔ tenant định kỳ tuần/tháng — **user defer: làm ví trước, settlement sau**
- Thuật ngữ: CẤM "ký quỹ/tiền gửi/lãi" — gọi "nạp credit VIP"
- OQ-3: grant = chi phí marketing tenant, platform audit-only

### Đã xong trong session này (CHƯA COMMIT — files trên disk)
1. `docs/specs/SRS_VanAn_Priority_v2.2_Prepaid_Wallet.md` — spec đầy đủ 11 sections, AC-2.2.x, phasing PR6C1-4
2. Domain.cs: 3 entities mới `PriorityCreditAccount` + `PriorityCreditLedger` (append-only) + `PriorityCreditLot` (FEFO) + enums (CreditExpiryPolicy/CreditLedgerKind/CreditLotStatus) — insert trước StaffPushSubscription section (~line 8180). PlanCatalog extended: ExpiryPolicy/GrantsAnnualDiscount/SortOrder (ctor + Update optional params)
3. `3_CoreHub/Infrastructure/Configurations/PriorityCreditWalletConfiguration.cs` — 3 EF configs (unique CustomerId, unique IdempotencyKey, settlement index)
4. DbSet wired: IVanAnDbContext + VanAnDbContext + ShopERPDbContext Ignore x3
5. `3_CoreHub/Services/Priority/PriorityCreditWalletService.cs` — Grant/Burn(FEFO, expired-lot-excluded, zero-burn→Skipped)/ExpireDueLots, idempotent keys purchase:{paymentId} / burn:{sessionId}:{lotId} / expiry:{lotId}
6. `6_Tests/VanAn.Core.Tests/Priority/PriorityCreditWalletTests.cs` — 12 tests T1-T12

### VIỆC TIẾP THEO KHI RESUME (theo thứ tự)
1. ~~dotnet build 3_CoreHub~~ — **ĐÃ XANH (Build succeeded)** — resume bắt đầu từ bước 2
2. Tạo PG migration: entities mới + PlanCatalog 3 cột mới (pattern: `3_CoreHub/Infrastructure/Migrations/20261223004531_*` — cần tìm lại lệnh ef đúng, có thể `dotnet ef migrations add AddPriorityCreditWallet --project 3_CoreHub --startup-project 2_Gateway` — kiểm tra cách migration trước đó tạo)
3. Chạy `dotnet test 6_Tests/VanAn.Core.Tests --filter PriorityCreditWallet` — expect 12/12
4. PR6C2: SubscribePlanAsync(planCode) trong PrioritySubscriptionService + grant credit trong HandlePaymentConfirmedAsync + PlanCode/DurationDays snapshot columns trên PrioritySubscription + vé không grace/renew (AutoRenew=false)
5. PR6C3: burn hook vào check-in flow + TenantPriorityConfig.VipCheckinFeeVnd/AnnualDiscountPercent + tenant UI
6. Seed 3 plans (vip-ticket-week 50k/7d, vip-member-monthly 300k/30d NeverExpires, vip-member-annual 1.9tr/365d NeverExpires+discount) — pattern seed-metering.sh
7. CI trạng thái cuối: PR6A+PR6B push c024259c CI+CD Dev đã SUCCESS, demo host chưa verify được (SSH timeout transient) — retry ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146
8. Accounting Tests workflow pre-existing cancel bug — user chưa trả lời có fix không

### Todo list còn lại
PR6C1 migrations+tests → PR6C2 purchase flow → PR6C3 burn hook → verify/push/CI
