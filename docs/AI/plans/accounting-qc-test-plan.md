# QC TEST PLAN — FULL NGHIỆP VỤ KẾ TOÁN (4 REGIME)

> Created: 2027-01-01 · Mode: QC_TEST (`.devin/workflows/qc_spine_test.md` + skill qc-lead-testing)
> Fix handoff: `.devin/workflows/qc_fix_handoff.md`
> Env: **HP QC host** `vanan@192.168.1.146` (ssh `-i ~/.ssh/vanan_demo_key`) — app2-demo.timlathay.com
> Regime scope: **DN TT99/133 · HKD TT152 · HTX TT71 · DNSN TT58** (4 QC tenant)
> Surfaces: **VoucherEntry form + VoucherTypeRegistry · Order→Accounting bridge · Công nợ + Period Closing** (Smart Entry KHÔNG trong đợt này)

---

## 0. QUYẾT ĐỊNH KHUNG (đã chốt với user 2027-01-01)

| # | Quyết định |
|---|---|
| D1 | Môi trường: HP QC host. KHÔNG chạy local. dev-watch phải PAUSE trong QC window (qc-environment-plan rule 3) |
| D2 | Full 4 regime — mỗi regime 1 QC tenant riêng, prefix `qc-` |
| D3 | Smart Entry out-of-scope đợt này (LLM seam riêng, đề xuất đợt 2) |
| D4 | Loạt fix cross-tenant leak (6 repo + 2 controller + `RepositoriesTenantScopeTests.cs`) → **verify + commit + deploy TRƯỚC khi QC** (PR-1) |
| D5 | Payment ngoài (Tingee) KHÔNG thuộc spine kế toán — công nợ/thu chi ghi tay qua voucher, không cần giao dịch thật |

## 0.1. Traceability baseline

- **Chính:** `docs/specs/SRS_ShopERP_Accounting_Engine_v1.2.md` — §7 (nghiệp vụ) + §8 (ma trận định khoản) + §13.1 (AT-001→AT-024)
- **Pháp lý:** `docs/Accounting_Doc/checklist_kiem_soat_phan_mem_ke_toan_erp_UPDATED_2026.md` (audit trail, khóa sổ, COA theo từng TT)
- **Regime specs:** TT152 (S1a-S3a HKD) · TT71 (B01/B02-HTX, voucher TT71 riêng) · TT58 (sổ S1/S2a-d DNSN)
- **Voucher framework:** `docs/specs/SRS_ShopERP_VoucherFramework_v1.0.md` + `voucher-framework-master-plan.md`

## 0.2. Seam map — kế toán

```
ShopERP UI (VoucherEntry/Books/Reports) ──seam1── CoreHub Voucher/Posting services
                                                     │
Orders/PurchaseReceipts (SQLite business) ──seam2── Accounting PG (Entries+JE)
                                                     │
VoucherTypeRegistry + PostingStrategy ──seam3── JE → Sổ cái/Sổ chi tiết/BCTC
                                                     │
Tenant regime config ──seam4── regime-aware posting + sổ mẫu thông tư
                                                     │
CongNo subledger ↔ allocation ↔ GL 131/331 ──seam5── đối chiếu tổng hợp↔chi tiết
                                                     │
PeriodLock ──seam6── posting gate (reject/allow per kỳ)
```

| Seam | Chiến thuật verify |
|---|---|
| seam2 (SQLite→PG bridge) | Đọc ngược **cả hai DB**: sqlite3 `vanan_shoperp.db` + psql accounting DB — UI nói "thành công" chưa đủ |
| seam3 (posting→sổ) | Mọi voucher: psql check JE ΣNợ=ΣCó + định khoản đúng ma trận SRS §8 + số dư TK cập nhật |
| seam4 (regime) | **Cùng 1 input script chạy trên 4 tenant**, diff output sổ — phát hiện regime-bleed (sổ HKD lẫn format DN) |
| seam5 (công nợ) | Đối chiếu subledger↔GL sau mọi thu/trả nợ: Σ chi tiết khách = số dư 131 |
| seam6 (khóa sổ) | Forge posting vào kỳ đã khóa (API trực tiếp, bypass UI) — phải reject server-side |

## 0.3. P-rating

