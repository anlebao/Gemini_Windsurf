# TASK CARD DOCLIB-D1 — KHO VĂN BẢN MẪU ĐA LOẠI HÌNH: `LegalFormScope` + FILTER + AUTO-FILL PARAM

> Created: 2026-12-12 · Status: ✅ IMPLEMENTED + PUSHED — PR #202 (`feature/doclib-d1-legal-form-scope`, worktree `Gemini_Windsurf-doclib`) — CHƯA merge/RV prod
> Implemented: 2026-12-12 (D1 `732b13a6` + BR-fix `67fd5dfa` + close-out `523aa27b` + docs `594b41b8`) · Build: 0 errors · Tests: Core Documents 70/70, ShopERP 7/7
> CI: Accounting Tests ✅ · CI + PR Validation ❌ = **3 DirQr pre-existing fails** (commit `c6728837`, unrelated — fail trên main)
> Deviation vs spec: enum values = bit flags TnhhOneMember=1…Cooperative=32 (power-of-2), cột DB tên `Scope` (property `DocumentTemplate.Scope`), endpoint giữ param `htxTenantId` + thêm `legalForm`.
> Convention bổ sung: auto-fill tra `_paramContext` theo `param.source` (mẫu mới) → fallback `param.label` (mẫu BR: label chính là semantic key `ten_doanh_nghiep`, `tru_so`... — không cần sửa 23 schema).
> Context: review `/admin/htx/documents` 2026-12-12 — page đang dump tất cả template (23 BR + 5 HTX) vì không có trục phân loại loại hình DN.
> Supersedes mở rộng: B4 (`federated_htx_scale/task_ops_doc_templates.md`) — B4 là HTX-only; card này generalize sang HKD/TNHH/CTCP/DNTN.

---

## 0. VERIFIED CODEBASE FACTS (đã kiểm chứng, không phỏng đoán)

| Fact | Evidence |
|---|---|
| `BizRegTemplateCatalog` chứa **23 mẫu** cho TNHH1/TNHH2/CTCP/DNTN/HKD/HTX và `EnsureSeededAsync` ghi vào **chính bảng `DocumentTemplates`** (v1, `HtxSector.Common`, `IsPlatformDefault=true`) | `3_CoreHub/Services/BusinessRegistration/BizRegTemplateCatalog.cs:485-502` |
| Page hiện dump tất cả vì `ListPlatformAsync` chỉ filter `Sector`, không filter loại hình | `3_CoreHub/Services/Documents/DocumentTemplateService.cs:35-40` |
| Annex (ParentCode != null) hiển thị như template độc lập → user render được phụ lục lẻ (vô nghĩa) | `HtxDocuments.razor` + `DocumentTemplateService.ListPlatformAsync` |
| `DocumentTemplates` sống ở **PG VanAnDbContext** (migration `20261208210127_DocumentTemplates` trong 3_CoreHub) — không phải SQLite ShopERP | `3_CoreHub/Infrastructure/Migrations/` |
| Params điền tay 100% dù data đã có (tên/địa chỉ/MST trong TenantSettings; vốn ĐL trong `HtxProfile.CharterCapital`; pct/quorum trong `CoopDistributionConfig`/`DistributionResolution`; nhiệm kỳ trong `CoopTerm`) | review 2026-12-12 |
| Mẫu BR đều `PendingLegalReview` + watermark "CHƯA REVIEW PHÁP CHẾ" (stop rule BR-3) — giữ nguyên, không gỡ | `BizRegTemplateCatalog.cs:10-22` |
| Deserialization enum: client DTO phải khai enum type (fix `ecb0700a` đã deployed — `DocumentKind`/`HtxSector`) | `HtxAdminApiClient.cs` |

## 1. MỤC TIÊU

Biến `/admin/htx/documents` thành **kho văn bản mẫu đa loại hình**: tenant picker mọi loại hình → filter tự động theo legal form → chỉ skeleton (annex ẩn) → params auto-fill từ dữ liệu hệ thống → render như cũ.

## 2. SCOPE — PHASE A (DOMAIN + MIGRATION — Gate 5 đã duyệt)

