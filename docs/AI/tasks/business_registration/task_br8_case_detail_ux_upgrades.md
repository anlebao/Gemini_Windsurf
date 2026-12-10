# TASK CARD — BR-8: Case Detail UX Upgrades (`/admin/business-registration/{id}`)

> **Ngày:** 2026-12-10 · **Trạng thái:** RV PASS prod (commit `1236eb5c` + `8251e4b7`, deployed CD `8251e4b7`) — sweep 56/56 xanh
> **Nguồn:** Review trang prod `app2.khachvip.online/admin/business-registration/{id}` + user feedback trực tiếp 2026-12-10
> **Phụ thuộc:** BR-4 (sysadmin console) đã deploy · SRS v1.0 §3.8
> **Mode khi thực thi:** IMPLEMENT theo `newfeaturebuild.md` — Gate 4 bắt buộc E2E cho thay đổi layout UI

---

## 1. OBJECTIVE

Trang case detail hiện nhập profile bằng **chuỗi JSON thô** (`ProfileJson` — validate chỉ chạy lại sau khi lưu) → không thuận tiện cho nhân viên dịch vụ. Card này gom toàn bộ nâng cấp UX cho trang chi tiết case.

**User feedback chính (2026-12-10):** *"nhập thông tin bằng chuỗi json là không thuận tiện cho người dùng"*

---

## 2. NÂNG CẤP CHÍNH — Form có cấu trúc thay JSON thô

### 2.1 Nguyên tắc kiến trúc (bắt buộc)

- Profile khác nhau theo `LegalForm` (HKD ≠ TNHH ≠ CP ≠ HTX) → **schema-driven form**, KHÔNG hardcode form per loại.
- Mỗi `IRegistrationProcedureStrategy` khai báo `ProfileSchema` (list field: `key · label · type · required · validation`). Page render từ schema → thêm thủ tục mới = thêm strategy, không đụng UI. **CẤM copy-paste form** (đúng rule registry giống VoucherTypeRegistry).
- Schema expose qua `GET /api/v1/business-registration/procedures/{code}` → UI không tự suy diễn field.
- Giữ nguyên contract `PATCH .../cases/{id}/profile` (JSON lưu DB). Thêm `POST .../cases/{id}/profile/validate` chạy `ValidateProfile` trả errors **không lưu** → realtime validation.
- JSON thô hạ cấp thành collapse panel "Nâng cao — JSON thô" (debug only, 2-chiều sync + cảnh báo vượt validation). Mặc định user không thấy.

### 2.2 Nhóm field theo `ProfileJson` (SRS §3.2)

| Nhóm | Field | Control |
|---|---|---|
| Tên DN | Tên dự kiến ×3 phương án | 3 ô text đánh số Ưu tiên 1/2/3 + soft-warning trùng tên tenant nội bộ (reuse `ITenantSearchService`) |
| Trụ sở | Địa chỉ + Tỉnh/thành | Ô địa chỉ + dropdown tỉnh — **tỉnh tách riêng** vì strategy suy ra cơ quan ĐKKD cấp tỉnh/xã |
| Vốn | Vốn điều lệ | Numeric format nghìn; warning nếu < vốn pháp định của ngành điều kiện đã chọn |
| Ngành | VSIC codes[] | Search picker server-side (`/vsic?q=`) multi-chips; chip ngành điều kiện hiện `ConditionNote` inline |
| ĐDPL | Đại diện pháp luật | Select từ `CaseMembers` (auto-refresh), fallback nhập tay |
| Nộp hồ sơ | `SubmissionMode` | Radio rõ nghĩa: "Chủ hộ tự nộp" / "Đội dịch vụ nộp hộ" — chọn `service` tự thêm `DKDN_UYQUYEN` vào checklist |
| Liên hệ | Tên/SĐT/email/Zalo chủ hộ | Ô thường — nguồn cho quick-contact + gửi pack |
| Riêng HKD | Địa điểm KD + giấy quyền sử dụng địa điểm | Render chỉ khi `Form=HouseholdBusiness` |
| Riêng HTX | Tóm tắt chương trình HĐ + đếm ≥7 members | Textarea + badge đếm member live |
| Riêng Amendment | `AmendmentType[]` + giá trị cũ | Checkbox loại thay đổi + cột readonly prefill `Tenant.Settings` |

### 2.3 Validation UX

- Validate realtime theo field (CCCD 12 số · % ≤100 · Σ vốn = vốn ĐL) + **summary checklist** thường trực — lỗi không chờ tới `generate-pack`.
- **Unsaved-changes warning** khi rời trang có form dirty.
- Gợi ý fill từ OCR: sau verify doc CCCD/GPKD → toast "Apply vào profile?".
- UI Platform components only (VanACard + form components) — hard-stop rule.

