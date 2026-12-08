# TASK CARD: P1 — INVOICE OBLIGATION LAYER (giao dịch → chứng từ bắt buộc)

> Created: 2026-10-21 (master plan Track A2)
> Status: PLANNED — await approval
> **Blocker cho:** giao dịch chéo thành viên HTX có chia sẻ lợi ích (phản biện #2)

## 1. GOAL & CONTEXT

- **Vấn đề phản biện:** "ledger đúng nhưng sai bản chất chứng từ → phạt thuế hồi tố". `WalletTransaction` ghi dòng tiền đúng nhưng không trả lời: **giao dịch này → ai phải xuất hóa đơn/chứng từ gì cho ai?**
- **Mục tiêu:** lớp mapping xác định nghĩa vụ chứng từ cho mọi flow tiền on-platform + checklist chứng từ cho kế toán/operator.
- **Đã verify code:**
  - E-invoice đã có adapter pattern đúng: `IEInvoiceProvider` + registry/factory/fallback + webhook (`3_CoreHub/Services/Providers/EInvoice/`), providers: MISA meInvoice + Viettel S-Invoice — **mở rộng provider = thêm adapter**.
  - `Order` gắn `eInvoiceInfo`, `OrderSourceType` (pos/booking/checkout).
  - Chưa có bất kỳ bảng/service nào map "transaction type → obligation".

## 2. WORKFLOW ROUTING

- **Workflow:** `newfeaturebuild.md` (ANALYZE → IMPLEMENT)
- **Skills:** `domain-integrity-validation` + `pattern-based-fixing`

## 3. SCOPE

### 3.1 Obligation matrix (domain rule — cần luật sư validate)

| Flow | Ai bán | Ai mua | Chứng từ bắt buộc | Đã có? |
|---|---|---|---|---|
| Order checkout/POS | Shop/HKD | Khách | HĐGTGT (nếu HKD bắt buộc HĐ từ MTT — NĐ 123/TT 78) hoặc chỉ nộp thuế khoán | Partial (HKD invoice flow) |
| Commission → CTV ví | HTX/Vạn An | CTV cá nhân | Chứng từ chi + khấu trừ TNCN (A1) | ❌ |
| Fee SaaS HTX→Vạn An | Vạn An | HTX | HĐGTGT Vạn An xuất cho HTX | ❌ (kiểm tra flow invoice của chính Vạn An) |
| Phân phối patronage | HTX | Thành viên | Theo Điều 86 + nghị quyết ĐH | ❌ (sau spec A4) |
| Referral bonus nền tảng | Vạn An | CTV | Chứng từ chi + TNCN | ❌ |

- [ ] `InvoiceObligationMatrix` bảng/cấu hình: `(FlowType, SellerType, BuyerType) → RequiredDocumentType` — **config/versioned theo ngày hiệu lực** (regulation-versioned, pattern `BaseHKDBookTemplate`).

### 3.2 Service
- [ ] `IInvoiceObligationService.EvaluateAsync(transaction)` → `ObligationResult { RequiredDocs[], Issuer, Recipient, Deadline, Status }`.
- [ ] Compliance view: giao dịch đã qua mà thiếu chứng từ → **missing-doc checklist** theo tenant/kỳ.
- [ ] Không tự động xuất HĐ — v1 chỉ **xác định nghĩa vụ + checklist** (xuất HĐ thật qua adapter hiện có là task khác).

### 3.3 UI
- [ ] `/admin/compliance/invoice-obligations`: checklist chứng từ còn thiếu theo kỳ + export.

### 3.4 Tests
- [ ] Ma trận: mỗi flow → đúng doc type · toggle theo tenant type (HKD khoán vs kê khai — 2 chế độ thuế khác nghĩa vụ!) · versioning hiệu lực.

## 4. OPEN DECISIONS

| # | Câu hỏi |
|---|---|
| Q1 | HKD thuế khoán (Group1<500tr, Group2≥500tr theo TT 71) — ngưỡng "phải xuất HĐ từng giao dịch" vs "chỉ kê khai"? → Luật sư chốt |
| Q2 | Có bắt obligation enforcement (block settlement khi thiếu doc) không? → Đề xuất v1: cảnh báo, không block |

## 5. CONSTRAINTS

- Phải xử lý 2 chế độ thuế HKD riêng biệt — Domain đã phân Group1/Group2 (`HkdTaxGroup`).
- Versioned rules (EffectiveDate) — không hardcode ngưỡng.
- Multi-tenancy · append-only ledger không sửa.

## 6. DoD

- [ ] Mọi WalletTransaction/Order flow → obligation được xác định
- [ ] Checklist missing-doc per kỳ + export
- [ ] Ma trận được luật sư/kế toán trưởng sign-off (file review log)

## 7. IMPLEMENTATION LOG — 2026-12-08 (DONE, commit trên main)

**Đã ship (TDD: 16 Core.Tests + 2 bUnit — tất cả green):**

- **Domain** `1_Shared/Domain/Aggregates/ComplianceAggregate/InvoiceObligationMatrix.cs`:
  - Enums: `ObligationFlow` (OrderSale/CommissionPayout/SaasFeeBilling/PatronageDistribution/ReferralBonus/WithdrawalPayout), `PartyKind` (Any/HouseholdBusiness/Enterprise/Cooperative/Individual/Platform), `RequiredDocKind` (None/VatInvoice/WithholdingCertificate/PaymentVoucher/Resolution), `ObligationStatus` (NotRequired/Missing/Present/Unknown).
  - `InvoiceObligationMatrix.Resolve(flow, seller, buyer, hkdGroup?, at)` — static pure, **versioned theo EffectiveFrom** (pattern BaseHKDBookTemplate): rule cụ thể nhất (seller/buyer/group match) → mới nhất ≤ at. Rules v1-nd123/v1-tt40/v1-tt111/v1-htx86/v1-wallet. HKD group null → `NeedsHkdGroup` (không đoán → status Unknown trên checklist).
- **Service** `3_CoreHub/Services/Compliance/InvoiceObligationService.cs` — `EvaluateAsync` + `GetChecklistAsync` gom 3 nguồn: ① Orders→HĐGTGT (status từ `ElectronicInvoices` TaxApproved); ② WithdrawalRequests Paid→phiếu chi (v1 luôn Missing — chưa link) + chứng từ TNCN (Present nếu có `TncnWithholding` từ A1); ③ Distribution runs Paid→NQ ĐHĐT + phiếu chi (từ `PayoutJournalEntryId` CE-3.2) + chứng từ TNCN per detail. Tất cả query `IgnoreQueryFilters` + filter tenant explicit (admin cross-tenant).
- **API** `2_Gateway/Controllers/ComplianceAdminController.cs` — `GET /api/admin/compliance/invoice-obligations` (checklist + summary counts) + `/evaluate` (ad-hoc). SystemAdmin JWT.
- **UI** `/admin/compliance/invoice-obligations` — tenant picker + kỳ + summary chips (missing/present/unknown/notRequired) + grid với status badges + legalRef. Nav "Nghĩa vụ chứng từ (A2)".

**Decisions chốt:** Q2 = warn-not-block v1 (checklist chỉ báo, không chặn). Q1 = group-aware rule (HKD Group1 ≤1B → None, Group2+ → HĐGTGT, chưa phân nhóm → Unknown); ngưỡng khoán chi tiết chờ luật sư. `HKDRevenueClassification` không persisted → group resolve on-demand qua `IHKDRevenueClassificationService`.

**Chưa làm (để lại):** export Excel checklist (kế toán); referral-bonus data source chưa có nguồn thật; matrix sign-off luật sư (DoD item mở).
