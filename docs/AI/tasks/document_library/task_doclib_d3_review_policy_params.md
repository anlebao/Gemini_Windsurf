# TASK CARD — DOCLIB-D3: Review policy (watermark → DB field) + auto-fill phần 2 (bảng thành viên)

> **Status:** DRAFT — chờ review (Phase AUDIT output, master plan `docs/AI/plans/document-library-master-plan.md`)
> **Phụ thuộc:** DOCLIB-D1 (PR #202), DOCLIB-D2 (khuyến nghị — auto-fill owner theo legal form)
> **Gate:** 5 — Domain change (`DocumentTemplate.ReviewStatus` nếu chọn Option A)

---

## 0. VERIFIED FACTS (audit 2026-12-12, code evidence)

| Fact | Evidence |
|---|---|
| Watermark hiện là **static code-set**, không phải DB field | `BizRegTemplateCatalog.IsPendingLegalReview(code)` → `PendingReview` HashSet build từ `Spec.PendingLegalReview` (default `true`) — `BizRegTemplateCatalog.cs:21,473-476` |
| Watermark có 2 cơ chế chồng nhau | ① `Draft` const prepend vào `BodyMarkdown` mọi spec (line 23 + `Draft + """...`); ② print-view watermark `CHƯA REVIEW PHÁP CHẾ` (`BusinessRegistrationController.cs:253`) + badge `pending-badge` (`BizRegCaseDetail.razor:507`) |
| HTX templates **không có** review flag | `DocumentTemplateSeed` không prepend Draft; `DocumentTemplate` entity không có field review → HTX render path không watermark |
| Generated doc lưu snapshot | `GeneratedDocument.RenderedMarkdown` — docx export dùng lại được (`DocxExportService`) |
| Table params BR chưa fill | `ds_thanh_vien_table`, `ds_codong_table`, `ds_cshl_table`, `ds_thanh_vien_htx_table` — cần markdown table user tự nhập |
| Nguồn table data đã có | `CaseMember` (FullName/CccdNumber/Address/CapitalShare/SharePercent/IsLegalRepresentative/IsBeneficialOwner + DoB/Gender/Phone/Email/Ward/City) — `BusinessRegistrationCase.cs:252+`; HTX: `Member` (MemberNumber/CapitalContributionAmount/MemberCustomerId→Customer.FullName+Phone) |
| Case gắn tenant qua `LinkedTenantId` | amendment/post-issuance case — tenant qua BR flow mới có CaseMembers |
| Scalar params chưa map | `so_thanh_vien` (= count members), `khai_bao_cshl` (UBO table variant), `nguoi_uy_quyen`, `noi_dung_thay_doi`, `chuong_trinh_hd` — nội dung biên bản tự do |
| `dai_dien_phap_luat`/`chu_ho` source hiện tại | `Tenant.OwnerCustomerId`→`Customer.FullName` — tenant admin-provisioned có thể `OwnerCustomerId=null` → trường trống |

## 1. OBJECTIVE

Hai việc độc lập nhưng cùng chủ đề "kho văn bản production-grade":
- **P1 Review policy:** chuyển trạng thái review từ static code-set → dữ liệu (`DocumentTemplate.ReviewStatus`), để reviewer duyệt từng mẫu qua UI mà không cần sửa code + deploy; HTX templates đi qua cùng quy trình.
- **P2 Auto-fill bảng thành viên:** `ds_*_table` params tự sinh markdown table từ `CaseMembers`/`Members` thay vì bắt user nhập tay.

## 2. P1 — REVIEW POLICY

### Design (đề xuất — cần duyệt)

**Option A (đề xuất): `DocumentTemplate.ReviewStatus` enum** — `Draft | PendingReview | Approved` (default `PendingReview` để an toàn)
- `Approve()`/`Reject()` domain methods + `ReviewedBy`/`ReviewedAt` audit
- Migration: `ReviewStatus int NOT NULL DEFAULT 1` (PendingReview); backfill: HTX seed templates → `Approved` (đã rà soạn khi build B4) hoặc giữ Pending → quyết định D-1
- Enforcement **2 nơi**: (a) list API trả `reviewStatus` để page hiện badge; (b) `RenderAsync` vẫn cho render nhưng prepend `Draft` block vào `RenderedMarkdown` nếu `PendingReview` (uniform với cơ chế ① hiện tại) — **không block** vì mẫu là "bản tham khảo", block sẽ phá flow self-serve
- `BizRegTemplateCatalog.IsPendingLegalReview` refactor đọc từ entity (giữ API surface cho BizRegCaseDetail/print view)
- Admin UI: nút "Duyệt mẫu" trên row (sysadmin) → `POST document-templates/{id}/approve`

**Option B (rejected):** giữ static set — mỗi lần reviewer duyệt 1 mẫu phải sửa code + redeploy; không audit trail ai duyệt.

### Migration spec bodies
- Spec `PendingLegalReview` field → map vào `tpl.SetReviewStatus` lúc `EnsureSeeded` (idempotent)
- `Draft` const vẫn giữ trong `BodyMarkdown` (đã bake sẵn) — follow-up nhỏ: strip Draft khi `Approve()` qua `EnsureSeeded` update-path hoặc chấp nhận double-watermark đến khi content được viết lại đúng chuẩn (quyết định D-2)

## 3. P2 — AUTO-FILL BẢNG THÀNH VIÊN

### Design
- Schema param thêm `"source": "caseMembers.table" | "members.table"` (convention mới: `*.table` = emit markdown table)
- `DocumentParamContextService` (hoặc resolver riêng `ITableParamSource`) resolve:
  - `caseMembers.table` → `BusinessRegistrationCaseMembers` của case gần nhất (`LinkedTenantId == tenant` hoặc `TenantId == tenant`), cột: STT | Họ tên | CCCD | Địa chỉ | Vốn góp | Tỷ lệ % | Ghi chú (ĐĐPL/CSHL)
  - `members.table` → `Members` (Status=Active) join `Customers` → STT | Mã TV | Họ tên | SĐT | Vốn góp
  - `so_thanh_vien` → count cùng nguồn
- Tenant không có case/member → trường trống (user nhập tay như hiện nay)
- `khai_bao_cshl` → bảng `CaseMember` filter `IsBeneficialOwner` (UBO)
- `nguoi_uy_quyen`, `noi_dung_thay_doi`, `chuong_trinh_hd` → **không auto-fill được** (nội dung nghiệp vụ tự do) — giữ input tay; label đã đủ rõ

### Scope giới hạn
- Chỉ fill khi render **từ page `/admin/documents`** (tenant-scoped). BizReg console render path không đổi.

## 4. TESTS (bắt buộc)

| # | Test |
|---|---|
| T1 | `Approve()` chuyển `PendingReview→Approved`, set audit fields |
| T2 | `RenderAsync` với template PendingReview → `RenderedMarkdown` bắt đầu bằng Draft block |
| T3 | Approved template → không Draft block |
| T4 | `param-context` trả `ds_thanh_vien_table` = markdown table đúng số dòng từ CaseMembers |
| T5 | Tenant không có case → key vắng (không throw) |
| T6 | `members.table` cho HTX tenant (Member join Customer name) |
| T7 | `so_thanh_vien` = count khớp table |
| T8 | bUnit: badge "CHƯA REVIEW" trên row template PendingReview; nút Duyệt gọi endpoint |
| T9 | Migration + backfill idempotent |

## 5. OPEN DECISIONS

- **D-1:** Backfill `ReviewStatus` cho HTX templates (5 mẫu `dieu-le-htx*`, `nghi-quyet-phan-phoi`): `Approved` hay `PendingReview`? → đề xuất `PendingReview` (an toàn, đúng tinh thần BR-3)
- **D-2:** Strip `Draft` const khỏi `BodyMarkdown` khi approve, hay để double-watermark? → đề xuất strip lúc `EnsureSeeded` (đã có update-path)
- **D-3:** `Approve` giới hạn role nào — chỉ sysadmin, hay thêm `LegalReviewer` role mới? → đề xuất sysadmin trước, role sau nếu cần
- **D-4:** Table param `*.table` convention — extend `source` key hay thêm field `sourceKind` riêng? → đề xuất dùng suffix trong `source` (ít schema change)

## 6. ACCEPTANCE

- [ ] `ReviewStatus` trên `DocumentTemplate` + migration + backfill; `IsPendingLegalReview` đọc entity
- [ ] Render PendingReview → Draft watermark trong output (docx + markdown); Approved → sạch
- [ ] Admin approve qua UI; badge hiển thị trên page
- [ ] `ds_*_table` auto-fill từ CaseMembers/Members khi có data; thiếu → trống
- [ ] `so_thanh_vien`, `khai_bao_cshl` auto-fill
- [ ] Không break BizReg console + print view hiện tại (regression)
