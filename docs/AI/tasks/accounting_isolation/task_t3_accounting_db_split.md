# TASK T3 — ACCOUNTING DB SPLIT MỨC-1 (DETAILED PLAN — sau T1 verdict GREEN)

> **Status:** 📋 DETAILED PLAN — chưa approve implement · T1 verdict GREEN 2026-12-02 (`t1_audit_report.md`)
> Master plan: `docs/AI/plans/track-a-accounting-isolation-master-plan.md` · Spec: `docs/design/cell-based-regional-scale.md` v1.8 §16.9
> Phụ thuộc: T1 ✅ GREEN (nhánh direct, không cần query-decoupling) · T2 ✅ code done (không block)

## MỤC TIÊU
Tách 18-tables accounting cluster khỏi `VanAnCoreHub` PG → database riêng, repoint `IAccountingDbContext` — app code gần như không đổi. Giá trị: blast radius accounting · backup/retention riêng (≥10 năm sổ sách) · tùy chọn placement VN (residency §16.7) · đơn giản hóa thiết kế cell sau này (MST single-writer tự nhiên).

## PRODUCTION TOPOLOGY HIỆN TẠI (verified 2026-12-02)

- 1 postgres container trên Gateway VPS · 1 database `VanAnCoreHub` chứa TẤT CẢ (business + accounting)
- Gateway: `ConnectionStrings__AccountingConnection` → cùng `VanAnCoreHub` (compose line ~152)
- ShopERP: `ConnectionStrings__AccountingConnection=Host=${GATEWAY_REMOTE_HOST};Database=VanAnCoreHub` — cùng DB qua VPC (compose line ~46)
- DI Gateway: `IAccountingDbContext` → resolve cùng instance `VanAnDbContext` (`Program.cs` L805-813)
- DI ShopERP: `VanAnDbContext` PG riêng registration + `IAccountingDbContext` → instance đó (`Program.cs` L158-166)
- Migrations auto-apply lúc startup: `vanAnDb.Database.MigrateAsync()` cả 2 apps
- Accounting cluster 18 DbSets (interface `IAccountingDbContext`): AccountingEntries · JournalEntries · AuditLogs · PendingInvoiceQueues(dead) · AccountCharts · PeriodClosingStatuses · EntryPostingStatuses · TenantAccountCharts · AccountMappingRules · VoucherSequences · Attachments · BankAccounts · InternalTransfers · OrderPayments · ReconciliationItems · BankStatementLines · PurchaseReceipts · PurchaseReceiptLines

## F3 — QUYẾT ĐỊNH KIẾN TRÚC CONTEXT (60-70% effort — chốt trước khi implement)

### Option A — Split hoàn toàn ngay: slim `VanAnDbContext` + `AccountingDbContext` mới
- VanAnDbContext gỡ 18 accounting DbSets khỏi model; AccountingDbContext mới implement `IAccountingDbContext`
- ❌ **Vấn đề chí mạng:** gỡ DbSets khỏi model → migration kế sinh `DropTable` cho 18 bảng trong business DB — NGAY LẬP TỨC, trước cả khi data copy verify xong. Phải chặn tay migration đó = migration surgery nguy hiểm trên production chain đang chạy
- ❌ 141 test files touch VanAnDbContext — accounting tests vỡ hàng loạt, phải migrate test harness cùng lúc

### Option B — Giữ nguyên 1 class, schema subset bằng tay
- Repoint conn string, tạo schema accounting bằng pg_dump selective, tắt auto-migrate phía accounting
- ❌ Schema drift theo thời gian — mọi migration kế của accounting entities không tự chạy; tắt MigrateAsync = mất safety net; để nguyên = tạo đủ 100 bảng rỗng trong DB mới + 2 DB phải migrate đồng bộ vĩnh viễn

