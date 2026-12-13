# TASK CARD — DOCLIB-D2: `Tenant.LegalForm` — auto-scope kho văn bản theo loại hình thật

> **Status:** DRAFT — chờ review (Phase AUDIT output, master plan `docs/AI/plans/document-library-master-plan.md`)
> **Phụ thuộc:** DOCLIB-D1 (PR #202)
> **Gate:** 5 — Domain change (`Tenant` + `TenantSettings`), cần duyệt trước implement

---

## 0. VERIFIED FACTS (audit 2026-12-12, code evidence)

| Fact | Evidence |
|---|---|
| Enum loại hình chuẩn đã tồn tại | `BusinessRegistrationCase.LegalForm` (nested enum): `TnhhOneMember=1, TnhhMultiMember=2, JointStock=3, PrivateEnterprise=4, HouseholdBusiness=5, Cooperative=6` — `1_Shared/Domain/Aggregates/BusinessRegistrationAggregate/BusinessRegistrationCase.cs:29-37` |
| `LegalFormScope` flags D1 align theo bit-position | `TnhhOneMember=1, TnhhMultiMember=2, JointStock=4, PrivateEnterprise=8, HouseholdBusiness=16, Cooperative=32` — map trực tiếp `(int)LegalForm` → `1 << (int-1)` |
| `TenantSettings.LegalForm` tồn tại nhưng **dead field** | `string?`, cột `Settings_LegalForm`; **0 writers** trong codebase — chỉ `FinancialStatementNotesService` đọc → luôn "Chưa thiết lập" |
| OCR onboarding capture `legalForm` rồi **DROP** | `GpdkInfoInput.LegalForm` (KhachLink `MerchantSignupHttpService.cs:189`) → `MerchantSignupRequest.GpdkInfo` → `MerchantSignupService.cs` chỉ persist `Mst`→TaxCode, `Owner`→ContactName (line 307-378). `LegalForm` không ghi xuống đâu |
| `Tenant.BusinessType` quá thô | chỉ `Company`/`HouseholdBusiness` — không phân TNHH1/TNHH2/JSC/DNTN |
| BR case link tenant qua `LinkedTenantId` | `BusinessRegistrationCase.LinkedTenantId` (nullable), set bởi `LinkTenant` line 210; `case.Form` giữ enum chuẩn |
| HTX tenant nhận diện qua `HtxProfile` | `HtxProfiles` DbSet — tenant có profile = Cooperative |
| D1 page đang derive scope best-effort | `HtxDocuments.razor`: `Tenant.Type==Cooperative` → Cooperative; `BusinessType==HouseholdBusiness` → HKD; else `All` |
| `OwnerCustomerId` có writers thật | `CollaboratorTenantProvisioningService` (collaborator signup) + `Tenant.cs:318`; admin-provisioned tenant có thể null |

## 1. OBJECTIVE

`Tenant` biết loại hình pháp lý của mình → kho văn bản tự filter đúng scope khi chọn tenant (thay best-effort), param-context và các feature tương lai (BR amendment, báo cáo) dùng chung 1 source of truth.

## 2. DESIGN DECISION (đề xuất — cần duyệt)

**Option A (đề xuất): `Tenant.LegalForm` nullable, reuse enum `BusinessRegistrationCase.LegalForm`**
- Enum đã chuẩn + align `LegalFormScope` — không tạo enum thứ 3
- Nested enum → có thể extract ra `VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.LegalForm` top-level để `TenantAggregate` reference không lệ thuộc vào case class (breaking nhỏ: `BusinessRegistrationCase.LegalForm` → alias `using`)
- `TenantSettings.LegalForm` (dead string) giữ nguyên cho báo cáo hiển thị — hoặc drop sau (follow-up)

**Option B (rejected):** extend `Tenant.BusinessType` — phá nhiều consumer đang check `Company`/`HouseholdBusiness`, và BusinessType là phân loại kế toán HKD không phải loại hình pháp lý.

**Option C (rejected):** derive on-read từ issued BR case — không coverage cho tenant không qua BR flow (HTX onboard trực tiếp, admin-provisioned).

## 3. SCOPE

### A. Domain + EF (Gate 5)
- `Tenant.LegalForm` (`LegalForm?`, private set) + `SetLegalForm(LegalForm form)` domain method
- `TenantConfiguration`: `HasConversion<int?>()`, nullable column
- Migration additive `Tenant_LegalForm`

### B. Populate paths (theo thứ tự ưu tiên)
| Nguồn | Cơ chế | Coverage |
|---|---|---|
| BR post-issuance | Khi case `Issued` + `LinkedTenantId != null` → `tenant.SetLegalForm(case.Form)` | Tenant qua luồng ĐKDN |
| Merchant signup OCR | Map `GpdkInfo.LegalForm` string ("TNHH"/"TNHH MTV"/"Cổ phần"/"HKD"/"DNTN"/"HTX") → enum trong `MerchantSignupService` | Self-serve signup |
| HTX profile | `EnsureHtxProfile`/provisioning HTX → `SetLegalForm(Cooperative)` | HTX |
| Admin edit | TenantSettings page cho sysadmin sửa `LegalForm` (dropdown) | Backfill/manual |
| Backfill migration SQL | `HtxProfile` tồn tại → `Cooperative`; `BusinessType=HouseholdBusiness` → `HouseholdBusiness`; còn lại NULL | Rows cũ |

### C. Consumers
- `param-context` endpoint thêm key `legalForm` (debug/display)
- `HtxDocuments.razor`: chọn tenant → ưu tiên `tenant.LegalForm` (exact) → fallback derive như hiện nay
- `DocumentTemplateApiDto` không đổi

### D. OUT OF SCOPE
- Sửa `TenantSettings.LegalForm` writers (báo cáo dùng — card riêng nếu cần)
- Tự động tạo BR case cho tenant thiếu legal form
- Watermark/review policy → D3

## 4. TESTS (bắt buộc)

| # | Test |
|---|---|
| T1 | `Tenant.SetLegalForm` set + overwrite |
| T2 | Migration up: column nullable int |
| T3 | `MerchantSignupService` map "Cổ phần"→JointStock, "TNHH MTV"→TnhhOneMember, "HKD"→HouseholdBusiness, unknown→null (không throw) |
| T4 | BR issuance → `LinkedTenant.LegalForm == case.Form` |
| T5 | bUnit: tenant có `LegalForm=TnhhMultiMember` → picker auto = TNHH 2TV+, JSC templates ẩn |
| T6 | Backfill: HTX-profile tenant → Cooperative |

## 5. OPEN DECISIONS

- **D-1:** Extract enum ra top-level hay `Tenant` reference `BusinessRegistrationCase.LegalForm` trực tiếp? (đề xuất extract — aggregate không nên phụ thuộc case class)
- **D-2:** Backfill SQL aggressive (default `Company`→`TnhhMultiMember`?) hay conservative (chỉ HTX + HKD, còn lại NULL để admin set)? → đề xuất **conservative**
- **D-3:** `TenantSettings.LegalForm` (dead string) — sync 2 chiều với `Tenant.LegalForm` khi admin edit, hay drop column riêng?

## 6. ACCEPTANCE

- [ ] `Tenant.LegalForm` populate qua ≥2 path (BR issuance + signup OCR)
- [ ] Page `/admin/documents` auto-filter exact scope cho tenant có LegalForm
- [ ] Tenant chưa có LegalForm → fallback derive + badge "chưa xác định loại hình" (khuyến khích admin set)
- [ ] Migration additive, backfill conservative, rollback = drop column