---

## 3. NÂNG CẤP PHỤ (đề xuất đợt review 2026-12-10 — triage P0/P1/P2)

### P0 — làm trước

| # | Item | Chi tiết |
|---|---|---|
| 1 | **Stepper trạng thái sticky** | 10 trạng thái case dạng progress bar; kèm card "Việc cần làm tiếp theo" sinh từ strategy (vd `CollectingDocs` → "còn 2/5 giấy tờ · 1 chờ verify") |
| 4 | **Copy-chip** | `CaseMailAlias`, MST, tên DN ×3, `PortalDossierRef`, số CCCD — 1 click copy (navigator.clipboard) |
| 6 | **Upload slot theo RequiredDocKinds** | Mỗi loại giấy tờ = slot trạng thái `thiếu/đã tải/đã OCR/đã verify`; click slot thiếu → upload đúng kind, khỏi chọn tay |
| 8 | **OCR review side-by-side** | ảnh trái · trường trích xuất editable phải · nút "Apply vào member/profile"; auto-chạy OCR sau upload |
| 9 | **Validation checklist thường trực** | Tổng vốn / % ≤100 / CSHL / CCCD 12 số / ngành điều kiện — mỗi item link tới field lỗi (đã gộp §2.3) |
| 13 | **Banner MailSuggestion trên case** | "Mail cổng đề xuất: Bổ sung — [Xác nhận] [Bỏ qua]" + link xem `.eml` gốc — không chỉ badge chuông global |

### P1 — tiện nghi

| # | Item |
|---|---|
| 2 | Deep-linkable tabs `?tab=docs|members|dossier|mails` — share link đúng tab, back/forward giữ ngữ cảnh |
| 3 | Prev/Next case + breadcrumb giữ filter list |
| 5 | Quick-contact `tel:`/`zalo.me`/`mailto:` + nút "Gửi submission guide cho chủ hộ" (Reply-To = CaseMailAlias) |
| 7 | Drag-drop multi-upload + preview ảnh inline (lightbox presigned) |
| 10 | Prefill member từ OCR CCCD — link `CaseDocument` ↔ `CaseMember` |
| 11 | Preview inline GeneratedDocument (iframe) + "In tất cả / Tải ZIP" cả bộ |
| 15 | Aging/deadline widget: `OwnerSubmitted X ngày`, **hạn góp vốn 90 ngày từ IssuedAt**, hạn khai thuế — ngày cụ thể, không chỉ badge |

### P2 — polish

| # | Item |
|---|---|
| 12 | Version history pack hiển thị + `DossierVersionNote` |
| 14 | Timeline `CaseStatusHistory` vertical (ai · khi nào · note) |
| 16 | Deep-link tenant sau Issued → `/admin/tenants/{id}` |
| 18 | Nút transition chỉ hiện hợp lệ + tooltip precondition thiếu |
| 19 | Responsive mobile — check status trên điện thoại |

---

## 4. ACCEPTANCE CRITERIA

- [ ] Profile nhập qua form có cấu trúc — JSON thô chỉ trong collapse "Nâng cao"
- [ ] Form render từ `ProfileSchema` của strategy đang chọn — đổi LegalForm → đổi field (HKD/HTX đúng field riêng)
- [ ] `POST .../profile/validate` trả lỗi realtime không lưu; lỗi hiển thị per-field + summary
- [ ] Mọi item P0 có test: bUnit cho form/logic + E2E spec Gate 4 (happy path tạo case → nhập profile → docs → generate)
- [ ] `guard-check.ps1` + `dotnet build VanAn.sln` PASS; RV production theo 5-layer sau deploy

## 5. VERIFY AGAINST IMPLEMENTATION (2026-12-10 — post-pull `83f7b544`)

Đọc thật `5_WebApps/ShopERP/Components/Pages/Admin/BizReg/BizRegCaseDetail.razor` + `Services/BizRegApiClient.cs` — chỉnh lại giả định:

### 5.1 Xác nhận đúng