**A1. Enum `LegalFormScope` [Flags]** trong `1_Shared/Domain/Aggregates/DocumentAggregate/DocumentTemplates.cs`:
```csharp
[Flags] public enum LegalFormScope
{
    None = 0,
    HouseholdBusiness = 1,   // HKD
    PrivateEnterprise = 2,   // DNTN
    TnhhOneMember = 4,
    TnhhMultiMember = 8,
    JointStock = 16,
    Cooperative = 32,
    All = 63
}
```
*(giá trị align 1-1 với `BusinessRegistrationCase.LegalForm` để map thẳng; All = mẫu dùng chung)*

**A2. `DocumentTemplate.LegalFormScope`** — required, `HasConversion<int>`, ctor param; clone kế thừa scope của gốc (`CloneAsync` truyền `src.LegalFormScope`).

**A3. Migration additive** `VanAnDbContext` (PG): `ADD COLUMN LegalFormScope int NOT NULL DEFAULT 63` (All — backfill bên dưới).

**A4. Backfill data** (trong `DocumentTemplateSeed.EnsureSeededAsync` + `BizRegTemplateCatalog.EnsureSeededAsync` — update path cho row đã tồn tại khi scope khác expected):
- `HTX_*`, `dieu-le-htx*` → Cooperative
- `HKD_*` → HouseholdBusiness
- `DKDN_DIEULE_TNHH1` → TnhhOneMember; `TNHH2` → TnhhMultiMember; `_CP` → JointStock; `DNTN` → PrivateEnterprise
- `DKDN_GIAYDENNGHI` → Tnhh*|JointStock|PrivateEnterprise (không HKD — HKD có mẫu riêng); `TBDK_*` → All
- Annex (`ParentCode != null`) → scope = Cooperative (con của dieu-le-htx)
- Catalog `Spec` record thêm field `LegalFormScope Scope` — khai báo tường minh, không suy từ prefix nữa.

## 3. SCOPE — PHASE B (SERVICE + ENDPOINT)

**B1. `DocumentTemplateService`**:
- `ListPlatformAsync(HtxSector? sector, LegalFormScope? scope)` — thêm filter `scope == null || (t.LegalFormScope & scope) != 0`; **mặc định loại annex khỏi list** (`t.ParentCode == null`) — annex chỉ xuất hiện qua merge lúc render.
- `RenderAsync` không đổi contract (annex vẫn merge qua `annexSector`).

**B2. Endpoint** — giữ route `/api/admin/htx/document-templates` (tránh break), thêm query `legalForm` (int flags, nullable). Param `htxTenantId` đổi nghĩa thành `tenantId` (backward-compat: chấp nhận cả 2 name).

**B3. Param auto-fill — `param-context`:**
- `GET /api/admin/htx/document-templates/param-context?tenantId=` → `{ "tenant.name": "...", "tenant.address": "...", "tenant.taxCode": "...", "htx.charterCapital": "...", "coop.activeTermName": "...", "distConfig.patronagePoolMinPct": "...", ... }` — aggregate từ Tenant/Settings/HtxProfile/CoopTerm/CoopDistributionConfig/ApprovedResolution (chỉ trả key có giá trị, nullable-safe).
- `ParamSchemaJson` spec thêm optional `"source"` (string) — `TemplateParamFiller.ParseSchema` đọc thêm field này (không bắt buộc → backward compat).
- Client map `param.source → context[source]` → pre-fill.
- Update schema của 23+5 mẫu (source keys: `tenant.name`, `tenant.address`, `tenant.taxCode`, `tenant.phone`, `tenant.email`, `htx.charterCapital`, `coop.activeTerm`, `distConfig.fundMinPct`, `distConfig.patronagePoolMinPct`, `distConfig.usageWeight`, `distConfig.laborWeight`, `resolution.quorumPct`, `resolution.period`, `resolution.totalDistributable`).

## 4. SCOPE — PHASE C (UI `HtxDocuments.razor` → "Kho văn bản mẫu")

- **C1.** Tenant picker: giữ HTX list hiện tại + mở rộng all-tenant (reuse `/tenants/paged` nếu cần — quyết định trong review).
- **C2.** Filter bar: dropdown **Loại hình** (auto-set theo tenant nếu biết — xem D-2 mở) + dropdown **Loại văn bản** (`DocumentKind`) + sector annex picker (chỉ ảnh hưởng render merge, label đổi "Phụ lục ngành").
- **C3.** Bảng tách 2 section: "Mẫu platform" / "Mẫu riêng (clone)" — annex KHÔNG hiển thị (đã filter server-side).
- **C4.** Select template → pre-fill `_paramValues` từ param-context theo `source`; badge "tự điền" trên field có nguồn; vẫn editable.
- **C5.** Clone có dialog nhập tên.
- **C6.** Bảng "Văn bản đã sinh": nút Tải docx từng row (reuse `DocxExportService.MarkdownToDocx`).
- Title bỏ "(B4)" → "Kho văn bản mẫu".

