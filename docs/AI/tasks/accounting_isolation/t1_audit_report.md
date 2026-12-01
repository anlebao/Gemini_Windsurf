# T1 AUDIT REPORT — Cross-Context Join & Formula Audit

> **Ngày:** 2026-12-02 · **Method:** task_t1_join_formula_audit.md · **Scope:** 3_CoreHub/Services + 2_Gateway + 5_WebApps/ShopERP
> **Kết luận sớm:** VERDICT **GREEN** — 0 query trộn cùng-LINQ, seam compile-time enforced, schema zero cross-FK

---

## VERDICT: 🟢 GREEN

**0 query trộn accounting+business trong cùng LINQ** (criteria GREEN: 0–3). T3 đi nhánh **direct** — không cần phase tách query trước. Phát hiện chính: coupling thật nằm ở **cấu trúc concrete class + migration**, không phải ở queries.

---

## 1. INVENTORY — DUAL-CONTEXT FILES (8 files, tất cả sequential use)

| File | Contexts | Pattern | Verdict |
|---|---|---|---|
| `OrderService.cs` | `IVanAnDbContext` + `IAccountingDbContext` + concrete `VanAnDbContext` | Entries qua payment path riêng; `_pgDbContext` **dead param** (inject nhưng không dùng) | ✅ clean |
| `SmartPreAggregationService.cs` | `_context` + `_accountingContext` | entries query (L251) và tenant fetch (L299) ở **method riêng** | ✅ clean |
| `GeneralLedgerService.cs` | `IAccountingDbContext` + cast `as VanAnDbContext` | ⚠️ cast escape hatch đọc `.Tenants` (L215) — xem §5 | ⚠️ 1 spot nhỏ |
| `HKDBookGenerationService.cs` | `_context` + `_accountingContext` | `_context.Tenants` (L50/82/123) và `JournalEntries` (L192) — statement riêng | ✅ clean |
| `TenantConversionService.cs` | `_dbContext` + `_accountingContext` | entries query pure single-cluster (L146) | ✅ clean |
| `TenantManagementService.cs` | `_dbContext` + `accountingDbContext` | guard `AnyAsync` entries standalone (L244) | ✅ clean |
| `DnsnBookService.cs` | `IVanAnDbContext` + `IAccountingDbContext` | constructor dual-inject, usage sequential | ✅ clean |
| `AccountingReconcileService.cs` | `db` + `accountingDb` | fetch entries (L56) và orders (L59) **2 query riêng**, reconcile in-memory — đúng pattern decoupled sẵn | ✅ clean |

**Quan trọng:** EF Core không thể compose 1 query qua 2 context instances — mixing cùng-LINQ qua interfaces là **bất khả thi về mặt kỹ thuật**, code như vậy không thể tồn tại trong production đang chạy. Lỗ hổng duy nhất là concrete `VanAnDbContext` (chứa cả 2 clusters) — đã audit riêng ở §2.

## 2. CONCRETE-CONTEXT INJECTORS (16+ files) — mixing holes tiềm tàng

Booking cluster (`AvailabilityService`, `BookingAccountingService`, `BookingFinancialService`, `BookingService`, `CommissionService`, `OfferingService`, `QRAttributionService`, `StaffService`) + `CustomerMergeService` + `CustomerOnboardingService` + `FacebookLeadService` + `LeadConversionService` + `LeadManagementService` + `NotificationCenterService` + `ComplianceService` + `VasFeatureFlagService` + `EInvoiceOrchestrator`:

**Tất cả access ZERO accounting DbSets** (grep-verified: 0 hits trên 18 accounting DbSet names). Chúng dùng concrete context cho business entities (Booking, CommunityRoles, ElectronicInvoices...). Sau split: không bị ảnh hưởng vì business context vẫn là `VanAnDbContext` trong cùng process.

## 3. SEAM KIẾN TRÚC — compile-time enforced

- `IVanAnDbContext`: **85 business DbSets** — `IAccountingDbContext`: **18 accounting DbSets** — **disjoint hoàn toàn** (grep overlap: empty). Code dùng interface không thể chạm cluster kia.
- Schema-level: **zero cross-cluster FK constraints** — `OrderPayment.OrderId` chỉ là indexed property không FK (`CashBankConfigurations.cs` L25-38), `PendingInvoiceQueue.OrderId` value-converted property không navigation (config L16-17), `AccountingEntry` chỉ self-reference `ReversalEntryId`, `JournalEntry` owned-lines intra-cluster.
- Migration vật lý của accounting tables sang DB riêng **không vướng constraint nào**.

## 4. FORMULAS — clean

- `DataProviderService` inject **chỉ** `IAccountingDbContext` — mọi query pure `AccountingEntries` single-entity.
- Formula functions inventory: `SUM_ACCOUNT`, `SUM_ACCOUNT_BY_INDUSTRY` (+COUNT variants) — **không tồn tại** `SUM_ORDER`/`SUM_PRODUCT` hay function nào đọc business data.
- `SUM_ACCOUNT_BY_INDUSTRY` filter `IndustrySector` — **denormalized property trên chính AccountingEntry** (L138-140), không join Tenants.
- Kết luận: zero formula mixing nguồn vận hành+kế toán.

