# ACCOUNTING QC — FINDINGS LOG (đợt 2027-01-01)

> Ledger sống trong suốt đợt QC theo `qc_fix_handoff.md`.
> Format: `id · seam · severity · classification (code bug/guide bug/design friction) · evidence · status`
> Plan: `docs/AI/plans/accounting-qc-test-plan.md`

## Environment snapshot

- Host: HP `vanan@192.168.1.146` — nginx sole entry, `api2-demo` / `app2-demo`
- Code under test: `:<sha>` (điền sau khi dev-watch pull xong — verify trước B1)
- QC tenants (seed `qc-seed-accounting.sh`, verified 2027-01-01):
  - `qc-dn`   `0c0ffee0-0000-4000-8000-0000000000d0` — Type=3 SME, TT133_2016
  - `qc-hkd`  `0c0ffee0-0000-4000-8000-0000000000a1` — Type=1 HKD, TT152 (standard=NULL)
  - `qc-htx`  `0c0ffee0-0000-4000-8000-0000000000b2` — Type=5 HTX, TT71_2024
  - `qc-dnsn` `0c0ffee0-0000-4000-8000-0000000000c3` — Type=2 SuperSmall, TT58_2026, DnsnTaxMethod=1
- Owners: `qc-owner-dn|hkd|htx|dnsn` (password = demo-owner), login `POST /api/platform/login`
- DB access: PG `docker exec demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub` ·
  SQLite `sudo sqlite3 /var/lib/docker/volumes/demo_shoperp_data/_data/vanan_shoperp.db`

## Pre-flight findings (trước B1)

| id | seam | severity | class | finding | evidence | status |
|----|------|----------|-------|---------|----------|--------|
| OPS-1 | deploy | — | ops | CD Multi-VPS fail 3 run liên tiếp — toàn bộ prod VPS SSH i/o timeout (pre-existing, không liên quan code QC). Build+push GHCR vẫn OK. | `gh run view 53173753787` | reported-to-user |

## B1 — API smoke findings (chạy 2027-01-01 18:1x UTC+7 — PASS)

**Environment:** `:dev` deployed via cd-dev dispatch `cf85b68f` (cd-dev run 53177712537, all Build&Push green) → dev-watch pulled → shoperp+gateway recreated 01:09 local. dev-watch.timer đã **STOP** (QC window pinned). Re-enable sau đợt: `sudo systemctl start dev-watch.timer`.

| probe | kết quả | verdict |
|---|---|---|
| `GET /health` gateway + app | 200 / 200 | PASS |
| `GET /api/accounting-entries` no token | 302 → `/login?ReturnUrl=...` | PASS (cookie-challenge, expected — ghi nhận là expected behavior, không phải 401) |
| token thiếu `tenant_id` claim | **403** | PASS (RequireTenantAccess enforced) |
| qc-dn Owner token `GET /api/accounting-entries` | 200 `[]` | PASS (fresh tenant, scoped) |
| `GET .../revenue/summary` qc-dn | 200 `{period,totalRevenue,entryCount,entries}` | PASS (positive structure) |
| `POST .../revenue` no accountCode | 201, entry saved, PostingStatus=Skipped `not-journalable` | PASS (designed — implicit AT-015 evidence) |
| `POST .../revenue` accountCode=511, 500k | 201 → JE `J20270101-B408FA07` | **PASS xuyên seam3** |

**DB evidence (psql VanAnCoreHub):**
- `JournalEntryLine`: `111 Dr 500,000 / 511 Cr 500,000` — ΣNợ=ΣCó ✓ đúng định khoản cash-basis revenue
- `EntryPostingStatuses`: Status=1 Posted cho entry 511; Status=2 `not-journalable` cho entry thiếu accountCode
- Voucher numbering: PT-2027-00001 → PT-2027-00002 sequential ✓

**Smoke residue:** 2 entries trong qc-dn (`QC smoke revenue` 500k×2, 1 skipped 1 posted) — giữ lại làm data nền B2.

**Notes:** `POST /api/platform/login` chỉ cho PlatformUsers (sysadmin) — owner tenant login qua Blazor cookie; API-level test dùng JWT mint thủ công (JWT_SECRET_KEY + claims sub/role/tenant_id — pattern rv-pr5b-htx.sh).

## B3/B4 findings

## B5 negative findings

## B6 regime-matrix findings

---

## B2 — Test Data Prep (2027-01-02, HP host) — DONE