- **P0 (money+trust+legal):** sai định khoản/số dư · ghi sổ trùng (AT-012, AT-017) · post vào kỳ khóa (AT-013) · cross-tenant leak (AT-018) · mất audit trail/immutable violation · JE mất cân đối · công nợ subledger↔GL lệch (AT-019) · sổ sai mẫu thông tư
- **P1 (spine vận hành):** voucher posting happy path từng loại · reversal (AT-014) · rule thiếu TK (AT-015) · allocation nhiều HĐ (AT-005) · đối chiếu tồn kho (AT-020) · in phiếu đúng mẫu
- **P2 (trải nghiệm):** rounding (AT-023) · hủy trước ghi sổ (AT-024) · thông báo lỗi thân thiện · filter/phân trang sổ
- **P3 (đã có automation):** ~25 file unit test `6_Tests/VanAn.Core.Tests/Accounting/*` đã cover logic thuần — QC tay chỉ smoke, tập trung seam cross-DB + UI + multi-regime

## 0.4. Go/No-Go criteria (CHỐT TRƯỚC — không xô lệch)

**NO-GO nếu bất kỳ:** ① AT P0 nào FAIL sau fix+RV · ② còn cross-tenant leak nào (AT-018 ×4 regime) · ③ post được vào kỳ khóa · ④ JE nào ΣNợ≠ΣCó · ⑤ công nợ chi tiết↔tổng hợp lệch không truy vết được · ⑥ sổ mẫu thông tư sai cấu trúc bắt buộc (sai cột/sai ký hiệu sổ).

**GO điều kiện:** AT-001→AT-024 PASS hoặc P2-fail có workaround ghi rõ · 4 regime đều xuất đúng sổ mẫu · mọi money-math verify bằng DB (không bằng UI) · audit trail đầy đủ cho create/reverse/unlock.

---

## PR — PREREQUISITES (trước B1, theo thứ tự)

| # | Việc | Ghi chú |
|---|---|---|
| PR-1 | Verify + commit + push loạt fix cross-tenant leak | `dotnet test` `RepositoriesTenantScopeTests.cs` trước; push qua smoke hook; đợi CI + deploy `:dev` lên HP |
| PR-2 | Implement `qc-seed-accounting.sh` trên HP | Mở rộng pattern `seed-priority-plans.sh`: tạo 4 tenant `qc-dn`, `qc-hkd`, `qc-htx`, `qc-dnsn` + owner `qc-*@vanan.vn` + regime flag đúng + COA seed + số dư đầu kỳ mẫu. **Fail-closed nếu tenant=demo `be8afcb1`** (hard rule) |
| PR-3 | Pause `dev-watch.timer` + pin `IMAGE_TAG` | Ghi lại để bật lại sau đợt |
| PR-4 | Dev-token window protocol | Inline env khi cần auth test; verify 404 sau; log vào run log |

## B1 — API smoke (đầu giờ)

- [ ] Probe 4 QC tenant: login owner, GET `/api/accounting/*` chính → positive-data (KHÔNG `200 []`)
- [ ] Probe route thật từ controller (đọc code, không đoán — bẫy YARP fallback 502)
- [ ] Auth boundary: không token → 401; token tenant A gọi tenant B → 403/404
- [ ] Health: gateway + shoperp + accounting endpoints 200
- [ ] Bất kỳ fail → STOP, fix hoặc báo user trước khi test tay

## B2 — Test data prep (per tenant × 4)

- [ ] COA seed đúng thông tư của regime (111/112/131/156/331/511/632/911...)
- [ ] Số dư đầu kỳ mẫu (OpeningBalance): tiền mặt 50tr, TGNH 200tr, hàng tồn 100tr, phải thu KH-A 30tr, phải trả NCC-B 20tr
- [ ] Master data: 2 khách hàng (KH-A, KH-B), 2 NCC (NCC-A, NCC-B), 3 hàng hóa có giá vốn
- [ ] 1 tài khoản ngân hàng (BankAccount) cho chuyển tiền nội bộ
- [ ] Mapping rules hoàn chỉnh (thiếu rule = AT-015 tự phát sinh ngoài ý muốn)
- [ ] Kỳ kế toán hiện tại OPEN; 1 kỳ trước LOCKED (cho AT-013)

## B3 — Happy path spine (×4 regime)

Voucher spine (VoucherEntry + registry): tạo phiếu thu → chi → chuyển tiền nội bộ → nhập mua → ghi sổ → verify JE psql (ΣNợ=ΣCó, định khoản §8) → sổ cái/sổ chi tiết cập nhật → **in phiếu đúng mẫu thông tư regime đó**.
Order bridge: tạo order POS trên tenant qc-dn → verify JE doanh thu/giá vốn/thuế trong PG accounting + không trùng khi re-deliver.

## B4 — Money path (AT-001→AT-011 ×4 regime, DB-verified)