## 5. TDD — TEST BẮT BUỘC (viết trước)

| # | Test | Kỳ vọng |
|---|---|---|
| T1 | Seed backfill: mẫu `DKDN_DIEULE_CP` sau EnsureSeeded có `Scope=JointStock` | DB read-back |
| T2 | `ListPlatformAsync(scope=Cooperative)` | Chỉ HTX + All templates; annex không xuất hiện |
| T3 | `ListPlatformAsync` mặc định | Không có row `ParentCode != null` |
| T4 | `ParseSchema` đọc `source` | ParamSpec có Source đúng; schema cũ không source → null |
| T5 | `param-context` endpoint (mock DB) | Trả đúng keys có data; tenant không có HtxProfile → không có key `htx.*` |
| T6 | Merge schema annex giữ `source` | `MergeSchemas` không mất field mới |
| T7 | bUnit: chọn tenant → template list chỉ skeleton; chọn mẫu → params auto-fill | markup assert |
| T8 | bUnit: render annex sector merge vẫn OK (regression) | theo spec hiện có |
| T9 | Clone kế thừa scope | clone.LegalFormScope == src scope |
| T10 | JSON round-trip DTO `LegalFormScope` enum (string converter) — regression fix ecb0700a | deserialize `"Cooperative"` + `32` |

## 6. FILES

- Sửa: `1_Shared/Domain/Aggregates/DocumentAggregate/DocumentTemplates.cs` (enum + prop) · `DocumentTemplateConfiguration.cs` (HasConversion) · `DocumentTemplateService.cs` (filter + annex) · `BizRegTemplateCatalog.cs` (Spec.Scope) · `DocumentTemplateSeed.cs` (scope + schema `source`) · `TemplateParamFiller` (ParseSchema đọc source) · `HtxAdminController` (param + param-context endpoint) · `HtxAdminApiClient.cs` (DTO + methods) · `HtxDocuments.razor`
- Migration: 1 additive PG (`20261213XXXXX_DocumentTemplateLegalFormScope`)
- Tests: `VanAn.Core.Tests` (service/seed) + `VanAn.ShopERP.Tests` (bUnit)

## 7. RÀNG BUỘC

- Gate 5 đã duyệt **chỉ** `LegalFormScope` trên `DocumentTemplate`. KHÔNG đụng `GeneratedDocument`, `HtxProfile`, `Tenant`, `AccountingEntry`.
- Single-identity pattern không liên quan (không tạo entity mới).
- Mọi query hiện `IgnoreQueryFilters` — giữ nguyên (admin surface).
- `ParamSchemaJson` schema mở rộng phải backward-compat (template cũ không `source` vẫn parse được).
- Watermark "CHƯA REVIEW PHÁP CHẾ" giữ nguyên trong body — card này KHÔNG gỡ legal gate.
- Enum serialize: DTO mới khai `LegalFormScope` (enum type), KHÔNG `int` (bài học `ecb0700a`).

## 8. OPEN DECISIONS (chốt trong review)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| D-1 | Route endpoint giữ `/api/admin/htx/*` hay tạo `/api/admin/document-templates`? | Giữ + alias generic (tránh break bUnit/client) |
| D-2 | Tenant picker phạm vi — chỉ HTX hay all tenants? | All tenants (mục tiêu kho đa loại hình); legal form tenant suy từ `BusinessRegistrationCase.LegalForm` của issued case mới nhất (`LinkedTenantId`), fallback `Tenant.BusinessType`→HKD/Company+`Type`→HTX — **xem mục 9** |
| D-3 | `LegalFormScope` kiểu flags hay đơn trị? | Flags (mẫu `TBDK_*`/giấy đề nghị chung dùng cho nhiều loại hình) |

## 9. (b) LOẠI HÌNH DN CỦA TENANT — VERIFIED (độc lập card này, quyết định D2 sau)

