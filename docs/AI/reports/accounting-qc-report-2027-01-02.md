# Accounting Domain QC — Test Execution Report

**Date:** 2027-01-02 · **Mode:** QC_TEST (qc_spine_test.md + qc-lead-testing) · **Host:** HP QC host 192.168.1.146 (`app2-demo`/`api2-demo`, image `:dev` + dev-artifacts mount)
**Tenants:** qc-dn `…00d0` (TT133) · qc-hkd `…00a1` (TT152) · qc-htx `…00b2` (TT71) · qc-dnsn `…00c3` (TT58)
**Baseline:** SRS v1.2 §13.1 (AT-001→AT-024) · **Findings ledger:** `docs/AI/qc-assets/accounting-qc-findings-log.md`

## 1. Ma trận AT × regime (summary — evidence per row trong findings log)

| AT | Nội dung | dn(TT133) | hkd(TT152) | htx(TT71) | dnsn(TT58) |
|---|---|---|---|---|---|
| AT-001 | Phiếu thu tiền mặt → JE N111/C511 | PASS | PASS | PASS | PASS |
| AT-002 | Bán chịu → N131/C511 | PASS | n/a(accrual off) | by-design | by-design |
| AT-003 | Phiếu chi → N642/C111 | PASS | PASS | PASS | PASS |
| AT-004 | Thu nợ KH → trừ công nợ | PASS | by-design | by-design | by-design |
| AT-005 | Thu 1 lần → FIFO allocation nhiều khoản nợ | PASS (8tr−6tr=2tr còn lại) | — | — | — |
| AT-006 | Thu vượt nợ → dư thành trả trước | PASS (20tr/10tr nợ → −10tr) | — | — | — |
| AT-007 | Nhập mua trả chậm → N156/C331 | PASS (Draft→Approve→Post) | — | — | — |
| AT-008 | Trả hàng NCC → reversal | PASS | — | — | — |
| AT-009 | Trả hàng KH (order-level) | **PARTIAL** — không có order-level return flow; reversal per-entry PASS (swap Dr/Cr, IsReversal, ReversedJournalId link) | — | — | — |
| AT-010 | Bút toán đảo (reversal) | PASS | — | — | — |
| AT-011 | Chuyển tiền nội bộ → N1121/C111 | PASS (CT-2027-00001, 50tr) | — | — | — |
| AT-012 | Duplicate entry 5 phút → reject | PASS (server-side, 500 thô — note) | — | — | — |
| AT-013 | Post kỳ đã khóa → reject | PASS (InvalidOperationException đúng, HTTP 500 — note) | — | — | — |
| AT-016 | Unbalanced JE → domain reject | PASS by-domain (`EnsureBalanced` JournalEntry.cs:148) | — | — | — |
| AT-018 | Cross-tenant read/write | PASS (claim thắng body; hkd token chỉ thấy hkd rows) | — | — | — |
| AT-023 | Rounding 2 chữ số (123456.789→123456.79) | PASS | — | — | — |
| Sweep | ΣDr=ΣCó mọi JE × 4 tenant | **PASS — 46 JE, 0 unbalanced** | | | |

"—" = regime chung hành vi (gom nhóm theo plan §rủi ro; accrual JE chỉ DN/HTX theo `AccrualReceivableJE` flag).

## 2. Order→Accounting bridge (seam2) — PASS sau BUG-B3-1 fix

order → SQLite sync (~6s) → payment webhook → **3 JE**: N111/C511 net revenue + N111/C3331 VAT + N632/C156 COGS (sau BUG-B4-1 fix; trước fix C111).

## 3. Regime matrix (B6)

| Tenant | Sổ | Kết quả |
|---|---|---|
| qc-dn | B01a/B02/B03/B09-DNN | PASS |
| qc-htx | B01/B02/B09-HTX (no B03 — by design) | PASS |
| qc-hkd | Sổ HKD page + VAS APIs 403 (`VasFeatureFlagService`) | PASS |
| qc-dnsn | S1-DNSN + S4a-DNSN generate | PASS (sau BUG-B6-1 + B6-2 fix; `Revenue_OtherBusiness`=1,190,909 khớp 1.1tr+90.9k entries NULL-sector) |