| AT | Kịch bản | Verify |
|---|---|---|
| AT-001 | Bán thu tiền ngay | 511/3331/1111 + 632/156 đúng; không double-post |
| AT-002 | Bán công nợ | 131↑, KHÔNG có dòng tiền; regime-aware (DN accrual vs HKD cash) |
| AT-003 | Khách ứng trước | 131(ứng)↑ hoặc TK ứng trước, KHÔNG ghi 511 |
| AT-004 | Trả một phần | 131 giảm đúng phần; không doanh thu lại |
| AT-005 | 1 lần thu nhiều HĐ | Allocation đúng từng HĐ; Σalloc ≤ tiền thu |
| AT-006 | Thanh toán thừa | Phần thừa treo riêng theo KH |
| AT-007 | Nhập mua chịu | 156/133↑ + 331 NCC đúng thời điểm |
| AT-008 | Trả hàng NCC | Đảo 156/133/331 liên kết chứng từ gốc |
| AT-009 | Khách trả hàng | Đảo 511/3331/632/156 link giao dịch gốc |
| AT-010 | Hoàn tiền khách | Tiền giảm; không thành chi phí sai |
| AT-011 | Chuyển nội bộ 111→112 | Không 511/642; số dư 2 TK tiền đúng |

**Money math kiểm bằng DB, không bằng UI** — psql cộng lại từng JE line.

## B5 — Negative + compliance (AT-012→AT-024 + checklist)

- [ ] AT-012/017: duplicate posting — gửi 2 request đồng thời / re-deliver NATS → chỉ 1 JE
- [ ] AT-013: post vào kỳ LOCKED qua API trực tiếp (bypass UI) → reject server-side
- [ ] AT-014: đảo chứng từ → JE đảo liên kết, gốc nguyên vẹn (immutable)
- [ ] AT-015: xóa/tắt mapping rule → post fail, lỗi cấu hình rõ
- [ ] AT-016: JE tay nhiều dòng lệch cân → reject
- [ ] AT-018: **cross-tenant ×4** — token tenant A đọc/ghi tenant B → deny (verify lại loạt fix PR-1)
- [ ] AT-019: đối chiếu công nợ — forge lệch subledger↔GL → báo cáo phải hiện chênh lệch
- [ ] AT-021: đổi mapping rule → JE cũ KHÔNG đổi
- [ ] AT-022: kill giữa posting (worker crash) → không partial write / PostingStatus retry
- [ ] AT-023: số tiền lẻ nhiều chữ số thập phân → rounding theo policy, không float drift
- [ ] AT-024: hủy chứng từ trước ghi sổ → không JE/số dư phụ
- [ ] Checklist pháp lý spot-check: audit trail đủ User/Timestamp/old-new · unlock sổ có phê duyệt+vết · âm quỹ/âm kho cảnh báo

## B6 — Regime matrix (điểm khác biệt bắt buộc)

| Check | DN TT99 | HKD TT152 | HTX TT71 | DNSN TT58 |
|---|---|---|---|---|
| Sổ mẫu | Nhật ký chung + Sổ cái | S1a-S3a | B01/B02-HTX (không B03) | S1/S2a-d/S3 |
| Voucher mẫu | TT99/133 | TT152 | Tt71Receipt/PaymentVoucher | TT58 |
| Revenue | Accrual (bán chịu→511) | Cash-basis | Accrual | Theo pp nộp thuế |
| BCTC | B01/B02/B03 | S3a-HKD | B01/B02-HTX | B01/B02-DNSN |

Cùng input script (B3+B4 subset) chạy trên 4 tenant → diff sổ output.

## B7 — Deliverables (đủ 5 mới đóng đợt)

1. `docs/AI/reports/accounting-qc-report-<date>.md` — ma trận AT×regime + evidence mọi dòng
2. Bug reports phân loại code bug / guide bug / design friction
3. Go/No-Go đối chiếu §0.4
4. Regression candidates (đặc biệt AT-012/017/018 — đáng automate)
5. Patch docs/guide nếu hành vi thật ≠ tài liệu

## RỦI RO & NOTES

- **RAM host 3.7GB:** không nhồi thêm — 4 tenant dùng chung DB multi-tenant, không spawn container mới
- **dev-watch pause:** quên bật lại = `:dev` không update sau đợt — ghi vào checklist đóng đợt
- **Cross-tenant fixes (PR-1):** nếu `RepositoriesTenantScopeTests` đỏ → STOP, báo user trước khi QC (baseline bẩn)
- **TT58 DNSN hiệu lực 01/07/2026, TT118 IFRS 01/01/2027** — verify code có đúng thông tư mới không (checklist đã cập nhật)
- **Số vụ việc lớn:** 24 AT × 4 regime ≈ 96 cells — cho phép gom nhóm regime chung hành vi (DN+HTX accrual cùng chạy 1 lần, chỉ diff sổ) để giảm số lần nhập liệu thật, NHƯNG sổ mẫu phải check đủ 4.
