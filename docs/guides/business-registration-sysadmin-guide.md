# Hướng dẫn sử dụng — Business Registration Automation (ĐKDN/GPKD)

> Tài liệu vận hành cho **sysadmin**, viết khớp code hiện tại trên branch `feat/bizreg-automation`.
> Nguồn sự thật: `2_Gateway/Controllers/BusinessRegistrationController.cs` ·
> `3_CoreHub/Services/BusinessRegistration/*` · `5_WebApps/ShopERP/Components/Pages/Admin/BizReg/*`.
> Khi nào doc và code lệch nhau → **code thắng**, sửa doc.

## 1. Module làm gì

Quản lý vòng đời hồ sơ đăng ký kinh doanh dạng **case**: nhập hồ sơ → thu giấy tờ + OCR CCCD →
sinh bộ văn bản (pack) → theo dõi nộp cổng → nhận mail phản hồi từ cơ quan → ghi nhận cấp GCN/MST →
provision/link tenant trên hệ thống → checklist hậu kiểm → đóng case.

Phạm vi loại hình (enum `LegalForm` + procedure registry):

| Loại hình | Code thủ tục | Validate đặc thù |
|---|---|---|
| TNHH 1 thành viên | `DN_NEW_TNHH1` | Đúng 1 thành viên, là ĐDPL |
| TNHH ≥2 thành viên | `DN_NEW_TNHH2` | ≥2 thành viên, ≥1 ĐDPL |
| Cổ phần | `DN_NEW_CP` | ≥3 cổ đông sáng lập |
| Doanh nghiệp tư nhân | `DN_NEW_DNTN` | Đúng 1 chủ DN, là ĐDPL |
| Hộ kinh doanh | `HKD_NEW` | Đúng 1 chủ hộ ĐDPL · **bắt buộc** doc `quyen_dia_diem` · >1 thành viên cần doc `minutes` · **không có vốn điều lệ** |
| Hợp tác xã | `HTX_NEW` | ≥5 thành viên (khoản 7 Điều 4 Luật HTX 17/2023/QH15 — G10 đã verify) · bắt buộc doc `chuong_trinh_hd` |
| Thay đổi ĐK (amendment) | `DN_AMEND_*` / `HKD_AMEND` / `HTX_AMEND` | Bắt buộc `linkedTenantId` khi tạo + `amendmentTypes` trong profile |

## 2. Trạng thái case (state machine)

```
Draft → CollectingDocs → DocsReady → PackGenerated → ReadyToSubmit
  → OwnerSubmitted → Issued → Completed          (terminal)

SupplementRequested ⇄ {CollectingDocs, PackGenerated}
Withdrawn  — rút từ mọi trạng thái non-terminal  (terminal, bắt buộc lý do)
Rejected   — chỉ từ OwnerSubmitted/SupplementRequested (terminal, bắt buộc lý do)
```

- Nút chuyển trạng thái trên UI render từ `GET cases/{id}/allowed-transitions` — chỉ hiện transition hợp lệ.
- `OwnerSubmitted` tự stamp `SubmittedAt`. `Issued` ghi MST + GCN URL + `IssuedAt` (qua tab postissue, không qua nút transition thường).
- Mọi transition ghi `BusinessRegistrationCaseStatusHistories` với `Source` = `manual` hoặc `mail:{mailId}` — xem tab **status**.

## 3. Console UI (ShopERP, policy `SystemAdmin`)

| Trang | Route |
|---|---|
| Danh sách | `/admin/business-registration` |
| Tạo case | `/admin/business-registration/new` |
| Chi tiết | `/admin/business-registration/{id}` |

### 3.1 Danh sách

- Filter: trạng thái, kind (`NewRegistration`/`Amendment`), tìm tên/MST, phân trang 25/trang.
- Cột: mã case (8 hex đầu), tên đăng ký, loại hình, trạng thái, **alias mail**, hình thức nộp.
- Badge **`chậm >7d`**: case ở trạng thái chờ (CollectingDocs/OwnerSubmitted/SupplementRequested) quá 7 ngày không cập nhật → cần xử lý.

### 3.2 Wizard tạo case (4 bước + preview)

1. **Kind**: `NewRegistration` hoặc `Amendment`.
2. **Form**: loại hình (TNHH1/TNHH2/CP/DNTN/HKD/HTX).
3. **SubmissionMode**: `Service` (đội dịch vụ nộp — pack sẽ kèm văn bản ủy quyền) / `Owner` (chủ hộ tự nộp).
4. **Chỉ hiện khi Amendment**: search tenant qua `GET /api/tenants/search` → chọn → `LinkedTenantId`. Nút "Tạo case" **bị khóa đến khi chọn tenant** (domain bắt buộc).

