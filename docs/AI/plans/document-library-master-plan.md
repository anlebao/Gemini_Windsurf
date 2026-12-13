# MASTER PLAN — DOCUMENT LIBRARY (Kho văn bản mẫu đa loại hình)

> Created: 2026-12-12 · Status: IN PROGRESS
> Worktree: `C:\VibeCoding\Gemini_Windsurf-doclib` · Branch: `feature/doclib-d1-legal-form-scope`
> Task card chính: `docs/AI/tasks/document_library/task_doclib_d1_legal_form_scope.md`
> Nguồn: review `/admin/htx/documents` 2026-12-12 → generalize thành kho văn bản cho HKD/TNHH/CTCP/DNTN/HTX.

---

## 0. BỐI CẢNH

- `DocumentTemplates` (PG) đã chứa ~28 mẫu (5 HTX seed + 23 BizReg seed) nhưng thiếu trục phân loại loại hình → page dump tất cả.
- D1 (đã implement, 2 commits `732b13a6` + `67fd5dfa`): `LegalFormScope` flags + filter + ẩn annex + param auto-fill (`source` → label fallback) + `param-context` endpoint + UI "Kho văn bản mẫu".
- **Bài học quy trình**: card B3 giả định "thêm `source` vào 23 schema" nhưng catalog dùng convention label-as-key → miss phát hiện muộn. → Mọi card tiếp theo phải có phase audit contract trước khi viết scope.

## 1. PHASES

