# Task AI-P12 — Knowledge admin UX: 4 tabs nghiệp vụ + file upload (.txt/.md/.csv/.docx)

> Created: 2026-12-13 · Status: **DONE — deployed `f1ad318e` (CD 49070067015) + RV PROD 8/8 (2026-12-13)** · Decisions: user chốt 2026-12-13
> Related: `task_ai_p10_admin_ui.md` · `task_ai_p11_chat_to_knowledge.md` · file chính `5_WebApps/ShopERP/Components/Pages/Admin/TenantAi/TenantAiKnowledge.razor` (939 dòng)

## 1. Mục tiêu

1. **Upload file** cho tài liệu dạng sẵn (hướng dẫn, chính sách, công thức) — hiện chỉ nhập text.
2. **Tách tab theo nghiệp vụ** — tab "Tài liệu" hiện nhồi 3 card (Extract AI + Upload + List) trộn chung, rối.

## 2. Audit findings (2026-12-13 — ĐÃ KIỂM CHỨNG)

### Cấu trúc hiện tại — vấn đề thật

- `TenantAiKnowledge.razor` 939 dòng, 2 tabs: `pending` (Chờ duyệt — ổn) + `docs`.
- Tab `docs` = **3 VanACard xếp chồng**, 3 workflow khác nhau trong 1 scroll:
  - `card-extract` (W3a Auto-Builder): textarea `_extractInput` + `InputFile` ảnh menu OCR + URL fetch + hint + **2 nút** Extract/ExtractGroups + 2 preview block + confirm → ~170 dòng markup, nặng nhất.
  - `card-upload`: type/title/classification/content + submit — đơn giản.
  - `card-docs`: filter status + list paging + expand/delete.
- Người dùng muốn "thêm nhanh 1 policy" phải scroll qua cả card Extract khổng lồ → đúng complaint "rối".

### Code/pattern có sẵn — TÁI SỬ DỤNG

- **`DocumentIngestRequest` text-only** — ingest endpoint nhận `(type, title, content, classification, sourceRef)`; file upload = **client-side extract → text → pipeline cũ**, zero vanan-ai change.
- **`IMenuOcrService`** (`MenuOcrService.cs`) — ảnh→text qua Gateway `/api/v1/ocr-assist` (Gemini vision, fail-safe null). OCR assist chỉ có `kind: gpdk|sign|menu|cccd` — **v1 không dùng** (ảnh scan OUT).
- **`IWebContentExtractor`** — URL→text SSRF-guarded, giữ nguyên trong tab Extract.
- **`DocumentFormat.OpenXml 3.0.1` đã trong CPM** (`Directory.Packages.props:48`, precedent DOCX export Wave 8) → đọc .docx ~30 dòng, zero dependency mới.
- `InputFile` Blazor đã dùng trong page (ảnh menu) → pattern `OpenReadStream`+size-cap quen thuộc.
- Approval gate G14 + `IngestSanitizer` — mọi kênh nhập vẫn vào `pending_review`, không bypass.

### Doc types đã đủ

`faq / story / policy / menu-note / recipe` — khớp nhu cầu "hướng dẫn/chính sách/công thức", không thêm type.

## 3. Decisions (user chốt 2026-12-13)

| # | Quyết định | Chọn | Loại |
|---|---|---|---|
| D-P12-1 | Upload approach | **Extract text phía ShopERP** — file→text local → staging → pipeline hiện có | Multipart endpoint vanan-ai (đổi contract, binary qua service boundary, nặng) |
| D-P12-2 | File types v1 | **`.txt` `.md` `.csv` (đọc thẳng) + `.docx` (OpenXML có sẵn)** | .pdf (PdfPig — defer v2), ảnh scan (kind=document OCR — defer) |
| D-P12-3 | Tab layout | **4 tabs**: Thêm nhanh / Trích xuất AI / Chờ duyệt / Tài liệu | 3 tabs gộp intake |

## 4. Thiết kế

### 4.1 Tab mới — `nav-tabs` 4 mục (thứ tự theo flow làm việc)

| Tab | Nội dung | Từ đâu |
|---|---|---|
| `add` — **Thêm nhanh** | `card-upload` (form tay) + **upload file mới**: `InputFile` accept `.txt,.md,.csv,.docx` → đọc text → **đổ vào `_uploadContent`** (không phải extract) → owner xem/sửa → "Gửi vào hàng chờ duyệt" | card-upload hiện có + file reader mới |
| `extract` — **Trích xuất AI** | Toàn bộ `card-extract` (textarea + ảnh menu OCR + URL + hint + 2 nút + preview + group preview) — **move nguyên**, không đổi logic | card-extract hiện có |
| `pending` — **Chờ duyệt** | Giữ nguyên | tab pending hiện có |
| `docs` — **Tài liệu** | Chỉ `card-docs` (list/filter/expand/delete) | card-docs hiện có |

- Default tab: `pending` (giữ) — badge `_pendingCount` giữ.
- `SwitchTab` += lazy load docs khi vào `docs` (giữ), extract/add không cần load.
- 4 tabs responsive: label ngắn + icon (đã có pattern `nav-link`).

### 4.2 File upload trong tab "Thêm nhanh"

