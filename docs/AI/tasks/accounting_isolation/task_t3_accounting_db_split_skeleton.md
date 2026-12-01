# TASK T3 — ACCOUNTING DB SPLIT MỨC-1 (🦴 SKELETON — chi tiết hóa sau T1 verdict)

> **Status:** ⬜ NEW — chưa start · 🦴 SKELETON — chỉ skeleton, KHÔNG chi tiết hóa cho tới khi T1 có verdict
> Master plan: `docs/AI/plans/track-a-accounting-isolation-master-plan.md` · Spec: `docs/design/cell-based-regional-scale.md` v1.8 §16.9
> Phụ thuộc: T1 verdict GREEN/YELLOW · T2 không block nhưng nên merge trước để tránh migration conflict

## ⚠️ LÝ DO SKELETON
Khối lượng thật của task này phụ thuộc kết quả T1 audit. Chi tiết hóa bây giờ = viết plan trên giả định chưa verify. Card này chỉ xác lập khung phases + nhánh quyết định; các steps cụ thể (SQL copy, verification queries, rollback drill script) viết sau T1.

## MỤC TIÊU (phát biểu §16.9)
Trỏ `ACCOUNTING_CONNECTION_STRING` → PostgreSQL trên VPS riêng, migrate ~18 bảng accounting cluster, **app code gần như không đổi**. Thực chất: migration + config + ops runbook — không phải refactor.

## CONDITIONAL BRANCHES (từ T1 verdict)
| Verdict | Nhánh T3 |
|---|---|
| GREEN | Direct: phase 1→7 bên dưới, không cần tách query trước |
| YELLOW | Thêm phase 0: tách các query trộn thành sequential fetch (app-code change trước), rồi mới 1→7 |
| RED | STOP — report user, re-decision (có thể Mức-1 không khả thi ở thời điểm này) |

> **✅ T1 DONE 2026-12-02 — VERDICT GREEN** (`t1_audit_report.md`): nhánh **direct**, phase 0 BỎ. Key updates từ audit:
> - **F3 = 60-70% effort của T3:** 1 concrete `VanAnDbContext` implement cả 2 interfaces + 1 migration set → phase 2 phải chốt kiến trúc: 2 context classes hay subset migrations
> - **F1:** `GeneralLedgerService` cast `as VanAnDbContext` đọc `.Tenants` → fix bằng inject `IVanAnDbContext` (thêm vào phase 4)
> - **F2:** shared change tracker risk — SaveChanges qua interface nào cũng flush tất cả vì cùng 1 instance → phase 5/6 acceptance phải có test matrix mọi write paths sau repoint
> - **F4/F6/F7:** preconditions 3+4 của §16.9 đã RESOLVED by design (posting decoupled sẵn, PendingInvoiceQueue dead schema, invoice flow business-side)

## PHASE SKELETON

### Phase 0 (chỉ nếu YELLOW) — Query decoupling
- Tách từng query trộn thành: fetch business → fetch accounting (hoặc ngược lại), combine in-memory
- Từng query = 1 commit nhỏ, test riêng — không big-bang
- Formula mixing: tách data sources trong DataProvider resolution path

### Phase 1 — Provision VPS + PG
- Cost-check VPS VN trước (residency §16.7: ưu tiên VN nếu hợp lý; nếu đắt quá → GCP Singapore, isolation value vẫn đạt)
- PG version khớp production hiện tại · backup job + retention policy (≥10 năm — sổ kế toán)
- Network: chỉ Gateway/ShopERP reach được — internal-only như metering pattern

### Phase 2 — Schema migration
- EF migration target mới cho accounting cluster trên DB mới
- Kiểm chứng: migration apply sạch trên clone trước khi production

### Phase 3 — Data copy + verify
- Copy accounting tables từ PG hiện tại sang DB mới (downtime ngắn hoặc pg_dump selective)
- Verify: row counts + checksums per table + spot-check voucher sequences liên tục (gap-free requirement!)

### Phase 4 — Same-tx boundary handling
- Order→entry: xác nhận entry post qua `EntryPostingStatus` worker (không cùng tx order) HOẶC chấp nhận eventual + job detect order-không-có-bút-toán
- `PendingInvoiceQueue` degrade path: accounting VPS down → queue giữ local, retry — verify bằng chaos test nhỏ

### Phase 5 — Repoint connection string (rolling)
- Dev trước → smoke → production
- Giữ DB cũ read-only ≥2 tuần (rollback window — trỏ lại conn string là xong)

### Phase 6 — Dual-run verification
- Report parity: BalanceSheet/TrialBalance/HKD books render từ DB mới khớp DB cũ
- Voucher sequence gap-check per MST
- Entry→JE posting lag monitor

### Phase 7 — Cutoff + cleanup
- Freeze DB cũ · runbook cập nhật · monitoring alerts mới (accounting DB down = invoice degrade, không phải POS down)
- Rollback drill: thực hành trỏ lại conn string 1 lần trên staging trước khi tin là xong

## RỦI RO RIÊNG
| Rủi ro | Giảm thiểu |
|---|---|
| Data copy lệch trong lúc traffic đang chạy | Copy trong low-traffic window + verify checksums + giữ write-lock ngắn nếu cần |
| VoucherSequence gap-free vỡ trong migration | Verify continuity explicitly — đây là requirement pháp lý TT152 |
| Session đang chạy giữ conn cũ | Rolling restart + conn string change là atomic per-instance |
| 2 DB phải cùng backup consistency | Chấp nhận eventual — accounting và business đã không same-tx sau split (đó là bản chất Mức-1) |

## ACCEPTANCE (skeleton level — chi tiết hóa sau T1)
- [ ] Verdict T1 đã có và nhánh đã chọn tường minh
- [ ] Mỗi phase có owner-verify checkpoint trước khi sang phase sau
- [ ] Rollback drill pass trước cutoff
- [ ] RV 5-layer sau repoint production

## QUYẾT ĐỊNH
| Q | Vấn đề | Quyết định |
|---|---|---|
| Q1 | Có migrate ShopERP-side accounting không? | ❌ Không — ShopERP đã trỏ accounting riêng qua `ACCOUNTING_CONNECTION_STRING` sẵn; scope này là Gateway-side PG |
| Q2 | DB cũ xóa khi nào? | Không xóa trong task này — freeze read-only, quyết định xóa là task riêng sau ≥1 quý chạy ổn |