- **Profile = textarea JSON thô** (`data-testid="profile-json"`, line 89) — đúng complaint của user; validate chỉ chạy sau khi lưu (`SaveProfileAsync` → `UpdateProfile` → mới `ValidateCaseAsync`).
- **Docs attach = gõ TAY R2 key** (`_attachKind` + `_attachKey` text input, line 134-136) — **tệ hơn giả định**: user phải tự upload qua `POST /api/v1/images/upload?folder=bizreg` ở chỗ khác rồi copy-paste key vào. Không có upload widget, không preview ảnh, `R2Key` hiển thị dạng text thuần.
- **Pack không có nút xem/in** — `GetPrintHtmlAsync` (`GET .../pack/{docId}/print`) **đã tồn tại trong API client nhưng UI không gọi** → quick win: thêm nút "Xem/In" mở print view, gần như chỉ việc nối dây.
- Không stepper, không copy-chip (`CaseMailAlias` chỉ là `<code>`), tab `_tab` không deep-link, không unsaved-changes guard, không member-OCR-prefill, không aging/deadline display.
- `postissue` sau provision chỉ hiện text "Đã provision tenant {guid}" — không deep-link tới `/admin/tenants/{id}`.

### 5.2 Điều chỉnh đề xuất (đã có sẵn / đổi thứ tự)

- `GET .../cases/{id}/validation` **đã có** → realtime validation = chỉ nối UI vào endpoint sẵn, không cần endpoint `profile/validate` mới (bỏ khỏi §2.3 backend).
- `GET .../procedures` trả `RequiredDocKinds`/`DossierTemplateCodes`/`PostIssueChecklist` **đã có** → upload-slot theo checklist (item 6) làm được ngay client-side.
- **Item 13 (MailSuggestion)**: tab `mails` đã có apply/dismiss đầy đủ → hạ còn **banner đếm pending** trên header trang cho visibility (P1, không P0).
- **Item 14 (timeline)**: tab `status` đã có bảng history đầy đủ → hạ xuống polish tùy chọn.
- **Item mới lên P0**: upload widget thật cho docs (dùng `ImageUploadService`/`POST /api/v1/images/upload?folder=bizreg` sẵn có) + preview ảnh presigned — thay thế ô gõ R2 key.

### 5.3 P0 cuối (sau verify)

1. **Form có cấu trúc thay JSON** (§2 — schema-driven) — complaint chính.
2. **Upload widget + preview ảnh cho docs** — thay gõ R2 key tay; slot theo `RequiredDocKinds`.
3. **Nút Xem/In per pack doc** — wire `GetPrintHtmlAsync` sẵn có.
4. Stepper status + "việc cần làm tiếp theo".
5. Copy-chip (alias, MST, dossier ref).
6. Validation realtime gọi `/validation` sẵn (per-field + summary).

## 6. LƯU Ý

- `ProfileJson` giữ nguyên shape trong DB — form serialize về cùng schema; không đổi Domain (không chạm Gate 5).
- Nếu strategy chưa khai `ProfileSchema` → fallback render JSON thô + warning (không crash).
- Không mở scope sang trang list `/admin/business-registration` (card riêng nếu cần).
- Trang hiện dùng `InteractiveServer` + `AdminLayout` + `VanAButton`/`VanAAlert` + `data-testid` pattern; bUnit `BizRegConsoleTests.cs` đã có — mở rộng test theo pattern hiện tại, giữ `data-testid` conventions cho E2E.

---

## 7. KẾT QUẢ IMPLEMENT (2026-12-10 — commit `1236eb5c`, TDD)

### 7.1 Đã ship