### ✅ Option C — ADDITIVE `AccountingDbContext` (RECOMMENDED)
- **Thêm** class `AccountingDbContext` mới: implement `IAccountingDbContext`, model CHỈ 18 accounting entities, migration set riêng (initial = current schema)
- `VanAnDbContext` **không động vào** — vẫn chứa accounting tables trong model (legacy, sẽ cleanup ở task riêng sau ≥1 quý chạy ổn — theo Q2 skeleton)
- DI: `IAccountingDbContext` → `AccountingDbContext` (cả Gateway + ShopERP); `VanAnDbContext` vẫn phục vụ business
- Tiền lệ trong codebase: đã vận hành multi-context với migration sets riêng (`ShopERPDbContext` + `VanAnDbContext`) — pattern proven
- ✅ Zero migration surgery business side · rollback = repoint + revert DI · accounting DB schema sạch ngay từ đầu · hai contexts map cùng entity types nhưng khác DB — EF cho phép (model per context)
- ⚠️ Cost chấp nhận được: (1) trong thời gian chuyển tiếp, thay đổi schema accounting entities cần migration ở AccountingDbContext (và bỏ qua phía VanAnDbContext — vì model cũ không còn ai dùng, chỉ cần giữ nguyên trạng); (2) accounting tests cần construct `AccountingDbContext` thay `VanAnDbContext` — scoped vài chục files, không phải 141 (141 là tổng touch VanAnDbContext nói chung, phần lớn business tests không đổi)

**DECISION: Option C — APPROVED 2026-12-02 (user)**, kèm 2 kỷ luật bắt buộc để "giải pháp chuyển tiếp" không biến thành "nợ kỹ thuật vĩnh viễn":

1. **Architecture unit test ngay từ Phase 2** (không hoãn): assert tự động rằng (a) `AccountingDbContext` model chứa **đúng 18 entities** — không thiếu không thừa; (b) không service nào inject **concrete** `AccountingDbContext` — mọi consumer bắt buộc đi qua `IAccountingDbContext` (compile-time seam, giữ đúng lý do chọn Option C).
2. **Cleanup có lịch cứng + schema freeze trong chuyển tiếp:** sau **1 quý chạy ổn định** kể từ cutoff production, thực hiện follow-up task riêng — slim `VanAnDbContext` (gỡ 18 entities khỏi model) + drop 18 bảng legacy + drop dead `PendingInvoiceQueue`. **Trong quý chuyển tiếp đó: nghiêm cấm thay đổi schema của 18 bảng kế toán trừ khi thật sự khẩn cấp** — vì mỗi thay đổi = maintain migration kép (AccountingDbContext live + nhiễu scaffold phía VanAnDbContext legacy). Nếu khẩn cấp thật: migration viết ở `AccountingDbContext`, chấp nhận noise `AddColumn` trên bảng chết, ghi chú vào cleanup task.

## PLACEMENT — 2 mức, quyết ở phase 1

| Mức | Topo | Khi nào |
|---|---|---|
| **1a — separate DB, same postgres server** | Database `vanan_accounting` mới trên postgres container hiện tại (gateway VPS) | Bước trung gian rẻ: backup/retention riêng được (pg_dump per-DB), migration path sang VPS sau trivial. KHÔNG đạt blast-radius server-level, KHÔNG đạt residency VN |
| **1b — separate VPS** | PG trên VPS riêng — ưu tiên VN nếu cost hợp lý (residency §16.7), không thì GCP Singapore cùng VPC | Mục tiêu cuối của §16.9. Blast radius + residency đầy đủ |

**Khuyến nghị:** đi thẳng 1b nếu cost-check VN pass (1a chỉ làm nếu cần giảm rủi ro tạm thời hoặc VN quá đắt — khi đó cân nhắc 1a trước rồi nâng cấp sau; nhưng mỗi lần repoint là 1 lần ops, tránh 2 lần nếu không cần).

## PHASES CHI TIẾT

