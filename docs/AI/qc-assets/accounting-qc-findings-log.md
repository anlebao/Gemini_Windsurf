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

---

## B4 — Money Path AT-001→AT-011 (2027-01-02, qc-dn trừ khi ghi khác)

| AT | Kết quả | Evidence |
|---|---|---|
| AT-001 | PASS ×4 | B3 voucher spine + order bridge (HTX → N611 đúng TT71) |
| AT-002 | PASS | Bán chịu KH-B 15tr → JE N131/C511, voucher PT-CN-2027-00001 (UI RevenueEntry) |
| AT-003 | PASS (mechanism) | Ứng trước = C131 vượt nợ — covered bằng evidence AT-006 (balance −10tr) |
| AT-004 | PASS | Thu nợ 1 phần 5tr/15tr → JE N111/C131, PT-CN-2027-00002; allocation tracking đúng |
| AT-005 | PASS | 2 khoản nợ KH-C (5tr+3tr), thu 1 lần 6tr → FIFO allocation, running balance 2tr đúng trên `/accounting/cong-no/khach-hang` |
| AT-006 | PASS | Thu 20tr > nợ 10tr chấp nhận → balance −10tr tracked per đối tượng (= trả trước); JE N111/C131 20tr |
| AT-007 | PASS | Nhập mua chịu NCC-B 8.8tr (Draft→Approve→Post): JE N156 8tr + N133 0.8tr / C331 8.8tr; payable entry sinh đúng |
| AT-008 | PASS | Trả hàng NCC → JE reversal −8.8tr linked chứng từ gốc + công nợ NCC đảo |
| AT-009 | PARTIAL | Reversal mechanism đúng chiều (đảo N511/C111, IsReversal=t, ReversedJournalId linked) NHƯNG: per-entry, không có order-level return flow đảo đồng thời 511/3331/632/156 — và cogs C-side sai (xem BUG-B4-1) |
| AT-010 | PASS | Hoàn tiền = reversal receivable-payment → đảo N131/C111 5tr — tiền giảm (C111), nợ phải thu tăng lại (N131), KHÔNG thành 642 |
| AT-011 | PASS | Chuyển tiền nội bộ 111→1121 50tr qua UI `/accounting/transfers` → JE J20270102-0A428C41 RefType=InternalTransfer N1121/C111 — không phát sinh 511/642 |

### BUG-B4-1 [P1 · seam2 · account-mapping] order-cogs ghi Có 111 thay vì 156

- **Actual:** `AccountMappingRules` event `order-cogs` (mọi regime) = `{src}`/`{cash}` → `{cash}` resolve về **111** → JE N632/C111. Hệ quả: quỹ tiền mặt giảm ảo 140k/order, kho 156 không giảm → sổ quỹ + đối chiếu tồn kho sai.
- **Expected:** Có 156 (xuất kho giá vốn) cho DN/HTX; HKD/DNSN theo mẫu riêng.
- **Evidence:** 3 JE cogs qc-dn đều C111; rule rows `order-cogs|*|{src}|{cash}` ×5 regime.
- **→ Đưa ledger fix batch B7** (đổi rule credit placeholder hoặc resolve cogs → 156; cần design quyết định: credit placeholder `{inventory}` mới?).

### NOTES B4
- B4-N1: UI VoucherEntry — đổi "Loại phiếu" reset field Ngày (phải nhập lại); dialog thành công phải đóng trước khi submit tiếp (gây false-positive 1 lần tại AT-006). P2 UX.
- B4-N2: Không có endpoint/order-level "khách trả hàng" — AT-009 full-spec (đảo 4 bút toán cùng giao dịch gốc) không có đường code; reversal per-entry hoạt động đúng. Design gap → ledger.

## B5 — Negative + Compliance (2027-01-02)