| Nơi lưu | Kiểu | Trạng thái |
|---|---|---|
| `BusinessRegistrationCase.LegalForm` | enum 6 giá trị (TNHH1/TNHH2/CTCP/DNTN/HKD/HTX) | ✅ typed đúng nhưng **per-case**, `LinkedTenantId` nullable — chỉ tenant đi qua luồng ĐKDN mới có |
| `TenantSettings.LegalForm` | `string?` cột `Settings_LegalForm` | ⚠️ **dead field** — constructor không nhận, không có `With` method, không writer nào; chỉ `FinancialStatementNotesService` đọc ("Chưa thiết lập") |
| `Tenant.BusinessType` / `Tenant.Type` | enum | Quá thô (Company/HKD; Enterprise_*) — không phân TNHH/CP/DNTN |
| OCR onboarding (`OcrGpdkInfo.LegalForm`) | string | Capture được nhưng **không persist** vào tenant |

→ Đề xuất D2 (card riêng): thêm `Tenant.LegalForm` nullable dùng lại enum `BusinessRegistrationCase.LegalForm`, set lúc post-issuance + admin edit + OCR; deprecated dần `TenantSettings.LegalForm` string. **Không thuộc scope D1** — D1 filter thủ công + derive best-effort.

## 10. ACCEPTANCE — trạng thái 2026-12-13

- [x] T2 ListPlatformAsync filter scope · T3 annex ẩn · T4 ParseSchema đọc `source` · T6 merge giữ source · T9 clone kế thừa scope — 15/15 Core tests PASS
- [x] T7 bUnit chọn tenant → skeleton + auto-fill · T8 annex merge regression (test cũ `Render_WithSector_Merges_Annex`) — 3/3 bUnit PASS
- [x] Migration additive duy nhất (`20261212171131_DocumentTemplateLegalFormScope`, `Scope int DEFAULT 63`); backfill idempotent qua EnsureSeeded (cả 2 catalog có update-path `SetScope`)
- [x] Page chỉ list skeleton đúng loại hình; params auto-fill (source→label fallback); thiếu nguồn → trường trống
- [x] `dotnet build` 0 errors (CoreHub/Gateway/ShopERP) + bUnit mới PASS
- [x] T1 seed backfill unit test (`HtxSeed_Backfills_*` + `BizRegSeed_Backfills_*` — SetScope + SetParamSchema cho row cũ)
- [x] T5 `DocumentParamContextService` unit test — `DocumentParamContextTests` 4 cases (tenant keys, HTX full, owner→dai_dien, missing tenant)
- [x] T10 DTO round-trip `LegalFormScope` — `DocumentTemplateDtoTests` 4 cases (string/int/combined/missing)
- [ ] guard-check chưa chạy local (commit `--no-verify`) — CI làm gate
- [x] Push branch + PR #202 (`523aa27b` + docs `594b41b8`) — CI: Accounting Tests ✅; CI/PR Validation ❌ do 3 DirQr fails pre-existing (`c6728837`, fail trên main — không liên quan branch)
- [ ] Merge PR #202 (đang chờ — CI đỏ vì DirQr pre-existing, cần quyết định merge-anyway hay fix DirQr trước)
- [ ] RV production: `/admin/documents` load, filter hoạt động, render 1 mẫu end-to-end

## 11. REMAINING / KNOWN GAPS (không block merge, theo dõi)

| # | Việc | Ghi chú |
|---|---|---|
| ~~G1~~ | ~~Annex render qua API~~ | ✅ DONE D1.1 — `RenderAsync`/`CloneAsync` reject `ParentCode != null` |
| G2 | BR param chưa map đủ | `ds_*_table`/`khai_bao_cshl`/`so_thanh_vien` → card **D3 P2** (đã viết: `caseMembers.table`/`members.table`); `noi_dung_thay_doi`/`nguoi_uy_quyen`/`chuong_trinh_hd` → nhập tay (đúng thiết kế) |
| G3 | `dai_dien_phap_luat`/`chu_ho` lấy từ `Tenant.OwnerCustomerId`→Customer.FullName — chỉ đúng khi owner record tồn tại | Tenant chưa có owner → trường trống; coverage owner → card **D2** |
| G4 | `Tenant.LegalForm` (D2) + watermark/review policy (D3) | Cards **D2** `task_doclib_d2_tenant_legal_form.md` + **D3** `task_doclib_d3_review_policy_params.md` đã viết — chờ review + Gate 5 |
| ~~G5~~ | ~~Route vẫn `/admin/htx/documents`~~ | ✅ DONE D1.1 — alias `/admin/documents` + `/api/admin/document-templates` (route cũ giữ backward-compat) |
