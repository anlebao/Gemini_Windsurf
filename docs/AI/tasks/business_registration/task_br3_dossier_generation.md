# Task BR-3: DOSSIER GENERATION — Mẫu pháp lý + DossierPackService + Print + Guide + Metering

> **SRS:** §3.4, FR-06..FR-08, FR-15 · **Master plan:** phase BR-3 · **Mode:** IMPLEMENT
> **Phụ thuộc:** BR-2 · **Audit evidence:** A1–A4 (DocumentTemplate pipeline), I2 (mẫu cần review pháp chế)

## 1. OBJECTIVE

Sinh bộ hồ sơ ĐKDN/HKD/HTX hoàn chỉnh, in-sẵn A4: seed `DocumentTemplate` platform → `DossierPackService` render qua `DocumentTemplateService.RenderAsync` (Gateway host) → `GeneratedDocument` per mẫu + pack manifest → HTML print view + submission guide.

## 2. CHECKLIST

### 2.1 Seed DocumentTemplate platform (audit A1-A2, I2)

- `IsPlatformDefault=true`, `TenantId=Empty`, `Sector=Common` (guard: non-Common bắt buộc ParentCode — dùng Common cho mọi mẫu).
- `DocumentKind` values mới (đã thêm ở BR-1).
- **BodyMarkdown soạn từ văn bản gốc + PHẢI qua review pháp chế trước deploy** (I2) — mã mẫu phụ lục chính xác verify khi implement [G2].
- Bộ mẫu (SRS §3.4): `DKDN_GIAYDENNGHI` · `DKDN_DIEULE_{TNHH1,TNHH2,CP,DNTN}` · `DKDN_DS_THANHVIEN` · `DKDN_DS_CODONG` · `DKDN_DS_CSHL` · `DKDN_UYQUYEN` · `TBDK_THAYDOI` · `TBDK_BIENBAN_{HDT,DHDCD}` · `HKD_GIAYDENNGHI` (Mẫu 01 TT68) · `HKD_BIENBAN_HOGIADINH` · `HKD_UYQUYEN_CHUHO` · `HTX_GIAYDENNGHI` · `HTX_DIEULE` · `HTX_DS_THANHVIEN` · `HTX_BIENBAN_THANHLAP` · `HTX_CHUONGTRINH_HD` · `HD_NOP`.
- `ParamSchemaJson` định nghĩa required params per mẫu; bảng danh sách = 1 param chứa markdown-table do `BuildTemplateParams` sinh (audit A4 — renderer đủ, không mở rộng).

### 2.2 `DossierPackService` (CoreHub, chạy Gateway host)

- `GeneratePackAsync(caseId)`: resolve strategy → `DossierTemplateCodes` → với mỗi code `DocumentTemplateService.ResolveAsync` + `RenderAsync(params)` → `GeneratedDocument` (`SourceRef="BRC:{caseId}:{packVersion}"` — maxLen 100 audit A3).
- Guard `MissingParams=0` — thiếu param → fail liệt kê key thiếu (FR-06).
- `SubmissionMode=Service` → auto thêm `DKDN_UYQUYEN` vào pack (FR-21).
- Pack version: `case.DossierVersionNote` + số lần generate — GeneratedDocument append-only, pack cũ giữ nguyên (FR-10 supplement loop).
- Metering `feature.bizreg.dossier` per generate — MeterOnly, fire-and-forget (audit H; fail-safe).

### 2.3 Print view + export (audit A4, [G2])

- Mini markdown→HTML renderer internal (subset: heading/bold/table/list — **Markdig chưa có trong Directory.Packages.props**, không thêm dep MVP).
- `GET .../cases/{id}/pack` — list docs + `GET .../pack/{docId}/print` → HTML A4 print CSS (browser print → PDF). Zip gộp tùy chọn [G2].

### 2.4 Submission guide (FR-08)

`GET .../cases/{id}/submission-guide` → markdown render từ `strategy.BuildSubmissionGuide` — checklist giấy tờ nộp kèm + bước VNeID + cơ quan nộp theo LegalForm (cấp tỉnh DN/HTX, cấp xã HKD) + lưu ý điền `CaseMailAlias` làm email liên hệ.

## 3. TDD

| Batch | Cases |
|---|---|
| Params | `BuildTemplateParams` đủ → MissingParams=0; thiếu trường → đúng key |
| Pack | generate đúng số mẫu của strategy; SourceRef format; regenerate → version mới, cũ nguyên |
| Renderer | mini-md: table/blockquote/heading; escape HTML injection từ profile data |
| Metering | RecordUsageAsync được gọi 1 lần/pack; metering throw → pack vẫn thành công |

## 4. STOP RULES

- Nội dung mẫu pháp lý: soạn từ văn bản gốc NĐ 168/TT 68/NĐ 295 — **đánh dấu mẫu chưa review = watermark "DRAFT — CHƯA REVIEW PHÁP CHẾ"** trong seed; user/legal duyệt mới gỡ.
- Không thêm dep PDF/DOCX. Không render markdown bằng lib ngoài subset renderer.
- Mẫu HTX gated bởi [G10] — có thể implement cấu trúc nhưng flag `pendingLegalReview` trong seed.