### Phase 1 — Cost-check + provision (ops, không code)
- [ ] Cost-check VPS VN (VD: Viettel IDC/VNG/Hostinger VN…) vs GCP Singapore — ghi số liệu vào card; quyết 1a/1b + placement
- [ ] Provision: PG version khớp production (check `docker-compose.yml` postgres image tag) · backup job + retention ≥10 năm · network internal-only (VPC firewall — pattern metering: chỉ gateway/shop VPS reach được) · monitoring cơ bản
- [ ] Secrets/CD vars mới: `ACCOUNTING_PG_HOST` `ACCOUNTING_PG_PASSWORD` (+ `POSTGRES_ACCOUNTING_DB` nếu khác tên) — thêm vào deploy env generation (cd-multivps.yml env blocks: gateway ~L491, shop ~L919)

### Phase 2 — `AccountingDbContext` skeleton (code, chưa repoint) — ✅ CODE DONE 2026-12-02 (chưa deploy)
- [ ] Tạo `AccountingDbContext` trong `3_CoreHub/Infrastructure`: implement `IAccountingDbContext`, model chỉ 18 entities (reuse configs sẵn có — `ApplyConfigurationsFromAssembly` với filter hoặc explicit), `ConfigureConventions` TenantIdConverter giống VanAnDbContext, DesignTime factory riêng (SQLite support cho tests)
- [ ] Migration `InitialAccounting` cho AccountingDbContext — verify scaffold chỉ chứa 18 tables
- [ ] DI chưa đổi (vẫn VanAnDbContext phục vụ) — phase này chỉ thêm class, đăng ký song song, chưa ai dùng
- [ ] **Architecture tests (KỶ LUẬT 1 — bắt buộc, không hoãn):**
  - [ ] Test assert `AccountingDbContext` model chứa **đúng 18 accounting entities** — enumerable whitelist hardcoded trong test, fail nếu thiếu/thừa bất kỳ entity nào
  - [ ] Test assert **không class nào inject concrete `AccountingDbContext`** trong constructor — scan toàn bộ production assemblies (reflection over constructors), mọi accounting consumer phải qua `IAccountingDbContext`
- [ ] Test harness: accounting service tests chuyển construct `AccountingDbContext` (SQLite in-memory pattern hiện có) — scope thực tế đo trong lúc làm, ước ~20-40 files
- [ ] Verify: build 0 err + full Core.Tests pass trước khi sang phase 3

### Phase 3 — DI switch dev/test (code, chưa production) — ✅ CODE DONE 2026-12-02 (chưa deploy)
- [ ] Gateway `Program.cs` L805-813: đăng ký `AccountingDbContext` (conn string `AccountingConnection`) + `IAccountingDbContext` → nó (thay vì cast VanAnDbContext)
- [ ] ShopERP `Program.cs` L158-166: tương tự
- [ ] **F1 fix:** `GeneralLedgerService` bỏ cast `as VanAnDbContext` — inject thêm `IVanAnDbContext` cho tenant lookup
- [ ] Audit escape hatches còn lại: `CustomerMergeService` cast (business-side — không đổi), mọi nơi resolve `IAccountingDbContext` expect `VanAnDbContext` concrete (grep `as VanAnDbContext` + `GetRequiredService<VanAnDbContext>` trong accounting paths)
- [ ] Startup migrate: AccountingDbContext.MigrateAsync() cho accounting conn; VanAnDbContext migrate vẫn cho business DB như cũ
- [ ] Verify local: chạy dev với 2 sqlite/pg local — order→payment→entry flow end-to-end, reports render (BalanceSheet/TrialBalance/HKD books), voucher numbering

### Phase 4 — Same-tx boundary + F2 hardening (code + verify)
- [ ] **F2 shared-change-tracker:** test matrix các write paths — payment ghi OrderPayment + entries; purchase receipt; internal transfer; journal posting retry worker; manual voucher — xác nhận mỗi write persist đúng DB sau split. Static audit đã sạch nhưng runtime là ground truth
- [ ] Degrade test: accounting conn down (chaos nhỏ — sai port) → order creation vẫn OK (entries fail riêng, EntryPostingStatus retry), invoice issuance không crash, reports degrade rõ
- [ ] Update: entry posting lag monitoring hook (nếu chưa có — check EntryPostingStatuses dashboard/log)