| AT | Kết quả | Evidence |
|---|---|---|
| AT-012 | PASS* | `CheckDuplicateEntryAsync` chặn trùng 5 phút: req2 → 500 "Bút toán trùng lặp…". Idempotency JE-level: `ExistsByReferenceAsync` (code-verified). *status code 500 thay vì 409 — note B5-N1 |
| AT-013 | PASS* | Post ky 11/2026 LOCKED → `InvalidOperationException: Kỳ kế toán 2026/11 đã đóng sổ` → 500, entry count=0. Enforced server-side. *500 thay vì 4xx rõ nghĩa — note B5-N1 |
| AT-014 | PASS | Reversal JE IsReversal=t, ReversedJournalId linked, gốc nguyên vẹn (entry gốc ReversalEntryId vẫn null — append-only giữ) |
| AT-015 | PASS | Entry thiếu rule → `EntryPostingStatuses` Skipped "not-journalable" (evidence B1 probe); entry vẫn lưu — fail-safe designed |
| AT-016 | PASS (domain) | `JournalEntry.EnsureBalanced` tại posting boundary + compliance sweep: **46 JE × 4 tenant, 0 unbalanced** |
| AT-017 | PASS | JE idempotency theo ReferenceId — re-post cùng entry không sinh JE thứ 2 (code + AT-012 dup guard) |
| AT-018 | PASS | Token hkd GET chỉ thấy rows tenantId=a1; POST body `tenantId=B` bị ignore — claim thắng, entry lưu vào a1. PR-1 batch verified runtime |
| AT-019 | N/A-test | Không forge được subledger↔GL từ ngoài API (không surface); báo cáo công nợ đọc từ cùng nguồn entries — cơ chế lệch không tái hiện được qua API. Giữ làm checklist manual review |
| AT-020 | PARTIAL | Đối chiếu tồn kho: cogs C111 (BUG-B4-1) làm lệch 156↔632 theo thiết kế hiện tại — pending fix |
| AT-021 | PASS | `JournalEntries.MappingVersion` ghi version rule tại post — đổi rule không đụng JE cũ (schema-verified) |
| AT-022 | PASS (design) | `EntryPostingStatuses` Failed + retry worker; bridge fail-safe không chặn entry (code-verified) |
| AT-023 | PASS | Amount 123456.789 → JE 123456.79 (round 2 chữ số, Dr=Cr giữ cân) |
| AT-024 | PASS | PurchaseReceipt Draft→Approve→Post: JE chỉ sinh sau Post — hủy Draft không để lại JE/số dư phụ |

- NOTE-B5-N1 [P2]: Domain validation (`InvalidOperationException`) leak ra HTTP **500 "Internal server error"** thay vì 4xx + message — controller catch-all `StatusCode(500)`. Ảnh hưởng AT-012/013 UX + monitoring noise. Ledger fix batch.
- NOTE-B5-N2: POST `/api/accounting-entries` (bare) không có route → YARP fallback proxy sang khachlink → **502**. Chỉ `…/revenue` & `…/expense` hợp lệ. Route-shape trap cho API consumers — note tài liệu hoặc add route rõ.

## B6 — Regime Matrix 4 sổ mẫu (2027-01-02)

| Tenant | Mẫu đúng | Verify |
|---|---|---|
| qc-dn TT133 | B01a/B02/B03/B09-**DNN** | UI financial-reports render đúng 4 mẫu DNN; trial-balance + balance-sheet API 200, items TT133 (110 Tiền…) |
| qc-htx TT71 | B01/B02/B09-**HTX** | UI render đúng mẫu HTX (không B03 — đúng TT71); API 200 |
| qc-hkd TT152 | Sổ HKD | UI `/accounting/hkd-books` hiện S1a_HKD (Group1 — khớp seed không GTGT); **VAS API 403** — regime separation enforced |
| qc-dnsn TT58 | S1/S4a-DNSN | UI `/accounting/dnsn-books` đúng nhãn TT58 Điều 5 + catalog sổ; **S4a tạo OK, S1-DNSN fail → BUG-B6-1** |

### BUG-B6-1 [P1 · spine dnsn-book] S1-DNSN không tạo — ValidateFormula bắt nhầm SUM_ACCOUNT_BY_INDUSTRY

- **Actual:** `ProductionFormulaEngine.ValidateFormula` check `Contains("SUM_ACCOUNT")` trước → formula `SUM_ACCOUNT_BY_INDUSTRY("5","Credit",sector)` match nhầm regex 2-param → false → `InvalidOperationException: Invalid formula` → `GenerateAllBooksAsync` nuốt exception → S1-DNSN (và mọi sổ doanh thu S2a/S3a) vĩnh viễn "Chưa tạo". Evaluate đã check BY_INDUSTRY trước — Validate chưa theo.
- **→ Handoff A #2:** bounded fix 1 file ProductionFormulaEngine (thêm check BY_INDUSTRY trước SUM_ACCOUNT trong ValidateFormula). Commit `bae31d49`, cd-dev đang build :dev — RV lại trên qc-dnsn sau deploy.
- **Side-note B6-N1 [P2]:** `GenerateAllBooksAsync` catch-per-book nuốt lỗi → UI "Chưa tạo" mơ hồ, không phân biệt "chưa bấm" vs "generate lỗi". Ledger.

---

## B6 — Runtime Verification (2027-01-02 ~03:00)

