# Task CE-3.2 — Distribution Approval + Payout Voucher (maker≠checker)

> Depends: CE-3.1 (`f498dd8e` — runs Proposed) · A1 TNCN (`52fe4746` — ITncnWithholdingService.ComputeAsync reusable)
> Branch: `main` · Spec: `htx_economic_governance_spec.md` §6 CE-3 · Roadmap Q-CE3 (voucher-first, tiền chạy ngoài)

## 1. MỤC TIÊU

Đóng vòng phân phối: run `Proposed` → **Approved** (checker ≠ maker) → **phiếu chi PC** (JournalEntry PG) → **Paid** (đánh dấu tay sau chuyển khoản ngoài hệ thống).
TNCN khấu trừ tính per-member khi approve (reuse A1 config + rules).

## 2. FLOW

```
Proposed ──ApproveAsync(checker)──► Approved ──VoucherAsync──► Approved + JE (PC-…)
   │                                                            │
   └── Cancel (chỉ Proposed)                                    └── MarkPaid ──► Paid
```

- **Maker≠checker:** `approvedByUserId != run.ComputedByUserId` — domain guard (4-eyes).
- **Re-run:** alive run Approved/Paid → `GenerateProposalAsync` THROW (không supersede run đã cam kết tiền). Cancel chỉ Proposed.
- **Voucher trước, tiền sau:** MarkPaid yêu cầu voucher đã tạo (chứng từ 02-TT trước khi tick đã chi).

## 3. DESIGN

### 3.1 Domain (extend `CoopDistributionRun`/`CoopDistributionDetail`)
- Run += `ApprovedByUserId`, `ApprovedAt`, `PaidByUserId`, `PaidAt`, `PayoutVoucherNumber`, `PayoutJournalEntryId`
- `Approve(userId)` — guard Proposed + userId != ComputedByUserId
- `SetPayoutVoucher(journalEntryId, voucherNumber)` — chỉ Approved
- `MarkPaid(userId)` — chỉ Approved + voucher đã set
- Detail += `WithheldAmount` (default 0), `NetAmount` (default = TotalAmount); `ApplyWithholding(withheld)` — guard 0 ≤ withheld < Total; Net = Total − withheld

### 3.2 Service (`CoopDistributionService` extend; optional deps `ITncnWithholdingService?`, `IVoucherNumberService?`)
- `ApproveRunAsync(runId, approverId)` — per detail: member → `MemberCustomerId` → `ComputeAsync` (A1); member không customer → treat như cá nhân không MST (config enabled + gross ≥ threshold → rate). `ApplyWithholding` → NetAmount.
- `CreatePayoutVoucherAsync(runId)` — Approved only; idempotent (JE đã link → trả lại). JE `ReferenceType="CoopDistributionPayout"`, `ReferenceId=runId`, postingPurpose Other:
  - Nợ **421** = Σ gross (lợi nhuận phân phối)
  - Có **111** = Σ net (chi tiền mặt/ngân hàng ngoài)
  - Có **3335** = Σ withheld (thuế TNCN phải nộp — chỉ khi >0)
  - `EnsureBalanced()`; số `PC-YYYY-NNNNN` qua `IVoucherNumberService` (fail-safe null).
- `MarkPaidAsync(runId, userId)` — Approved + voucher → Paid + PaidBy/PaidAt.

### 3.3 API (`api/admin/htx/distributions`, SystemAdmin)
- `POST {id}/approve` · `POST {id}/voucher` · `POST {id}/mark-paid`

### 3.4 UI (`/admin/htx/distributions` extend)
- Run card: nút **Duyệt** (Proposed) → **Tạo phiếu chi** (Approved, chưa voucher) → **Đã chi** (có voucher)
- Details grid += cột Khấu trừ TNCN + Thực nhận (net); header += voucher number + badge status
- KhachLink `/coop/statement` += section "Đã quyết toán" (Paid runs của member: kỳ, net, voucher)

### 3.5 Tests (TDD)
- Domain: Approve guard (status + maker≠checker), MarkPaid guard (voucher), ApplyWithholding invariant
- Service: approve→stamp withholding (có/không TaxCode, no-customer), voucher JE balanced + idempotent + PC number, paid flow, re-run blocked khi Approved/Paid
- bUnit: run card actions theo status

## 4. CONSTRAINTS
- Tiền chạy NGOÀI hệ thống (bank thủ công) — hệ thống chỉ ghi chứng từ + trạng thái (Q-CE3).
- Run Approved/Paid = committed — không regenerate/cancel.
- TNCN chỉ tính khi `TncnWithholding.Enabled` tenant ON (A1 config) — mọi số withheld snapshot trên detail.
- Multi-tenant mọi query; `guard-check.ps1` PASS trước commit.

## 5. OPEN
- A2 invoice-obligation vẫn là hard gate trước payout THẬT (pilot chi bank thủ công được phép sau A1).
- Q: trích quỹ FundTrich/OtherTrich có tự ghi `FundEntry` vào `HtxCommonFund` khi Paid? → **Bỏ scope** — ghi tay qua `/admin/htx/fund` (đã có UI), tránh double-entry phức tạp trong pilot.
