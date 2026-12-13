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
| **D1.1** | Close-out: tests còn thiếu + annex guard + generic route + push/PR/RV | 🔄 IN PROGRESS | Không cần quyết định mới |
| **AUDIT** | Contract audit → viết card D2/D3 chính xác (Verified Facts) | ⬜ TODO | REVIEW_ONLY |
| **D2** | `Tenant.LegalForm` field + backfill + set paths → auto-scope đúng | ⬜ TODO | Gate 5 (domain change) |
| **D3** | Legal-review workflow + param nguồn phức tạp (member tables, UBO) | ⬜ TODO | Policy decision watermark |

## 2. D1.1 — CLOSE-OUT CHECKLIST (thực thi ngay, cùng branch)

- [ ] T1 — test `DocumentTemplateSeed.EnsureSeededAsync` + `BizRegTemplateCatalog.EnsureSeededAsync` backfill `SetScope` cho row cũ (seed row sai scope → EnsureSeeded sửa đúng)
- [ ] T5 — unit test `DocumentParamContextService.BuildAsync`: tenant có Settings → đủ keys `tenant.*` + semantic; tenant không HtxProfile → không có key `htx.*`/`distConfig.*`/`resolution.*`; tenant HTX đầy đủ → có đủ
- [ ] T10 — DTO round-trip: `DocumentTemplateApiDto` deserialize `"scope":"Cooperative"` và `32` đều ra `LegalFormScope.Cooperative`
- [ ] G1 — `DocumentTemplateService.RenderAsync` reject khi `template.ParentCode != null` (annex không render độc lập) + test
- [ ] G5 — route generic: `GET /api/admin/document-templates` + `param-context` alias (delegate cùng handler, giữ `/api/admin/htx/*` không break); page thêm `@page "/admin/documents"` alias
- [ ] Build 0 errors + targeted tests PASS
- [ ] Push branch → PR → CI gate xanh → merge main → deploy CD → **RV 5-layer** (`/admin/htx/documents` + `/admin/documents`, filter loại hình, render end-to-end 1 mẫu HTX + 1 mẫu BR)

## 3. AUDIT — CONTRACT AUDIT (REVIEW_ONLY, trước khi viết card D2/D3)

| # | Audit | Câu hỏi cần evidence |
|---|---|---|
| A1 | `ds_thanh_vien_table` / `ds_codong_table` / `thanh_vien_ho_table` | Nguồn data: `Members`, `CaseMembers`, hay không có? Đủ cột (tên/CCCD/vốn góp/địa chỉ)? Format bảng markdown thế nào? |
| A2 | `dai_dien_phap_luat` / `chu_ho` / `nguoi_uy_quyen` | `Tenant.OwnerCustomerId` có populate trên prod? Bao nhiêu % tenant có owner? |
| A3 | `khai_bao_cshl`, `noi_dung_thay_doi`, `chuong_trinh_hd`, `so_thanh_vien` | Có nguồn data hay bắt buộc user input? Nếu input → đánh dấu `required` nhập tay là đúng thiết kế |
| A4 | D2 `Tenant.LegalForm` | `BusinessRegistrationCase.LegalForm`↔`LinkedTenantId` coverage? OCR `LegalForm` capture gì, lưu đâu? Field mới nên nullable enum reuse BRCase hay string? |
| A5 | D3 watermark | `IsPendingLegalReview` check ở đâu? Print view nào render? `ReviewStatus` entity mới hay field trên `DocumentTemplate`? Ai (role) được xem mẫu chưa duyệt? |

Deliverable: ghi kết quả vào card D2 + D3, mỗi card có bảng "Verified Facts" như D1 §0.

## 4. D2 — TENANT.LEGALFORM (draft scope — chốt sau audit)

- `Tenant.LegalForm` nullable, reuse enum `BusinessRegistrationCase.LegalForm` (6 giá trị)
- Migration additive + backfill từ issued BR case mới nhất (`LinkedTenantId`)
- Set paths: post-issuance hook, admin edit tenant, OCR onboarding persist
- Page/param-context dùng `Tenant.LegalForm` thay best-effort `Type`/`BusinessType` → auto-scope chính xác + auto-derive loại hình khi chọn tenant
- G3 (owner data) fold vào nếu A2 chứng minh owner coverage đủ tốt

## 5. D3 — CONTENT & POLICY (draft scope — chốt sau audit + quyết định watermark)

- Legal-review workflow: `ReviewStatus` trên `DocumentTemplate` (Draft→PendingLegalReview→Approved) thay cờ trong catalog; role nào xem/duyệt bản chưa review
- Watermark "CHƯA REVIEW PHÁP CHẾ": giữ/gỡ/khác biệt theo role — QUYẾT ĐỊNH của anh
- Param nguồn phức tạp (A1/A3): member tables, UBO declaration, biên bản content — source resolvers mới trong `DocumentParamContextService` nếu có data
- Coverage mẫu: bổ sung biểu mẫu còn thiếu theo TT 68/2025 + NĐ 168/2025 nếu audit thấy thiếu

## 6. DONE ĐỊNH NGHĨA CHO TOÀN INITIATIVE

- `/admin/documents` (hoặc route cũ) trên prod: tenant mọi loại hình → auto-scope đúng → params auto-fill tối đa dữ liệu có sẵn → render + docx OK
- Annex không bao giờ render độc lập (server guard)
- Mọi template có scope đúng + review status rõ ràng
- CI xanh, RV pass, không còn item "remaining" trong card D1