Sau tạo, hệ thống tự sinh **mail alias** (xem §5) và redirect sang trang chi tiết.

### 3.3 Trang chi tiết — 8 tab

Header luôn hiện: status badge + hàng nút **Chuyển trạng thái** + ô lý do (hiện khi có transition
Withdrawn/Rejected trong allowed list).

| Tab | Chức năng |
|---|---|
| **profile** | Textarea JSON profile (`CaseProfileData`) + Lưu (validate chạy lại, lỗi hiện alert vàng). Với Amendment: thêm checkbox group `amendmentTypes` (7 loại) + nút **"Nạp profile từ tenant"** (prefill từ `Tenant.Name/Settings.Address/TaxCode`). |
| **docs** | Bảng giấy tờ đính kèm: `DocKind`, R2 key, OCR extract JSON, cờ Verified. Nút **OCR** (CCCD → điền `ExtractedJson`, *không* auto-verify) + **Verify/Bỏ verify** (human gate FR-03). Đính kèm mới: nhập `docKind` + `R2Key` (upload file trước qua `images/upload?folder=bizreg`). |
| **members** | Thành viên/cổ đông/chủ hộ: họ tên, CCCD, vốn góp, %, cờ ĐDPL, cờ CSHL (chủ sở hữu lợi). Thêm/xóa inline. |
| **dossier** | Nút **"Sinh bộ hồ sơ (pack mới)"** → render tất cả template theo strategy, điền profile. Fail-fast nếu thiếu param. Bảng pack: tiêu đề, mã mẫu, version, badge **`CHƯA REVIEW PHÁP CHẾ`** khi mẫu chưa duyệt pháp chế. Pack là append-only — mỗi lần sinh tạo version mới, không ghi đè. |
| **status** | Lịch sử transition (thời điểm, từ→sang, nguồn, ghi chú). `Source` bắt đầu `mail:` = do mail suggestion apply. |
| **guide** | Hướng dẫn nộp render từ `BuildSubmissionGuide`: nơi nộp, phí/lệ phí, checklist — in được qua endpoint `submission-guide/print`. |
| **mails** | Mail gửi đến alias của case — xem §5. |
| **postissue** | Hậu kỳ phát hành — xem §6. |

#### Các docKind thường dùng (strategy.RequiredDocs)

`cccd_front` (mọi loại) · `quyen_dia_diem` (HKD — văn bản quyền sử dụng địa điểm) ·
`chuong_trinh_hd` (HTX) · `minutes` (biên bản họp, HKD >1 thành viên) · `email` (tự động từ mail ingest).

#### Trường profile JSON (`CaseProfileData`)

```json
{
  "proposedNames": ["CÔNG TY TNHH ABC", "CÔNG TY TNHH ABD"],
  "headquartersAddress": "Số 1, đường X, phường Y, tỉnh Z",
  "charterCapital": 500000000,
  "vsicCodes": ["5610", "5630"],
  "legalRepresentativeName": "NGUYỄN VĂN A",
  "amendmentTypes": ["name", "address"],
  "existingTaxCode": "0123456789",
  "declaredNoBeneficialOwner": false,
  "contactEmail": "...", "contactPhone": "..."
}
```

- `vsicCodes`: mã ngành cấp 4, tra qua `GET /api/v1/business-registration/vsic?q=`.
  **⚠ Catalog chỉ có ~110/~730 mã [G3]** — mã không có trong catalog sẽ báo lỗi validate.
- `amendmentTypes` chỉ dùng cho case Amendment — giá trị hợp lệ:
  `name | address | industry | capital | legal_rep | members | legal_form`.
- `charterCapital`: bỏ trống/0 cho HKD (validate fail nếu >0).
- `declaredNoBeneficialOwner`: khai "không có chủ sở hữu lợi" — khi `true` không cần member CSHL.

## 4. Flow điển hình — đăng ký mới

1. **Tạo case** (wizard) → status `Draft`, có alias mail.
2. **Profile**: điền JSON → Lưu → sửa hết lỗi validate (màu vàng).
3. **Members**: thêm thành viên theo yêu cầu loại hình (bảng §1).
4. **Docs**: upload giấy tờ lên R2 (`images/upload?folder=bizreg`) → đính kèm với `docKind` đúng →
   chạy **OCR** cho `cccd_front` → đối chiếu `ExtractedJson` với ảnh → **Verify**.