**SQL-seed ×4 tenant (pg VanAnCoreHub):** Mỗi tenant có:
- 1 AccountingEntry `opening-balance` "SDDK 01/2027" (Period 2026/12, TransactionDate 2026-12-31 — đúng shape `OpeningBalanceService.SaveAsync`)
- 1 JournalEntry `J20261231-QCB2{1-4}` RefType=OpeningBalance → 6 lines cân đối: Dr 111=50tr, 112=200tr, 156=100tr, 131=30tr | Cr 331=20tr, 411=360tr (Σ380tr/380tr verified)
- 2 công nợ entries: `receivable` 131 KH-A +30tr, `payable` 331 NCC-B +20tr (shape `CongNoService.CreateDebt`)
- `PeriodClosingStatuses` (2026,11)=3 Closed → dùng cho AT-013 post vào kỳ khóa
- `BankAccounts` 1121 Vietcombank

**API-seed:** POST /api/products ×3/tenant — 201, `tenantId` response = đúng tenant JWT claim (seam2 scoping evidence). SQLite mirror verified: 3 product/tenant (qc-dn 4 — kể cả probe).

**Phát hiện khi seed:**
- NOTE-B2-1: JWT cho app2 (ShopERP) cần claim `role` VÀ `http://schemas.../claims/role` — Program.cs:1256 `RoleClaimType = ClaimTypes.Role` (khác gateway nhận "role"). Đã document vào auth pattern.
- NOTE-B2-2: `AccountMappingRules` 67 global rules: TT99/TT133/TT71 = 15 rules đủ (kể cả receivable/payable-payment); **TT152/TT58 = 11 rules — thiếu receivable, receivable-payment, payable-payment, manual-vat-in**. Khớp code comment "Accrual JEs chỉ ghi khi tenant DN/HTX" → likely designed (HKD/DNSN không bút toán dồn tích), giữ để kiểm chứng B5/B6.
- NOTE-B2-3: receivable rule chênh theo regime: TT71 → Cr 512, TT133/TT99 → Cr 511.

Còn lại cho B3+: verify order-intent bridge (AccountingPostingIntentWorker) qua outbox khi tạo order.

---

## B3 — Happy Path Spine (2027-01-02) — PARTIAL

**Voucher spine PASS ×4:** POST revenue→JE N111/C511, POST expense→JE N642/C111 — 8/8 balanced, JournalNo sequential `J20270102-*`.

### BUG-B3-1 [P0 · spine-blocker · seam2] Order sync routing missing on authenticated `/api/orders`

- **Actual:** `POST /api/orders` (JWT path, `OrdersController.cs:49`) gọi `CreateOrderFromCommandAsync(command, tenantId)` **không truyền routingKey** → Outbox `OrderCreated` RoutingKey=NULL → ShopERP không subscribe subject không-route → order không về SQLite (`PaymentConfirmedSubscriber` dead-letter sau 5 retry) → **không sinh bút toán order-revenue/cogs**.
- **Expected:** cùng contract với `PublicOrdersController.cs:466` + `BookingService.cs:719` + `MarkPaidAsync` (OrderService:2002) — resolve `Tenant.ShopInstanceId` + fallback first active ShopInstance.
- **Evidence:** PG `OutboxMessages`: 19 `OrderCreated` routed `41a90252-…` (public path, demo tenant), 1 NULL (qc-dn via /api/orders). SQLite Orders: qc-dn=0. Shoperp log: `PaymentConfirmedSubscriber: order … not found in SQLite after 5 retries — dead-lettering`. SHOP_INSTANCE_ID container = `41a90252` khớp routing key của event payment.
- **→ Handoff A:** suspend B3 order-bridge, bounded fix OrdersController (pattern copy từ PublicOrdersController), rebuild+deploy :dev, resume.

### B3 resume — FIX VERIFIED + bridge PASS

- Re-test sau fix `301df1e2` (deploy :dev thủ công, dev-watch vẫn off): order `01a2d411` sync PG→SQLite ngay (~6s), `OrderCreated` event giờ có RoutingKey=`41a90252`.
- Payment confirm → 3 entries: revenue net 181,818.18 + vat 18,181.82 + cogs 140,000; JE N111/C511 + N632/C111 cân đối.
- **VAT entry lúc đầu không JE** → root cause: `AccountMappingEnabled` flag OFF (default); builtin fallback path không handle Revenue+3331. Flag là ops-managed per-tenant qua **SQLite `SystemSettings`** key `ShopFeature:{tenant}:AccountMappingEnabled` (KHÔNG phải PG — NOTE-B3-2). Seed flag ×4 tenant (kèm `AccrualReceivableJE`).
- Re-run order `01a2d414`: **VAT JE N111/C3331 = 18,181.82** — order-vat rule hoạt động. Gross = net+VAT = 200,000 ✓.
- **NOTE-B3-3:** cogs entry ghi N632/C111 140,000 (=70% doanh thu — ước tính khi không có giá vốn thật; kiểm chứng AT COGS ở B4).
- QC BUG-B3-1 → FIXED, evidence lưu ở đây; commit `301df1e2`.
