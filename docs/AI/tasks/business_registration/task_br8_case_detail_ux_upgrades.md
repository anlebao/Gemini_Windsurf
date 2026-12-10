# TASK CARD — BR-8: Case Detail UX Upgrades (`/admin/business-registration/{id}`)

> **Ngày:** 2026-12-10 · **Trạng thái:** DRAFT — chờ user duyệt scope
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

## 5. LƯU Ý

- `ProfileJson` giữ nguyên shape trong DB — form serialize về cùng schema; không đổi Domain (không chạm Gate 5).
- Nếu strategy chưa khai `ProfileSchema` → fallback render JSON thô + warning (không crash).
- Không mở scope sang trang list `/admin/business-registration` (card riêng nếu cần).