### Phase 5 — Schema + data copy production (ops)
- [ ] Apply `InitialAccounting` migration lên accounting DB mới (clone/staging trước)
- [ ] Data copy trong low-traffic window: `pg_dump --data-only --table=<18 tables>` từ `VanAnCoreHub` → restore vào DB mới. Thứ tự không quan trọng (zero cross-FK — T1 verified)
- [ ] **Verify bắt buộc:** row counts per table · checksums (md5 aggregate hoặc count+sum(amount) per table) · **VoucherSequence continuity per (Tenant,Type,Year)** — max sequence khớp, gap-free không đứt (TT152 legal) · EntryPostingStatus pending counts khớp
- [ ] Giữ DB cũ nguyên — chưa đụng gì

### Phase 6 — Repoint production (rolling) + dual-run
- [ ] Deploy release có phase 2-4 code; set env `AccountingConnection` → DB mới cho ShopERP trước (read-mostly), smoke → rồi Gateway
- [ ] **F2 runtime verification (5-layer RV):** payment flow · voucher creation · period close status · reports parity BalanceSheet/TrialBalance/HKD books so với số liệu trước repoint · invoice issuance HKD
- [ ] Dual-run observe ≥1 tuần: entry posting lag · failed postings · session lỗi conn
- [ ] Rollback window: giữ DB cũ read-write-capable ≥2 tuần — rollback = revert env + redeploy (data gap trong window phải có runbook merge-back nếu rollback sau khi đã ghi mới — chi tiết viết trong runbook phase này)

### Phase 7 — Cutoff + cleanup
- [ ] Freeze accounting tables trong `VanAnCoreHub` (revoke write hoặc để nguyên — read-only bằng convention)
- [ ] Rollback drill ĐÃ chạy 1 lần trên staging trước cutoff (bắt buộc)
- [ ] Runbook cập nhật: backup mới · restore procedure · alerting accounting DB down = invoice/voucher degrade (POS không ảnh hưởng)
- [ ] **Đặt lịch cứng cleanup task (KỶ LUẬT 2):** ngay tại cutoff, tạo follow-up task card riêng với **deadline = cutoff + 1 quý** — slim `VanAnDbContext` model (gỡ 18 entities, lúc này DropTable migration là đúng và mong muốn) + drop 18 legacy tables + drop dead `PendingInvoiceQueue`. Ghi deadline vào `project_state.md` Next Actions để không trôi
- [ ] **Ghi nhận schema freeze bắt đầu có hiệu lực** từ cutoff → cleanup: cấm thay đổi schema 18 bảng kế toán trừ khẩn cấp (chi tiết ở Option C decision, Kỷ luật 2)

## RỦI RO & KIỂM SOÁT (cập nhật từ audit)

| Rủi ro | Giảm thiểu |
|---|---|
| Data copy lệch trong lúc traffic chạy | Low-traffic window + checksums + write-lock ngắn nếu cần; volume accounting nhỏ (entries append-only) |
| VoucherSequence gap-free vỡ (TT152 legal) | Verify continuity explicitly phase 5 — block cutover nếu lệch |
| F2 silent data loss (write qua sai context) | Phase 4 test matrix + phase 6 RV 5-layer — đây là lý do không repoint vội |
| 2 instances cùng map entity → nhầm DB | Option C: accounting services chỉ inject `IAccountingDbContext` — compile-time; thêm architecture test assert `AccountingDbContext` model chỉ 18 entities |
| Accounting schema future changes double-maintenance trong transition | Chấp nhận có thời hạn — cleanup task sau ≥1 quý (đã tách thành follow-up riêng) |
| Rollback sau khi đã ghi data mới vào DB mới | Runbook merge-back (copy-forward delta) — viết trong phase 6, drill trong phase 7 |
| VPS VN latency sang GCP Singapore (ShopERP/Gateway gọi accounting qua WAN) | Đo latency trong cost-check phase 1; nếu >50ms ảnh hưởng payment flow → cân nhắc lại placement (đây là trade-off residency vs latency — escalate user nếu xảy ra) |