5. Transition `Draft → CollectingDocs` → (đủ điều kiện) `→ DocsReady`.
   Gate `DocsReady`: profile valid + đủ `RequiredDocs` + docs đã verify.
6. **Dossier** → "Sinh bộ hồ sơ" → kiểm tra pack → transition `→ PackGenerated`.
7. In từng văn bản: `GET cases/{id}/pack/{docId}/print` (A4, kèm watermark nếu mẫu chưa review) →
   ký → nộp cổng/UBND xã → transition `→ ReadyToSubmit → OwnerSubmitted`.
   - **Nộp qua cổng ĐKKD:** nút **"Xuất cổng ĐKKD"** (cùng tab Dossier) → file JSON → bookmarklet
     `portal-fill` điền form cổng — hướng dẫn đầy đủ: `docs/guides/portal-fill-autofill-guide.md`
     (DN `dangkyquamang` · HTX `htx.dkkd.gov.vn` multi-page · HKD chưa mở).
8. **Chờ mail cơ quan** (tab mails) hoặc cập nhật tay:
   - Bị yêu cầu bổ sung → `SupplementRequested` → sửa profile/docs → sinh pack mới → vòng lại.
9. Cấp GCN → tab **postissue** (§6).

## 5. Mail lane (BR-5)

### Nguyên lý

- Mỗi case có alias riêng dạng `dkkd.vanan+brc{8hex}@gmail.com` (8 hex đầu của case Id) —
  hiện ở header trang chi tiết + cột alias trong danh sách + alert trong tab mails.
- Khi điền thông tin trên cổng dangkykinhdoanh.gov.vn, **khai email nhận thông báo = alias này**
  (hoặc CC). Mail về Gmail → worker IMAP poll (mặc định 120s) → parse → match case → lưu.
- **Thông báo mail mới:** danh sách case poll `mails/pending-summary` mỗi 60s —
  banner vàng "📬 N mail chờ xác nhận" (kèm số mail chưa gán case) + badge 📬 trên từng
  dòng case có mail Pending. Không có push — staff mở trang danh sách là thấy.

### Matching (theo thứ tự)

1. Token `brc{8hex}` trong địa chỉ To/Cc → confidence **1.0**.
2. `PortalDossierRef` (mã hồ sơ trên cổng) trong subject/body → **0.7**.
3. MST trong body → ghi `IssuedTaxCode` gợi ý.
4. Không match → vào queue `mails/unmatched` (hiện chỉ có API, chưa có UI duyệt).

### Tab mails — xử lý từng mail

| Cột | Ý nghĩa |
|---|---|
| Loại | `receipt` (biên nhận) · `supplement` (yêu cầu bổ sung — badge vàng) · `issued` (xanh) · `rejected` (đỏ) · `other` |
| Độ tin | confidence % — thấp = cần đọc .eml gốc |
| +đính kèm | `AttachmentPending` — mail có file đính kèm nhưng bytes **chưa extract** (mở .eml trên R2 `bizreg/mail/` để xem) |
| Trạng thái | `Pending` → chờ xử lý · `Applied` / `Dismissed` → đã đóng |

- Mail `Pending` → chọn trạng thái đích trong dropdown (mặc định = `SuggestedStatus` của mail) →
  **Apply** (tạo transition `Source=mail:{id}`) hoặc **Bỏ qua**.
- **Không có auto-apply** (D14) — mọi thay đổi trạng thái case đều qua tay người.

### Classify hiện tại [G8]

Rules keyword từ văn bản chính thức (Mẫu 48 TT68, Giấy biên nhận), confidence cap **0.75**,
whitelist sender `@dangkykinhdoanh.gov.vn`/`@dkkd.gov.vn`/`@mpi.gov.vn` (+0.2).
Chưa verify trên mail thật — mail đầu tiên vào phải kiểm tra classify đúng chưa.

## 6. Hậu kỳ phát hành (tab postissue — BR-6)

### Khi status = `OwnerSubmitted`

Form **"Ghi nhận cấp GCN"**: nhập MST (bắt buộc) + URL GCN (tuỳ chọn) → "Ghi nhận đã cấp"
→ case → `Issued` + notify owner (badge BizReg).

### Khi status = `Issued`

- **Provision tenant mới**: chạy pipeline `OnboardUnverified → Verify → LinkTenant`
  (SourceSite `BRC-GCN`, creds owner `owner_{id8}`) — dùng cho đăng ký mới.
