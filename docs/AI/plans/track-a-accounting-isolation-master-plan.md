# MASTER PLAN — TRACK A: ACCOUNTING ISOLATION (Mức-1) + OUTLET PREREQUISITE

> 📋 PLAN — chưa approve · Source: `docs/design/cell-based-regional-scale.md` v1.8 SPEC FREEZE (§16.7 residency · §16.9 isolation · §16.10 Outlet)
> Mục tiêu: tách accounting sang PG/VPS riêng (Mức-1 — conn string + migration, app code giữ nguyên) + Outlet entity prerequisite cho báo cáo thuế đa-tỉnh
> Tiền lệ: ADR-001 split 2026-07 (`docs/AI/tasks/archive/hkd_accounting/accounting_postgresql_online_master_plan.md` — `IAccountingDbContext` đã tách)
> Scope guard: track ĐỘC LẬP cell timeline — làm được ngay cả khi không bao giờ có cell-2. KHÔNG gồm multi-cell P0–P4.

---

## BỐI CẢNH — vì sao track này, vì sao trước

- Design doc v1.8 đã freeze: accounting = control-plane data, không thuộc data-plane cell.
- Residency DECIDED (§16.7): ưu tiên VN cho accounting/PII nếu cost hợp lý — chỉ hiện thực hóa được qua track này.
- Seam đã đào sẵn: `IAccountingDbContext` + `ACCOUNTING_CONNECTION_STRING` + `EntryPostingStatus` retry machinery — Mức-1 là migration+config, không phải refactor.
- Giá trị độc lập cell: blast radius accounting · backup/retention riêng (≥10 năm sổ sách) · MST single-writer trong 1 DB.
- Nguyên tắc xếp thứ tự: việc rẻ + reversible + sinh thông tin đi trước (join audit là kiến thức cần cho mọi split tương lai).

## GIAI ĐOẠN

### T1 — Cross-context join & formula audit (✅ DONE 2026-12-02 — verdict GREEN)
- Inventory mọi LINQ query trộn accounting entities với business entities trong CÙNG 1 query — cùng EF model nên không báo compile, gãy runtime khi tách DB
- Inventory formula `SUM_ACCOUNT`/DataProvider trộn nguồn vận hành + kế toán
- Deliverable: audit report + verdict GREEN/YELLOW/RED → quyết định nhánh T3
- Task card: `docs/AI/tasks/accounting_isolation/task_t1_join_formula_audit.md`
- Risk: ZERO production change — pure analysis

### T2 — Outlet entity (✅ CODE DONE 2026-12-02 — `a7c64a9c`, chờ deploy)
- `Outlet` entity + `Order.OutletId` nullable theo minimal spec §16.10 — KHÔNG UI chọn outlet, KHÔNG multi-outlet inventory/POS/quyền (deferred)
- Prerequisite cho báo cáo thuế đa-tỉnh §16.4
- Task card: `docs/AI/tasks/accounting_isolation/task_t2_outlet_entity.md`

### T3 — Accounting DB split Mức-1 (🔨 IN PROGRESS — Option C approved + Phase 2/3 code done 2026-12-02, chưa deploy)
- T1 verdict GREEN → nhánh direct, không cần query-decoupling
- Quyết định kiến trúc đề xuất: **Option C additive `AccountingDbContext`** (F3 — 60-70% effort) + placement 1a/1b theo cost-check
- 7 phases chi tiết: provision → context skeleton → DI switch → F1/F2 hardening → data copy → repoint+dual-run → cutoff
- Task card: `docs/AI/tasks/accounting_isolation/task_t3_accounting_db_split.md`

### DEFER (ghi nhận, không làm)
- Mức-2 service extraction (accounting service riêng kiểu Metering) · multi-outlet inventory/catalog/POS/quyền · UI chọn outlet · multi-cell P0–P4 · NATS security/federation

## THỨ TỰ & PHỤ THUỘC

```
T1 (analysis) ─┐
                ├─→ T3 chỉ start khi T1 verdict GREEN/YELLOW
T2 (Gate 5) ───┘ (T2 độc lập — không block T3, song song được)
```

## RỦI RO & KIỂM SOÁT

| Rủi ro | Giảm thiểu |
|---|---|
| Audit phát hiện joins dày đặc → T3 phình scope | T1 trước; T3 skeleton có nhánh RED = dừng, re-decision — không cam kết mù |
| Order→entry same-tx ở Gateway gãy khi tách DB | `EntryPostingStatus` retry machinery có sẵn + job detect order-không-bút-toán (T3 step 4) |
| VPS VN đắt hơn GCP → residency "ưu tiên" không đạt | Cost-check là step đầu T3; nếu không hợp lý → vẫn tách nhưng ở GCP (isolation value độc lập placement) |
| +1 PG = +1 gánh nặng ops (backup/monitor) | Template copy từ PG hiện tại; chấp nhận đổi lấy blast-radius + retention policy riêng |
| Scope creep sang Mức-2/service extraction | Master plan ghi DEFER tường minh; mọi đề xuất mở rộng phải qua approval riêng |

## ACCEPTANCE CHUNG

- [ ] T1: audit report đầy đủ + verdict rõ, mọi dual-context file đã đọc tay
- [ ] T2: migration apply sạch, `Order.OutletId` snapshot đúng rule, regression order creation 0 đổi
- [ ] T3 (nếu đi): accounting trên VPS riêng, RV 5-layer pass, rollback drill đã chạy 1 lần
- [ ] guard + build + Core.Tests PASS mỗi task · CD + RV production