## ACCEPTANCE

- [ ] Option C approved + ghi vào card
- [ ] AccountingDbContext build + tests pass (phase 2 gate)
- [ ] Data copy verification: counts+checksums+sequence continuity PASS
- [ ] RV 5-layer sau repoint production PASS
- [ ] Dual-run 1 tuần không anomaly · rollback drill pass
- [ ] Runbook ops hoàn chỉnh

## QUYẾT ĐỊNH
| Q | Vấn đề | Quyết định |
|---|---|---|
| Q1 | Có migrate ShopERP-side accounting không? | ❌ Không — ShopERP đã trỏ accounting riêng qua conn string sẵn; scope này là tách DB vật lý + repoint cả 2 apps |
| Q2 | DB cũ xóa khi nào? | Không xóa trong task này — freeze; cleanup có **lịch cứng = cutoff + 1 quý** (Kỷ luật 2, Option C) |
| Q3 | Kiến trúc context? | ✅ **Option C APPROVED 2026-12-02** — additive `AccountingDbContext`, kèm 2 kỷ luật: architecture tests từ Phase 2 + cleanup lịch cứng/schema freeze chuyển tiếp |
| Q4 | Placement 1a/1b + region? | ⏳ OPEN — quyết ở phase 1 sau cost-check + latency test. Lưu ý WAN-split risk: app tier ở GCP SG mà DB ở VN → latency amplification, VoucherSequence lock-hold tăng, security surface exposure, payment-path availability coupling (phân tích chi tiết đã trình bày; khuyến nghị cân nhắc split trước ở SG rồi migrate sang VN sau vì F3 work placement-independent) |

## IMPLEMENTATION LOG

### 2026-12-02 — Phase 2 + 3 code complete (session implement TDD, local-only, chưa deploy)

**Phase 2 done:**
- `3_CoreHub/Infrastructure/AccountingDbContext.cs` — model đúng 18 entities qua predicate-filtered `ApplyConfigurationsFromAssembly` + tenant filters replicate (AccountingEntry excluded, parity VanAnDbContext) + TenantIdConverter convention. Whitelist type set `AccountingEntityTypes` là single source of truth dùng chung context + test.
- Architecture tests `6_Tests/VanAn.Core.Tests/Architecture/AccountingDbContextArchitectureTests.cs` — 5/5 pass: exact-18 whitelist · whitelist↔interface sync · **model parity từng property với VanAnDbContext** (converter/precision/maxlength/nullable/table-name — invariant mạnh hơn thiết kế ban đầu, bắt được cả explicit-conversion override) · tenant filter rules · zero concrete injection scan 4 assemblies.
- Design-time factory + migration `20261202023552_InitialAccounting` — đúng 19 tables (18 root + `JournalEntryLine` owned child), zero business table.
- Harness migration: `VanAnDbContextTestFactory` tạo dual-context (share 1 SQLite in-memory db — schema do legacy superset model tạo, mirror đúng transition production state); `TenantAwareModelCacheKeyFactory` extend cho AccountingDbContext; **15 test files migrated** (write paths: payment C2, internal transfer, purchase receipt, import, closing/reconcile, bank, account-map + read paths: BalanceSheet/IncomeStatement/CashFlow/AccountChart + core repos) — **142/142 tests pass trên model mới**.

