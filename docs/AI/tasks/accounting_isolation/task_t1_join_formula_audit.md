# TASK T1 — CROSS-CONTEXT JOIN & FORMULA AUDIT (ANALYSIS-ONLY)

> **Status:** ✅ DONE 2026-12-02 — VERDICT **GREEN** · report: `t1_audit_report.md` · 0 query trộn cùng-LINQ, coupling thật = concrete class + migration structure (F3)
> Master plan: `docs/AI/plans/track-a-accounting-isolation-master-plan.md` · Source: `docs/design/cell-based-regional-scale.md` v1.8 (§16.9 precondition 1+2)
> T3 chỉ được chi tiết hóa sau khi T1 xong — audit là cái quyết định khối lượng thật

## MỤC TIÊU
Inventory chính xác mức độ coupling giữa accounting entities và business entities trong code hiện tại, để quyết định T3 đi nhánh nào (GREEN/YELLOW/RED). KHÔNG sửa gì — chỉ đọc và ghi report.

## CÂU HỎI CẦN TRẢ LỜI
1. Có bao nhiêu LINQ query trộn accounting entities (`IAccountingDbContext` DbSets) với business entities trong **cùng 1 query** (join/group/select mixing)? — cùng EF model nên không báo compile, gãy runtime khi tách DB
2. Formula nào trong `FormulaParser`/`TemplateCalculationEngine`/`SUM_ACCOUNT`/DataProvider paths trộn nguồn vận hành + kế toán trong 1 phép tính?
3. Chỗ nào giả định order→entry posting cùng transaction tại Gateway?
4. `PendingInvoiceQueue`/HKD invoice flow phụ thuộc gì vào business data trong cùng transaction?

## STARTING POINTS (từ ADR-001 audit 2026-07 + v1.8 audit)
- Dual-context inject đã biết: `TenantConversionService` · `SmartPreAggregationService` · `HKDBookGenerationService` · `DataProviderService` (recategorized)
- `OrderService` inject cả `IVanAnDbContext` + `IAccountingDbContext` + `VanAnDbContext` (3 contexts!) — audit point quan trọng nhất
- `InvoiceIntegrationService` — 2-phase
- `IAccountingDbContext` cluster ~18 DbSets: AccountingEntries, JournalEntries, AuditLogs, PendingInvoiceQueues, AccountCharts, PeriodClosingStatuses, EntryPostingStatuses, TenantAccountCharts, AccountMappingRules, VoucherSequences, Attachments, BankAccounts, InternalTransfers, OrderPayments, ReconciliationItems, BankStatementLines, PurchaseReceipts, PurchaseReceiptLines
- ~34 services dùng `IAccountingDbContext` trong 3_CoreHub

## METHOD
1. Grep tất cả file inject ≥2 DbContext types trong `3_CoreHub/Services` + `2_Gateway` — grep `_accounting.` / `_business.` / `_vanAn.` usage trong file đó
2. Đọc tay từng file dual-context, liệt kê query nào cross-reference cả 2 context trong cùng LINQ expression (KHÔNG tính sequential use — chỉ tính cùng query join)
3. Search formula definitions: `SUM_ACCOUNT`, `SUM_ORDER`, `SUM_PRODUCT`... — formula nào mix nguồn?
4. Trace order→entry posting path: `OrderService.CommitAtomically` — entry post cùng SaveChanges hay qua EntryPostingStatus worker?
5. Trace `PendingInvoiceQueue` dequeue path — business data nào cần trong cùng tx?

## DELIVERABLE — `docs/AI/tasks/accounting_isolation/t1_audit_report.md`
| Section | Nội dung |
|---|---|
| Inventory | Bảng: file · dual-context? · số query trộn · mô tả từng query (line ref) |
| Formulas | Bảng: formula · nguồn data · trộn vận hành+kế toán? |
| Posting assumptions | Order→entry same-tx paths liệt kê đầy đủ |
| Invoice queue deps | PendingInvoiceQueue coupling points |
| **Verdict** | GREEN / YELLOW / RED (bên dưới) |

### Verdict criteria
- **GREEN:** 0–3 query trộn, đều tách được đơn giản → T3 direct
- **YELLOW:** 4–15 query trộn hoặc có formula mixing → phase tách query trước, T3 sau đó
- **RED:** >15 query trộn hoặc cross-dependency load-bearing sâu → STOP, report lại user re-decision

## ACCEPTANCE
- [ ] Mọi file inject ≥2 context đã được đọc tay và liệt kê
- [ ] Report có verdict rõ + bảng inventory với line refs
- [ ] Không modify production code (chỉ tạo report file)
- [ ] Commit local-only

## QUYẾT ĐỊNH
| Q | Vấn đề | Quyết định |
|---|---|---|
| Q1 | Có audit cả UI layer (Blazor pages query trực tiếp)? | ✅ Có — ShopERP pages inject context trực tiếp, cũng phải inventory |
| Q2 | Sequential use (2 context, không join chung query) có tính vi phạm không? | ❌ Không — chỉ query trộn trong cùng LINQ mới gãy khi tách DB |