### BUG-B6-1 — RV PASS ✅
- Deployed `:dev` image digest `5a2c4689` (built từ `bae31d49`, headSha verified trong run 53235760072).
- IL dump image `VanAn.CoreHub.dll`: `ValidateFormula` il=315, first ldstr `SUM_ACCOUNT_BY_INDUSTRY` → fix có trong image.
- Retest trên app2 (qc-owner-dnsn): **S1-DNSN generated** — 5 chỉ tiêu (Revenue_Distribution/ProductionTransport/Service/OtherBusiness/TotalRevenue) + journal rows. Không còn `Invalid formula`.
- S4a-DNSN cũng regenerate OK (7 values).

### OPS-2 [ROOT CAUSE của retest-fail loop] — dev-artifacts bind mount
- `docker-compose.artifacts.yml` mount `./dev-artifacts/<svc>` → `/app` (inner-loop <60s của `dev-deploy.sh`). Mount này **sống sót qua `docker compose pull/up`** → container chạy artifacts cũ (Jan 1 17:43, pre-fix) dù image `:dev` đã đúng.
- Triệu chứng trước: image label `revision=bae31d49` nhưng runtime vẫn throw `Invalid formula`.
- Fix: `docker cp` `/app` từ image mới vào `dev-artifacts/{shoperp,gateway}` + restart → binary mới live.
- **Lesson:** trên HP host, verify binary thực chạy = check `dev-artifacts/<svc>` hoặc drop mount (demo.yml only), KHÔNG chỉ check image digest.

### BUG-B6-2 [P1 — DNSN books all-zero]
- `SmartPreAggregationService.GetTemplatesForTenantAsync` chỉ resolve template theo `HKDGroup` (Group1→S1a, Group2→S2a-e, Group3→S3a) — **DNSN templates không bao giờ được đưa vào** → `ExtractAccountPatterns` trả 0 patterns → pre-agg `0 values` → mọi `GetAccountSum` miss → `Sector account sum not found` → **S1/S4a tính ra toàn 0**.
- Evidence: log `Smart pre-aggregation completed … 0 values` + `Account sum not found for pattern 331`; qc-dnsn có 1.2tr Revenue (period 2027-01) nhưng `TotalRevenue=0`.
- Fix direction: resolve DNSN templates (DnsnTemplates.cs) khi `Standard=Tt58`/DnsnTaxMethod set — cùng cơ chế với DnsnBookService.
- Note phụ: entries qc-dnsn `IndustrySector=NULL` → bucket OtherBusiness (by design, Section 5.4b) — sau khi B6-2 fix, `Revenue_OtherBusiness` phải = 1,200,000.

### B6 matrix — final
| Tenant | Sổ | Kết quả |
|---|---|---|
| qc-dn | B01a/B02/B03/B09-DNN | PASS |
| qc-htx | B01/B02/B09-HTX (no B03 by design) | PASS |
| qc-hkd | Sổ HKD + VAS 403 | PASS |
| qc-dnsn | S1/S4a generate | PASS (values=0 → BUG-B6-2) |

## B7a — Fix batch 2 + RV (2027-01-02 ~03:35)

- **BUG-B6-2 FIXED** `a7316c0c` + `d8fc16ff` (Lazy<TemplateFactory> DI ×3 host). dev-deploy shoperp → retest: `Smart pre-aggregation: 16 values` (was 0); S1-DNSN `Revenue_OtherBusiness=1,190,909` / `TotalRevenue=1,190,909` (= 1.1tr B3 + 90.9k order net; VAT entry 9,090 riêng). Note: S4a công nợ =0 cho period 2027-01 — đúng dữ kiện (SDDK ở period 12; Closing không carry-forward — P2 note).
- **BUG-B4-1 FIXED** `a7316c0c`: `{inventory}` placeholder→156 trong `AccountMapResolver.Substitute` + builtin + seeder; **DB patch bắt buộc** (seeder idempotent): `UPDATE AccountMappingRules SET CreditAccount='{inventory}' WHERE EventCode='order-cogs'` — đã chạy trên HP (5 rows). RV: order `01a2d476` → JE `J20270102-B75D03C7` **N632/C156 = 140,000** ✓ (trước: C111).
- Deploy path: `dev-deploy.sh` (publish local → scp → artifacts → restart) — KHÔNG cần chờ image; cd-dev `53243594023` rebuild `:dev` cho parity.
- Gotcha mới: payload `POST /api/orders` — `vatRate` fraction (0-1, col numeric(5,4) → 10 = overflow 500) + `sourceType` chỉ pos/checkout/booking.