```
[Loại ▾] [Tiêu đề *] [Phân loại ▾]
[Hoặc tải file: __________.docx]  ← mới: InputFile accept=".txt,.md,.csv,.docx,.doc"
[Nội dung * — textarea, file đọc xong tự điền]
[Gửi vào hàng chờ duyệt]
```

- **Service mới `IKnowledgeFileTextExtractor`** (`5_WebApps/ShopERP/Services/`): `Task<string?> ExtractTextAsync(IBrowserFile file)`
  - `.txt/.md/.csv` → `StreamReader` UTF-8 (detect BOM), cap stream 4MB.
  - `.docx`/`.doc`→ reject `.doc` legacy (Word 97 — OpenXML không đọc; báo "đổi sang .docx"): `.docx` → `WordprocessingDocument.Open(stream)` → `MainDocumentPart.Document` → join `w:p` text bằng `\n`, skip empty.
  - Ext khác → null + alert "định dạng không hỗ trợ".
  - Cap text 20.000 ký tự (mirror `_extractInput` limit) — cắt + cảnh báo.
  - Fail-open → null, UI báo "không đọc được file".
- Handler `OnDocFileSelected` trong page: gọi extractor → `_uploadContent += text` → nếu `_uploadTitle` trống → điền filename (bỏ ext) → alert "đã đọc N ký tự — kiểm tra rồi gửi".
- **Không gửi binary** — `IngestDocumentAsync` giữ nguyên (text).

### 4.3 Điểm không đổi (bắt buộc)

- Mọi nguồn → `pending_review` (G14) — file upload cũng vậy.
- `VanAAlert`/`VanAButton`/`VanACard` — UI Platform, không raw markup ngoài pattern hiện có.
- `data-testid` giữ cho element cũ (bUnit đang dùng); thêm testid cho tab/file input mới.

## 5. Scope

**IN:**
- `TenantAiKnowledge.razor` — restructure 4 tabs + file input + `OnDocFileSelected`
- `IKnowledgeFileTextExtractor` + impl (mới, ~80 dòng) + DI
- Tests: extractor unit tests (txt/md/csv/docx/ext-lạ/cap-20k/điền title) + bUnit tab-switch + file-input điền textarea
- `.doc` → thông báo lỗi rõ ràng (không crash)

**OUT:**
- `.pdf` parse (PdfPig — v2 nếu cần)
- Ảnh scan tài liệu (cần `kind=document` trong OcrAssist — v2)
- `.xlsx`, drag-drop zone, multi-file batch
- Vanan-ai contract change (không cần)
- Re-design tab pending/docs (giữ nguyên markup)

## 6. Verify

1. `dotnet test` — extractor unit tests mới + bUnit pass; regression ShopERP.Tests
2. `guard-check.ps1` PASSED, build 0 errors
3. Local smoke: mở `/admin/tenant-ai/knowledge` → 4 tabs render; upload `.docx` test → textarea điền text; `.pdf` → alert từ chối; `.doc` → alert "đổi sang .docx"
4. RV prod: upload 1 file `.txt` policy thật → doc xuất hiện tab Chờ duyệt → duyệt → tab Tài liệu

## 7. Rủi ro

- **`.docx` edge cases**: bảng/table text đọc theo paragraph — có thể mất layout bảng; accepted v1 (owner review textarea trước khi gửi). Header/footer không đọc.
- **File lớn/garbage**: cap 4MB stream + 20k chars output — file nhị phân đổi ext sang `.txt` vẫn đọc được mojibake → owner thấy trong textarea, không crash.
- **bUnit `InputFile`**: cần `UploadFiles` test helper — có precedent trong suite (tìm `InputFile` tests hiện có).
- Regression tab: `SwitchTab("docs")` đổi thành lazy-load khi vào docs — giữ hành vi load-on-first-visit.


## 8. Verify evidence (2026-12-13)

- **Deploy**: commits `af85d3a4` (impl) + `92f7b53e` (.doc accept + sitemap link) + `f1ad318e` (user dirqr fix) — CD `49070067015` SUCCESS.
- **RV PROD 8/8** (`6_Testing/e2e-tests/platform-ai-knowledge-rv.spec.ts` + `playwright-rv-platformai.config.ts`):
  - sitemap `link-admin-platform-ai` visible (SystemAdmin) · hub `/admin/platform-ai` renders · knowledge page 4 tabs (add/extract/pending/docs), default=pending · **file upload .txt → textarea filled + auto-title** (positive-data) · extract card intact · docs lazy-loads.
  - Tenant surface: `/admin/tenant-ai/knowledge` 4 tabs under impersonated Owner · **RBAC negative: platform-ai link absent from sitemap + page denied while impersonating** ✓.
- **RV auth**: `rv-sysadmin@vanan.vn` disposable account + temp `$2a$` bcrypt on `vanan_shoperp.db` (vanan-shop-a) per RV-ops precedent (BR-9). Window closed: hash re-randomized → login 401 verified, temp files removed both VPS + local. Auth script `6_Testing/rv-platformai-auth.cjs` (gitignored states).
- **Flake lesson**: `setInputFiles` can fire while Blazor wires the InputFile change handler after a tab render — change event dropped silently (same dead-click class as DIR-C1 island gap). Spec retries upload up to 4×.
- **Unrelated**: upload probe console warning "TTS: no vi-VN voice" — cosmetic, headless env only.