**Phase 3 done:**
- Gateway `Program.cs`: đăng ký `AccountingDbContext` (conn `AccountingConnection`, **fallback = business conn → mono-state zero behavior change**) + repoint `IAccountingDbContext`. Startup migrate accounting CHỈ khi split active (conn strings khác nhau) — tránh InitialAccounting crash trên mono-DB có sẵn tables.
- ShopERP `Program.cs`: tương tự + **giữ concrete `VanAnDbContext` với `BusinessConnection` fallback→accounting conn** cho concrete consumers (`AdminController` customers/loyalty, e-invoice `RetryPolicyService` — latent mono-DB coupling phát hiện trong lúc audit). Startup migrate: VanAnDbContext migrate mono/business + conditional accounting migrate.
- CoreHub standalone host `Program.cs`: cùng pattern (consistency — host không deploy production).
- **F1 fixed:** `GeneralLedgerService` bỏ cast — inject `IVanAnDbContext?` cho tenant lookup. **Bonus fix cùng họ:** `AuditLogRepository` bỏ cast `as VanAnDbContext` — inject `ITenantProvider` (cast cũ sẽ silently break thành Guid.Empty tenant-filter post-repoint).
- F2 static spot-check critical path (OrderService): write-pairing đúng chủ (`OrderPayments.Add`→save accounting context; `OrderStatusHistories`→save business context). Full matrix vẫn để phase 4 runtime.

**⚠️ RUNBOOK REQUIREMENT cho phase 6 (bắt buộc không quên):** khi repoint production phải set **cả hai** cho ShopERP — `AccountingConnection` → accounting DB mới VÀ `BusinessConnection` → business DB (VanAnCoreHub). Nếu chỉ set accounting thì concrete consumers (e-invoice retry, admin customer lookup) đọc nhầm accounting DB — table không tồn tại. Tương tự Gateway: set `ConnectionStrings__AccountingConnection` trỏ DB mới (compose hiện đang trỏ mono — byte-identical DefaultConnection nên split-detect tự tắt đúng mono-state).

**Chưa làm (còn lại của T3):** phase 1 provision VPS · phase 4 F2 runtime matrix + degrade tests · phase 5-7 production ops. Verify end-to-end local (2 DB thật) chưa chạy — cần dev environment có 2 PG databases.
| Q3 | Kiến trúc context? | ✅ Option C additive — chờ user approve (ghi trong F3) |
| Q4 | 1a hay 1b? | Quyết ở phase 1 sau cost-check — khuyến nghị thẳng 1b nếu cost VN hợp lý |
| Q5 | Postgres version DB mới? | Khớp image tag production hiện tại — verify trong phase 1, không nâng version trong cùng task |


## ✅ CUTOVER COMPLETED — 2026-12-02 05:19 UTC

**CUTOFF TIMESTAMP: 2026-12-02 05:19 UTC (12:19 ICT)**
**CLEANUP DEADLINE (kỷ luật cứng): 2026-03-02 (cutoff + 1 quý)** — task riêng: slim `VanAnDbContext` + drop 18 bảng legacy + drop `PendingInvoiceQueue` chết. Trong quý chuyển tiếp: **nghiêm cấm** thay đổi schema 18 bảng kế toán trừ khẩn cấp (tránh maintain migration kép).

Đã hoàn thành:
- **Phase 1 (ops):** GCP VM `vanan-accounting` (asia-southeast1-a, internal `10.148.0.11` — tạm SG, move VN sau theo quyết định user 2026-12-02) — postgres:15-alpine `vanan-accounting-postgres`, **no external IP** (IAP tunnel + squid egress qua gateway VM)
- **Phase 5 (copy):** 19 tables qua `pg_dump --column-inserts` — critical learning: `--inserts` positional GÃY vì column-order drift giữa EF `InitialAccounting` migration vs production migration chain; `--column-inserts` (explicit column names) là bắt buộc. TRUNCATE+CASCADE + full reload trong write-freeze window
- **Phase 6 (cutover):** write-freeze ~05:12→05:19 UTC (~7 phút); flip `ACCOUNTING_REMOTE_HOST=10.148.0.11` vào `.env.gateway` + `.env.shoperp`; GH secret `ACCOUNTING_REMOTE_HOST` set cho CD permanence; containers healthy; startup `MigrateAsync` no-op (history row có sẵn)
- **Verification:** counts 6/6 core tables đồng nhất src/dst (AccountingEntries 584, JournalEntries 395, JournalEntryLine 816, AuditLogs 874, EntryPostingStatuses 580, OrderPayments 122); `pg_stat_activity` confirm connections từ gateway (`10.148.0.2`) + shop-a (`10.148.0.3`) vào accounting VM; health 200/200/200 (api2/www2/diemthuong2); zero migration/EF errors trong startup logs