| Phase | Nội dung | Trạng thái | Gate/Quyết định cần |
|---|---|---|---|
| **D1** | LegalFormScope + filter + annex ẩn + auto-fill + UI | ✅ IMPLEMENTED (build 0 errors, 15/15 + 3/3 tests) | Gate 5 đã duyệt |
| **D1.1** | Close-out: tests còn thiếu + annex guard + generic route + push/PR/RV | ✅ DONE (commit `523aa27b`, PR #202; còn RV production sau deploy) | Không cần quyết định mới |
| **AUDIT** | Contract audit → viết card D2/D3 chính xác (Verified Facts) | ✅ DONE 2026-12-12 — cards `task_doclib_d2_tenant_legal_form.md` + `task_doclib_d3_review_policy_params.md` | REVIEW_ONLY |
| **D2** | `Tenant.LegalForm` field + backfill + set paths → auto-scope đúng | ⬜ TODO | Gate 5 (domain change) |
| **D3** | Legal-review workflow + param nguồn phức tạp (member tables, UBO) | ⬜ TODO | Policy decision watermark |

## 2. D1.1 — CLOSE-OUT CHECKLIST (thực thi ngay, cùng branch)

- [x] T1 — test `DocumentTemplateSeed.EnsureSeededAsync` + `BizRegTemplateCatalog.EnsureSeededAsync` backfill `SetScope` cho row cũ (seed row sai scope → EnsureSeeded sửa đúng)
- [x] T5 — unit test `DocumentParamContextService.BuildAsync`: tenant có Settings → đủ keys `tenant.*` + semantic; tenant không HtxProfile → không có key `htx.*`/`distConfig.*`/`resolution.*`; tenant HTX đầy đủ → có đủ
- [x] T10 — DTO round-trip: `DocumentTemplateApiDto` deserialize `"scope":"Cooperative"` và `32` đều ra `LegalFormScope.Cooperative`
- [x] G1 — `DocumentTemplateService.RenderAsync` reject khi `template.ParentCode != null` (annex không render độc lập) + test
- [x] G5 — route generic: `GET /api/admin/document-templates` + `param-context` alias (delegate cùng handler, giữ `/api/admin/htx/*` không break); page thêm `@page "/admin/documents"` alias
- [x] Build 0 errors + targeted tests PASS (70/70 Core Documents + 7/7 ShopERP)
- [x] Push branch → PR #202 (CI gate đang chạy)
- [ ] CI xanh → merge main → deploy CD → **RV 5-layer** (`/admin/documents`, filter loại hình, render end-to-end 1 mẫu HTX + 1 mẫu BR)

## 3. AUDIT — CONTRACT AUDIT (REVIEW_ONLY, trước khi viết card D2/D3)

| # | Audit | Câu hỏi cần evidence |
|---|---|---|
| A1 | `ds_thanh_vien_table` / `ds_codong_table` / `thanh_vien_ho_table` | Nguồn data: `Members`, `CaseMembers`, hay không có? Đủ cột (tên/CCCD/vốn góp/địa chỉ)? Format bảng markdown thế nào? |
| A2 | `dai_dien_phap_luat` / `chu_ho` / `nguoi_uy_quyen` | `Tenant.OwnerCustomerId` có populate trên prod? Bao nhiêu % tenant có owner? |
| A3 | `khai_bao_cshl`, `noi_dung_thay_doi`, `chuong_trinh_hd`, `so_thanh_vien` | Có nguồn data hay bắt buộc user input? Nếu input → đánh dấu `required` nhập tay là đúng thiết kế |
| A4 | D2 `Tenant.LegalForm` | `BusinessRegistrationCase.LegalForm`↔`LinkedTenantId` coverage? OCR `LegalForm` capture gì, lưu đâu? Field mới nên nullable enum reuse BRCase hay string? |
| A5 | D3 watermark | `IsPendingLegalReview` check ở đâu? Print view nào render? `ReviewStatus` entity mới hay field trên `DocumentTemplate`? Ai (role) được xem mẫu chưa duyệt? |

Deliverable: ✅ cards `task_doclib_d2_tenant_legal_form.md` + `task_doclib_d3_review_policy_params.md` — mỗi card có bảng "Verified Facts" như D1 §0.

**Audit findings (evidence trong cards):**
- A1: `ds_*_table` → nguồn CÓ: `CaseMember` (đủ cột tên/CCCD/địa chỉ/vốn/tỷ lệ/ĐĐPL/CSHL) cho BR, `Member`+`Customers` cho HTX
- A2: `OwnerCustomerId` có writers thật (`CollaboratorTenantProvisioningService`, `Tenant.cs:318`) nhưng tenant admin-provisioned có thể null → best-effort, không đủ tin cậy làm nguồn duy nhất
- A3: `khai_bao_cshl` → `CaseMember.IsBeneficialOwner`; `so_thanh_vien` → count; `nguoi_uy_quyen`/`noi_dung_thay_doi`/`chuong_trinh_hd` → nhập tay (đúng thiết kế)
- A4: OCR `GpdkInfo.LegalForm` capture được nhưng **DROP** không persist (`MerchantSignupService` chỉ ghi Mst/Owner); `TenantSettings.LegalForm` dead field 0 writers; `BusinessRegistrationCase.LegalForm` + `LinkedTenantId` là nguồn chuẩn → D2 = `Tenant.LegalForm` nullable + 4 populate paths
- A5: `IsPendingLegalReview` là static HashSet (code-set, không DB) + `Draft` const bake vào `BodyMarkdown`; HTX path không review flag → D3 = `DocumentTemplate.ReviewStatus` + approve qua UI + uniform Draft-block lúc render

## 4. D2 — TENANT.LEGALFORM → card `task_doclib_d2_tenant_legal_form.md`

- `Tenant.LegalForm` nullable, reuse enum `BusinessRegistrationCase.LegalForm` (đề xuất extract top-level)
- 4 populate paths: BR issuance (`case.Form`→tenant khi LinkTenant), signup OCR map string→enum, HTX provisioning→Cooperative, admin edit
- Backfill conservative: chỉ HTX-profile→Cooperative + BusinessType=HKD→HouseholdBusiness, còn lại NULL
- Page ưu tiên `tenant.LegalForm`, fallback derive + badge "chưa xác định loại hình"

## 5. D3 — REVIEW POLICY + PARAMS BẢNG → card `task_doclib_d3_review_policy_params.md`

- P1: `DocumentTemplate.ReviewStatus` (Draft/PendingReview/Approved) thay static set; render PendingReview → prepend Draft block; approve qua UI (sysadmin); migration `DEFAULT 1`
- P2: `source: "*.table"` convention → `caseMembers.table`/`members.table`/`khai_bao_cshl`(UBO filter)/`so_thanh_vien` auto-fill; `nguoi_uy_quyen`/`noi_dung_thay_doi`/`chuong_trinh_hd` giữ input tay

## 6. DONE ĐỊNH NGHĨA CHO TOÀN INITIATIVE

- `/admin/documents` (hoặc route cũ) trên prod: tenant mọi loại hình → auto-scope đúng → params auto-fill tối đa dữ liệu có sẵn → render + docx OK
- Annex không bao giờ render độc lập (server guard)
- Mọi template có scope đúng + review status rõ ràng
- CI xanh, RV pass, không còn item "remaining" trong card D1