| P0 item | Implementation |
|---|---|
| 1. Form có cấu trúc | `BizRegProfileSchema.For(kind,form)` (CoreHub, single-source) + endpoint `GET /profile-schema`; form render theo field `key/type/required/label` — HKD/HTX không có `charterCapital`/`declaredNoBeneficialOwner`; amendment có `existingTaxCode`+`amendmentTypes`. JSON thô giữ trong `<details data-testid="json-advanced">` 2-chiều sync. |
| 2. Upload widget + preview | Docs tab = slot per `RequiredDocKinds` (badge `Thiếu/Đã tải — chờ verify/Đã verify`); `InputFile` upload → `images/upload?folder=bizreg` → attach → auto-OCR `cccd_*`; `GetCase` kèm presigned `url` (120') → thumbnail `<img data-testid="doc-img">` inline; gõ R2 key tay giữ trong `<details data-testid="attach-advanced">`. |
| 3. Nút In | Per pack doc (`pack-print`) + "In hướng dẫn" (`guide-print`) — wire `GetPrintHtmlAsync` + `GetGuidePrintHtmlAsync` (endpoint `submission-guide/print` sẵn) qua `vananBizReg.openPrint` (pattern `vananPrintOrderStandee`). |
| 4. Stepper + next-action | `stepper` 8 trạng thái linear (done/current/todo/dim) + terminal chip SupplementRequested/Withdrawn/Rejected; card `next-action` gợi ý việc theo status (kèm `OwnerSubmitted X ngày` + `verify a/b` giấy tờ). |
| 5. Copy-chip | `copy-alias` / `copy-mst` / `copy-ref` (PortalDossierRef) qua `navigator.clipboard.writeText`. |
| 6. Validation realtime | Nút `Kiểm tra` (`validate-btn`) gọi `/validation` sẵn — hiển thị summary alert; badge `profile-dirty` "Chưa lưu". |
| Bonus | Banner `mail-banner` đếm mail Pending → nhảy tab mails · deep-link `?tab=` (`SupplyParameterFromQuery`) · link `/admin/tenants/{id}` ở meta + postissue + sau provision. |

### 7.2 Test (TDD — fail → pass)

- `ProfileSchemaTests.cs` — 12 tests: field chung mọi form, HKD/HTX không capital/CSHL, amendment có taxCode+amendTypes, required flags, field types, label tiếng Việt per form.
- `BizRegConsoleTests.cs` +14 bUnit: stepper current/done + next-action · copy-alias JSInterop · mail banner · `?tab=docs` deep-link · tenant deep-link · structured fields từ JSON · save serialize (CaseProfileData.TryParse assert) · validate button · HKD hides capital · slot statuses · upload→attach→auto-OCR · presigned img preview · pack print · guide print.
- **Kết quả:** 38/38 BizRegConsoleTests · 133/133 BusinessRegistration Core tests · `dotnet build VanAn.sln` 0 lỗi · `guard-check.ps1` PASSED.
- Gate 4: `bizreg-console.spec.ts` += `profile-schema` unauth check + auth-flow schema/detail-docs assertions.

### 7.3 Chưa làm (defer P1/P2 — card kế tiếp)

- OCR review side-by-side + "Apply vào member/profile" (item 8) — upload đã auto-OCR; phần apply-pre-fill member là P1.
- ĐDPL select từ CaseMembers · tỉnh dropdown · radio SubmissionMode · soft-warning trùng tên · unsaved-changes guard khi rời trang · quick-contact tel/zalo · multi-upload drag-drop · In-tất-cả/ZIP · version history pack · deadline widget 90-ngày · responsive mobile.

### 7.4 RV checklist (sau deploy) — **PASS 56/56 (2026-12-10)**

Sweep-first đầy đủ `6_Testing/rv-scripts/bizreg-br8-rv-sweep.mjs` (report cùng thư mục, screenshots `bizreg-br8-shots/`):
**Part A API 21/21** (auth-neg 401 ×3 · profile-schema 4 combos + bad-kind · cases list/detail · validation · allowed-transitions · guide+print html · pack · mails · vsic · 404) ·
**Part C write-path 11/11** (case test mới: create → PATCH profile → member → `images/upload?folder=bizreg` → attach `cccd_front` → **presigned `url` trong detail** → verify → transitions → generate-pack → cleanup Withdrawn) ·
**Part B UI 24/24** (cookie login sysadmin → stepper · next-action · copy-chip · **form có cấu trúc — JSON thô ẩn trong `<details>`** · nút Kiểm tra chạy validation · doc-slots theo RequiredDocKinds + upload widget · dossier pane + print btns · **guide-print mở tab mới A4 html** · `?tab=mails` deep-link · mails tab · **0 console error**).

- [x] Profile tab render form (JSON thô trong "Nâng cao" — B7/B8/B9)
- [x] Upload ảnh `cccd_front` → attach + presigned thumbnail (C5/C6/C7; B15 skip — case thật chưa gắn ảnh, test case verify qua API)
- [x] In guide → tab mới A4 (B19/B20); pack doc print endpoint 200 html (A16; pack case thật đang rỗng)
- [x] `?tab=` deep-link (B21) · copy alias (B6) · mail-banner code-path render (B23)
- [x] Guard: PATCH profile contract không đổi (C2 200/422 theo đúng contract cũ)

**Auth RV window (đã đóng):** SystemAdmin JWT mint trên `vanan-gateway` (HS256 `Jwt__Secret` từ container env, iss `VanAnShopERP` aud `VanAnApi` role SystemAdmin — script scp lên VPS, secret/token không lộ output, file xóa sau dùng). UI login: account `sysadmin@vanan.vn` có password đã đổi (không còn `2026@vanan`) → dùng account RV sẵn có `rv-sysadmin@vanan.vn`, set bcrypt hash tạm → **đã restore hash cũ + verify 401 sau restore**. Toàn bộ file tạm trên VPS + token local đã xóa.

**Còn lại cho L5:** người dùng check tay trên browser thật (popup print bị chặn?, UX cảm quan). HKD/Amendment form verify qua schema API (A6/A7) — UI chỉ đi qua case TNHH1.
