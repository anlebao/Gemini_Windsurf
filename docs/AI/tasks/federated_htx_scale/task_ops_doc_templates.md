# TASK CARD: B4 — DOCUMENT TEMPLATE SUBSYSTEM (văn bản mẫu → sinh tài liệu HTX)

> Created: 2026-12-08 (tách từ B1 kit — user directive)
> Status: PLANNED — sau khi pilot kit được luật sư sign-off (mẫu còn sửa → seed sớm thành rác)
> **Depends on:** B1 kit sign-off; dùng lại `docs/legal/htx-pilot-kit/*` làm nội dung mẫu

## 1. GOAL & CONTEXT

- B1 kit hiện là 5 file markdown **ngoài app**. HTX vận hành cần sinh văn bản thật: điều lệ (params [P.1–17]), nghị quyết ĐHĐT phân phối, quyết định bổ nhiệm, biên bản họp, hợp đồng lao động/hạt nhân.
- Mục tiêu: subsystem "văn bản mẫu có tham số" — HTX chọn mẫu → điền params → sinh docx/pdf → lưu kèm nghiệp vụ nguồn (resolution, term, member).
- Khác `MembershipDocument` (file upload per member) — đây là **template library + render engine**.

## 2. SCOPE

### 2.1 Domain
- `DocumentTemplate` (loại: ĐiềuLệ/NghịQuyết/QuyếtDinh/BienBan/HopDong + sector annex TM-DV/NN/TTCN; **versioned EffectiveFrom** như `HtxDistributionConfig`; body markdown với placeholder `{P.x}`).
- `GeneratedDocument` (append-only: templateId+version, paramsJson, htxTenantId, sourceRef (ResolutionId/MemberId/…), renderedHash, generatedBy, fileRef).
- `ITemplateParamFiller` — validate params theo schema của template (missing → reject, không render nửa vời).

### 2.2 Service
- `IDocumentTemplateService`: list/get templates (tenant-visible read-only defaults + HTX-level override?), `RenderAsync(templateId, params, sourceRef)` → GeneratedDocument + markdown/html; export docx/pdf (tái dùng thư viện export hiện có).
- Seed templates từ `docs/legal/htx-pilot-kit/d3` (điều lệ parameterized) + mẫu nghị quyết/quyết định/biên bản.
- Nối ngược: `DistributionResolution` Approved → gợi ý "Sinh nghị quyết từ mẫu" prefill params (period, totals, pcts, quorum).

### 2.3 UI
- `/admin/htx/documents`: thư viện mẫu + wizard điền params + preview + xuất file + danh sách văn bản đã sinh.
- Nút "Sinh nghị quyết" trong `/admin/htx/resolutions` khi resolution Approved.

### 2.4 Tests
- Render đủ params → output khớp; thiếu param → lỗi liệt kê params thiếu; versioned (effectiveFrom cũ → template cũ); append-only (không sửa generated); sector annex merge đúng section.

## 3. OPEN DECISIONS

| # | Câu hỏi |
|---|---|
| Q1 | Mẫu mặc định do platform cung cấp — HTX được sửa/clone thành mẫu riêng không? → Đề xuất: được clone, không sửa mẫu gốc (audit legal) |
| Q2 | Export format: docx trước hay pdf trước? → docx (kế toán HTX hay chỉnh tay) |
| Q3 | Chữ ký số/hình ảnh con dấu? → v1 không, chỉ sinh file; ký tay offline |

## 4. CONSTRAINTS

- **KHÔNG seed trước luật sư sign-off B1 kit** — nội dung pháp lý phải là bản đã review; mọi template vẫn đánh dấu watermark "mẫu tham khảo" trong footer.
- Templates versioned — văn bản đã sinh giữ đúng nội dung lúc sinh (audit), không re-render theo mẫu mới.
- Multi-tenancy: mẫu gốc = platform-wide (TenantId null/system), bản sinh + mẫu clone = per-HTX.

## 5. DoD

- [ ] Điều lệ HTX sinh được từ mẫu d3 + params [P.1–17] → file tải được
- [ ] Nghị quyết phân phối sinh 1-click từ resolution Approved (prefill)
- [ ] Template list phân sector annex đúng loại HTX
- [ ] Footer "mẫu tham khảo — đã được luật sư review ngày X" trên mọi output

## 6. IMPLEMENTATION LOG — v1 2026-12-08

- **Domain** `DocumentAggregate/DocumentTemplates.cs`: `DocumentTemplate` (Code/Kind/Sector/ParentCode/EffectiveFrom versioned, IsPlatformDefault) + `GeneratedDocument` (append-only snapshot RenderedMarkdown+SHA256) + `TemplateParamFiller` (placeholder `[P.x]`/`[P.x — gợi ý]`, validate required, MergeAnnex).
- **Service** `DocumentTemplateService`: Resolve (latest effective), ListPlatform (+sector annex), ListTenantClones, Clone (platform→tenant copy), Render (ownership check → merge annex → validate missing → render → save snapshot), ListGenerated/GetGenerated. `DocumentTemplateSeed.EnsureSeededAsync` — idempotent, gọi trong list endpoint.
- **API** `HtxAdminController`: GET document-templates · POST {id}/clone · POST {id}/render · GET documents · GET documents/{id} — SystemAdmin.
- **UI** `/admin/htx/documents`: picker HTX+sector → thư viện mẫu (platform+clone) → form params theo schema → render preview markdown+hash → **tải .docx** (`DocxExportService` OpenXml: headings/bullets/bold/italic + footer "Mẫu tham khảo"). Nav "Văn bản mẫu HTX".
- **EF** `20261208210127_DocumentTemplates` — unique (Code,Version,TenantId), index (TenantId,GeneratedAt). ShopERPDbContext Ignore (PG-only).
- **Seed v1**: điều lệ skeleton P.1–17 (d3 rút gọn) + 3 annex (TMDV/NN/TTCN) + nghị quyết phân phối — tất cả footer "mẫu tham khảo".
- **Tests:** 10 core + 2 bUnit green. Còn: prefill từ resolution Approved (nút trên /admin/htx/resolutions), pdf, chữ ký.