## 4. Bugs — phân loại

| ID | Sev | Loại | Status | Commit |
|---|---|---|---|---|
| BUG-B3-1 OrderCreated thiếu routingKey → order không xuống ShopERP, không bút toán | P0 | code bug | FIXED + RV | `301df1e2` |
| BUG-B4-1 order-cogs Có {cash}→C111 thay vì C156 (mọi regime) | P1 | code bug | FIXED + RV (N632/C156=140k; DB rules patched + seeder) | `a7316c0c` |
| BUG-B6-1 ValidateFormula check SUM_ACCOUNT trước BY_INDUSTRY → S1/S2a/S3a-DNSN "Invalid formula" | P1 | code bug | FIXED + RV | `bae31d49` |
| BUG-B6-2 Pre-agg chỉ resolve HKDGroup → DNSN books all-zero | P1 | code bug | FIXED + RV (16 aggregates, OtherBusiness=1,190,909) | `a7316c0c` + `d8fc16ff` (DI) |
| AT-009 order-level return không tồn tại | P2 | design friction | known-issue — chỉ có per-entry reversal | — |
| Domain reject → HTTP 500 thô (AT-012/013) | P2 | design friction | note — nên map 4xx | — |
| `GenerateAllBooksAsync` nuốt exception → UI "Chưa tạo" mơ hồ | P2 | code bug (observability) | OPEN | — |
| POST bare `/api/accounting-entries` → YARP fallback → 502 | P2 | guide bug | documented trong ledger | — |
| `IndustrySector` chưa được gán khi post entries → mọi doanh thu rơi OtherBusiness | P2 | design friction | OPEN — seed/UI phải set sector | — |

OPS notes: OPS-1 CD Multi-VPS SSH timeout (pre-existing, ngoài scope); OPS-2 dev-artifacts bind-mount che binary image (đã sync; lesson ghi trong ledger).

## 5. Go/No-Go — đối chiếu §0.4

| Gate | Kết quả |
|---|---|
| JE nào ΣNợ≠ΣCó | **0 vi phạm / 46 JE** — GO |
| Post vào kỳ khóa | Reject đúng (server-side) — GO |
| Cross-tenant leak | Không leak (claim wins) — GO |
| Sổ sai mẫu thông tư | 4/4 regime đúng mẫu — GO |
| P0 bugs | BUG-B3-1 fixed+RV — GO |
| P1 bugs | BUG-B4-1, B6-1, B6-2 fixed+RV — GO |

## → **GO** (có điều kiện)
Điều kiện theo dõi: (1) patch `AccountMappingRules.order-cogs→{inventory}` phải áp cho prod DB khi deploy (seeder idempotent — chỉ fix row mới); (2) P2 còn mở: order-level return flow, error→4xx mapping, exception swallowing trong book generation, IndustrySector assignment.

## 6. Regression candidates (đáng automate)

1. AT-012/013 negative path — duplicate + locked-period reject (đổi expected code khi map 4xx).
2. AT-018 cross-tenant matrix — claim-vs-body × 4 tenant (đã có `RepositoriesTenantScopeTests` baseline).
3. BUG-B3-1: order `POST /api/orders` → OrderCreated routed → SQLite sync → JE triple (revenue/vat/cogs C156) — e2e bridge test.
4. BUG-B6-1: `ValidateFormula(SUM_ACCOUNT_BY_INDUSTRY(...))` unit test — thứ tự check substring.
5. BUG-B6-2: TT58 tenant → pre-agg >0 values + S1 TotalRevenue>0.
6. Voucher numbering sequential PT/PC/CT per tenant.
7. FIFO công nợ allocation (AT-005) + overpayment→trả trước (AT-006).

## 7. Doc patches đề xuất

- `deploy/demo/README.md` hoặc dev-watch docs: thêm gotcha **dev-artifacts mount che image** — verify binary = check `dev-artifacts/<svc>` mtime, hoặc `docker cp` từ image vào artifacts sau mỗi pull `:dev`.
- AT-009 spec gap: ghi "chưa có order-level customer-return; dùng reversal per-entry" vào SRS §13.1 note.
- JWT claim note: app2 (ShopERP) cần cả `role` + URI role claim; gateway chỉ `role`.