## 5. PHÁT HIỆN PHỤ — breakage/attention points cho T3

| # | Finding | Severity | Xử lý |
|---|---|---|---|
| F1 | `GeneralLedgerService` cast `as VanAnDbContext` đọc `.Tenants` (L215-216). Sau split nếu accounting context không còn là `VanAnDbContext` → cast null → tenant info **silently missing** trong sổ cái (degrade gracefully — return null, không crash) | LOW-MED | Fix nhỏ: inject thêm `IVanAnDbContext` thay cast — nên làm trong T3 phase 4 |
| F2 | **Shared change tracker:** production hiện cả 2 interfaces resolve cùng 1 instance `VanAnDbContext` → `SaveChanges` qua interface nào cũng flush MỌI pending changes. Sau split, entities add-nhưng-không-save-qua-đúng-interface sẽ **im lặng không persist** — không audit được hết bằng static analysis | MED | T3 phase 4/5: runtime verification bắt buộc — test mọi write path sau repoint, đặc biệt payment/entry flows |
| F3 | **Cấu trúc trung tâm:** 1 concrete `VanAnDbContext` implement cả 2 interfaces + 1 migration set tạo ALL tables trong 1 DB. Split đòi hỏi: 2 context classes hoặc 2 instances + subset schema migrations — **đây là phần việc chính của T3**, không phải app-code refactoring | STRUCTURAL | T3 phase 2 — quyết định kiến trúc context (xem §8) |
| F4 | `PendingInvoiceQueue` là **dead schema** — entity + config + DbSet trong interface tồn tại nhưng ZERO app code dùng (grep toàn repo: chỉ migrations + 1 comment trong ShopERPDbContext). Precondition 4 của §16.9 phần lớn **bốc hơi** | INFO | HKD invoice flow thực tế đi qua `EInvoiceOrchestrator` → `ElectronicInvoices` (business cluster) — chỉ dùng `ElectronicInvoices` + `SystemSettings`, zero accounting dependency |
| F5 | Accounting reports cần tenant metadata (tên/địa chỉ): `GeneralLedger`, `HKDBookGenerationService` (L50/82/123), `SmartPreAgg.GetTenantAsync`, `DnsnBookService` — tất cả **sequential reads**. Mức-1 split KHÔNG gỡ business context khỏi process — cả 2 contexts cùng tồn tại, chỉ trỏ 2 DBs khác nhau → các reads này **tiếp tục hoạt động không đổi** | INFO | Không cần sửa — key insight của Mức-1 |
| F6 | Order→entry posting **đã decoupled transactionally sẵn**: order+outbox commit atomically (`CommitAtomicallyAsync` L1330-1347) KHÔNG chứa entries; entries tạo trong payment path (`GenerateForPaymentAsync`) qua `_accountingDbContext.SaveChangesAsync` riêng (L382). Behavior sau split **giống hệt** hiện tại | INFO | Precondition 3 của §16.9 — RESOLVED by design sẵn |
| F7 | `VoucherNumberService` consumers: `AccountingEntryService`, `CongNoService`, `InternalTransferService`, `ManualJournalVoucherService`, `PurchaseReceiptService` — tất cả accounting-cluster services, voucher sequences không bị business flows gọi trực tiếp | INFO | Intra-cluster — không vấn đề |
| F8 | Gateway controllers: **zero** inject `IAccountingDbContext`, zero direct accounting DbSet access — tất cả qua services. ShopERP razor: zero direct accounting access | INFO | UI/API layer clean |

## 6. POSTING ASSUMPTIONS (precondition 3)

✅ **RESOLVED** — xem F6. Không có same-tx order→entry nào cần gỡ. `OrderPayment` write cũng qua accounting context riêng (L371-384) với dedupe unique index `(TenantId, SourceEventId)`.

## 7. INVOICE QUEUE DEPS (precondition 4)

✅ **MOSTLY EVAPORATED** — `PendingInvoiceQueue` dead schema (F4). E-invoice flow thật: `EInvoiceOrchestrator` (business-side, `ElectronicInvoices`+items). Invoice issuance không chạm accounting cluster trong issuance path. Accounting VPS down → invoice issuance **không bị ảnh hưởng trực tiếp**; ảnh hưởng gián tiếp duy nhất là entries/voucher sequencing — đã có retry machinery (`EntryPostingStatuses`, `JournalPostingRetryWorker`).

## 8. CÒN LẠI CHO T3 (không phải blocker)

1. **F3 là việc chính:** tách model/migration thành 2 context classes (hoặc subset migrations) — quyết định kiến trúc cần chốt trong T3 phase 2, ước lượng đây là 60-70% effort của T3
2. **F1 fix nhỏ** (1 file, vài dòng)
3. **F2 runtime verification** — test matrix các write paths sau repoint
4. Dead schema `PendingInvoiceQueue` — cân nhắc drop hoặc giữ (quyết định riêng, không block)

## KHUYẾN NGHỊ

T3 proceed nhánh **GREEN/direct**: không cần phase 0 query-decoupling. Effort tập trung vào: context/migration split (F3) → data copy → repoint → verify. Cập nhật task card T3: bỏ phase 0, thêm F1 fix vào phase 4, F2 vào phase 5/6 acceptance.