- **Link tenant**: nhập TenantId có sẵn → gắn — dùng cho HKD Case B (hộ đã có tenant từ trước).
- **Sync tenant**: đẩy thay đổi profile sang `Tenant.Settings` — dùng sau amendment được cấp.

### Checklist hậu kiểm → Completed

Items theo loại hình (hiển thị mã gốc trong UI):

| Mã | Nghĩa |
|---|---|
| `khac_dau` | Khắc dấu |
| `treo_bien` | Treo biển |
| `cks_token` | Đăng ký chữ ký số/token |
| `tk_ngan_hang` | Mở tài khoản ngân hàng |
| `khai_thue_dau` | Khai thuế ban đầu |
| `gop_von_90n` | Góp đủ vốn trong 90 ngày |
| `niem_yet_neu_du_dk` | Niêm yết nếu đủ ĐK (CP) |
| `dang_ky_mst` | Đăng ký MST (HKD) |

Tick từng item ("Xong") — chỉ tick khi `Issued`, idempotent. Nút **"Hoàn tất case"** chỉ mở
khi đủ tất cả → `Completed` (terminal).

## 7. Flow amendment

1. Wizard → kind `Amendment` → chọn loại hình → **bước 4 search + pick tenant gốc** → tạo.
2. Tab profile → "Nạp profile từ tenant" (điền sẵn tên/địa chỉ/MST) → tick `amendmentTypes` →
   sửa các trường thay đổi → Lưu.
3. Docs/members/dossier như flow mới (mẫu biên bản tự chọn theo loại hình: CSH/HĐT/ĐHCĐ/xã/HTX).
4. Sau `Issued` → **Sync tenant** để đẩy thay đổi sang `Tenant.Settings`.

## 8. Vận hành — SystemSettings + workers

| Key | Giá trị | Tác dụng |
|---|---|---|
| `BizReg.MailIngest.Enabled` | `true`/`false` | Bật/tắt poll IMAP — đọc lại **mỗi vòng**, không cần restart |
| `BizReg.MailIngest.Provider` | `gmail` (mặc định) | `brevo`/`cloudflare` = webhook `POST mail-inbound?token=` |
| `BizReg.MailIngest.Gmail.User` | `dkkd.vanan@gmail.com` | Tài khoản IMAP — cũng quyết định dạng alias |
| `BizReg.MailIngest.Gmail.AppPassword` | 16-char app password | **Secret** — không log, không commit |
| `BizReg.MailIngest.PollSeconds` | `120` | Chu kỳ poll, tối thiểu 15 |
| `BizReg.MailIngest.WebhookToken` | 32-hex | Mở endpoint `mail-inbound`; chưa set → 404 (closed by default) |
| `BizReg.Retention.Enabled` | `false` | `false` = retention worker chạy **dry-run** (chỉ log `would delete`); `true` = xóa thật doc+R2 của case Completed >90 ngày |

Templates mẫu văn bản: seed tự động lúc startup (`EnsureSeededAsync`) + endpoint tay
`POST /api/v1/business-registration/templates/seed` → `{added: n}` (idempotent).

Chi tiết ops seed/verify: `docs/AI/tasks/business_registration/ops_runbook.md`.

## 9. Giới hạn hiện tại (đọc trước khi vận hành)

- **[G3]** VSIC catalog ~110/~730 mã — ngành hiếm sẽ fail validate; cần bổ sung data.
- **[G8]** Mail classify chưa verify trên mail thật — mail đầu kiểm tra kỹ.
- **[G10]** HTX enforce ≥5 thành viên (khoản 7 Điều 4 Luật HTX 17/2023/QH15, hiệu lực 01/07/2024) — đã verify trong QC 2027-01-02.
- **Attachments**: mail đính kèm chỉ flag `AttachmentPending` — mở `.eml` trên R2 xử lý tay.
- **Unmatched mail**: chưa có UI — query `GET /api/v1/business-registration/mails/unmatched`,
  gán qua `POST mails/{id}/assign` (body `{caseId}`).
- **Retention**: đang dry-run — bật `Retention.Enabled=true` chỉ sau khi review log.
- **API auth**: toàn bộ endpoint yêu cầu JWT policy `SystemAdmin`; riêng `mail-inbound` là
  `AllowAnonymous` + token query.
- **BR-9 portal-fill**: selector map `docs/portal-maps/` (dn ✅, htx ✅, hkd ⏳). Script fill
  không bấm Lưu/Nộp — luôn nhắc khách verify bằng mắt trước nộp. HKD chưa survey được
  (`hokinhdoanh.dkkd.gov.vn` cần session VNeID).