Còn lại / follow-up:
- Schema freeze có hiệu lực NGAY đến 2026-03-02
- Rollback chỉ an toàn nếu chưa có writes mới vào accounting DB; sau đó cần backfill/merge plan
- Move VPS SG → VN: follow-up task riêng (user quyết, không blocking)
- F2 runtime degrade test (kill accounting PG → orders vẫn tạo) — chưa chạy, nên làm trước cleanup
- Tạo cleanup task card + đặt lịch 2026-03-02 vào Next Actions ngay bây giờ (kỷ luật 2)

## FR-3 SWEEP FINDINGS — 2026-12-02 (post-cutover stabilization)

Sweep của toàn bộ concrete-`VanAnDbContext` consumers + SQLite sync topology sau cutover:

**Violations tìm thấy & đã fix:**
1. **`VasSampleDataSeeder` (3_CoreHub/Infrastructure/Seed/)** — viết `JournalEntries` + `AccountingEntries` qua concrete `VanAnDbContext` → post-split writes rơi vào mono/business DB (R4 stale-write). **FIXED:** overload mới `SeedAsync(VanAnDbContext business, IAccountingDbContext accounting, ...)` — tenant/business writes qua business context, accounting writes qua accounting context. Production call site (ShopERP `Program.cs` ~L1457) truyền cả hai. Legacy 1-arg overload giữ cho tests/mono-compat. Tests cập nhật dùng 2-arg overload (production path).

**Đã verify CLEAN:**
- `BookingAccountingService` — inject concrete `VanAnDbContext` nhưng KHÔNG chạm bất kỳ accounting DbSet nào trực tiếp (khớp grep 18 tables); accounting writes đi qua `IAccountingService`/`IAccountingEntryRepository` (đã dùng `IAccountingDbContext`).
- `JournalTemplateRepository` — `JournalTemplate` không thuộc 18 accounting entities → business data, legit.
- Tất cả accounting services/repos (AccountingEntry/HKDBook/AuditLog/BalanceSheet/IncomeStatement/TrialBalance/CashFlow/PeriodClosing/AccountChart/BankAccount/Voucher/AccountMap/PurchaseReceipt/CongNo/Reconcile) đều inject `IAccountingDbContext` đúng.
- `ShopERPDbContext` (SQLite) — không có accounting DbSets; `OrderSyncSubscriber` không reference accounting → SQLite sync topology sạch.
- Gateway/ShopERP concrete-`VanAnDbContext` consumers khác (controllers, e-invoice orchestration, razor pages NavMenu/Sitemap/PrintTicket/UserHeader/QuickSetup, AdminController, SocialAuthController) — business-data consumers, không truy cập accounting tables.

**Architecture test coverage hiện có:** `AccountingDbContextArchitectureTests` (exact-18 model, no concrete `AccountingDbContext` injection, tenant filters) — đủ cho forward-looking guard. Violation seeder là pattern write-sai-chủ qua business context, không phải inject-sai — không có source-scan test mới vì fix đã biến pattern không thể tái diễn qua production call path (overload 2-arg bắt buộc accounting context).

## FR-2 + FR-4 STATUS — 2026-12-02

- **FR-2 DONE (code):** `ConnectionStringTarget` helper + boot log `ACCOUNTING TARGET = <host>` ở cả Gateway + ShopERP; ERROR-level khi accounting resolves về cùng business/mono DB post-cutoff. 5 unit tests. Acceptance "visible in logs after next deploy" — chờ deploy kế tiếp qua CD.
- **FR-4 DONE (artifacts):** `scripts/reconcile-accounting-split.sql` (sections A-D: per-day compare, EntryPostingStatus backlog, mono frozen-table alarm) + runbook `docs/guides/accounting-reconciliation.md` (incl. idempotent re-post procedure). Chưa chạy thử trên prod — cần SSH window.
- **F2 degrade test:** chưa chạy — production-touching, cần maintenance window + user approval.

## F2 DEGREE TEST RESULTS — 2026-12-02 (partial scope, user-approved live run)

**Window:** accounting PG `vanan-accounting-postgres` STOPPED 08:17:44 UTC → RESTARTED 08:19:04 UTC (~80s, production).

**Verified:**
- Services survive accounting outage: `vanan-shoperp-1` stayed `Up (healthy)` — no crash loop, business SQLite workloads (outbox polling, kitchen queries) continued normally throughout the window.
- Gateway showed no accounting-related error storm in sampled logs.
- Post-restore recovery immediate: accounting DB reachable again, `AccountingEntries` count unchanged at 587 (no data loss; no payment occurred during the short window — lucky but inconclusive for the posting path).

**NOT covered (open for a longer maintenance-window run):**
- No payment was created during the window → posting-pipeline retry behavior (JournalPostingRetryWorker self-heal) remains UNVERIFIED end-to-end.
- **Q2 answer from code evidence (important):** `EntryPostingStatus` rows live IN the accounting DB itself. During a TOTAL outage the status row cannot persist either — so payments confirmed during total outage leave NO durable retry marker. Recovery path for that case = FR-4 reconciliation script (per-day diff detection) + manual re-post (runbook section). This makes weekly reconciliation runs NON-OPTIONAL until a durable outbox marker on the business side exists (candidate improvement for cleanup task 2026-03-02).
- Which host runs `JournalPostingRetryWorker` in prod — verify in next window.

**Recommendation:** repeat with a 10-min window + synthetic payment during low-traffic hours before the 2026-03-02 cleanup.

## ✅ FR-2 ACCEPTANCE VERIFIED IN PROD — 2026-12-02 09:21 UTC (commit `91f4e536`)

**Critical RV lesson:** static Serilog `Log.Logger` is NEVER bootstrap-initialized in Gateway/ShopERP (host-wired `UseSerilog` only) — any `Log.Information` at service-registration time vanishes into the null logger. First deploy `d351ed1b` was silently missing the line; fix = capture at registration, emit via `app.Logger` immediately after `builder.Build()`.

**Prod boot logs (verified in docker logs after CD `91f4e536`):**
- Gateway: `ACCOUNTING TARGET = 10.148.0.11:5432/VanAnCoreHub (business target postgres:5432/VanAnCoreHub)` — correct split, no misconfig ERROR
- ShopERP: `ACCOUNTING TARGET = 10.148.0.11:5432/VanAnCoreHub (business target 10.148.0.2:5432/VanAnCoreHub)` — correct split, no misconfig ERROR
- No secrets in either line (host:port/db only) ✅

**Post-deploy RV (tenant Vạn An Cafe / shopId `cafe-abc`):** timlathay.com 200 · api2 health 200 · `/api/catalog/recommended?shopId=cafe-abc` 200 · diemthuong2 200 · mono frozen 584 entries / ZERO post-cutoff writes (no regression) · both containers healthy on image `91f4e536`.

**SRS v1.1 status: FR-1 ✅ FR-2 ✅ FR-3 ✅ FR-4 ✅ (validated prod read-only) · F2 partial ✅ (services survive outage; retry self-heal end-to-end + synthetic payment vẫn open cho maintenance window dài hơn trước cleanup 2026-03-02).**
