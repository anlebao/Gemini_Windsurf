# Task BR-4: SYSADMIN CONSOLE UI — /admin/business-registration

> **SRS:** §3.8 · **Master plan:** phase BR-4 · **Mode:** IMPLEMENT · **Phụ thuộc:** BR-3
> **Audit evidence:** G (admin patterns: `/tenants/paged`, `MintSystemAdminTokenAsync`, `ImageUploadService`)
> **UI Platform:** BẮT BUỘC components (`VanACard`/`VanATable`/`VanAForm`...) — Hard Stop nếu bypass

## 1. OBJECTIVE

Console sysadmin trong ShopERP quản lý toàn bộ case lifecycle: danh sách → detail (profile → docs OCR → members → dossier → status → guide → post-issuance).

## 2. CHECKLIST

### 2.1 Pages

| Route | Nội dung |
|---|---|
| `/admin/business-registration` | Case list: server-side paged + filter status/kind/legalForm + search tên DN/MST + badge `OwnerSubmitted >7d chưa Issued` (vàng) — pattern `/admin/tenants` |
| `/admin/business-registration/new` | Wizard: Kind → LegalForm → SubmissionMode → strategy auto → checklist động preview |
| `/admin/business-registration/{id}` | Detail tabs: **Profile** (form structured → ProfileJson) · **Docs** (upload ảnh → `images/upload?folder=bizreg` → OCR Cccd → extract preview → verify toggle) · **Members** (grid + CSHL flag + HTX/HKD rules hint) · **Dossier** (generate-pack → list GeneratedDocument → preview/print) · **Status** (transition buttons guard theo matrix + history timeline) · **Guide** (submission guide render) · **Mails** (mail log + MailSuggestion confirm/dismiss — wire sẵn, BR-5 có data) |

### 2.2 Client wiring (audit G)

- ApiClient pattern `MintSystemAdminTokenAsync` gọi Gateway `/api/v1/business-registration/*`.
- Upload: `ImageUploadService` sẵn có — `folder=bizreg` trả Key → POST `.../docs`.
- OCR: gọi `POST /api/v1/ocr-assist` (AllowAnonymous + rate-limit — audit B2) hoặc qua case endpoint proxy.
- Notification badge: `INotificationCenterService` (pseudo-tenant) → bell component đã có từ payment feature.
- SystemSetting card "Nguồn mail" trong trang settings admin — hiển thị provider + trạng thái ingest (toggle thật ở BR-5; BR-4 chỉ hiển thị read-only nếu BR-5 chưa xong).

### 2.3 UX rules

- OCR extract = **preview có nút "Áp dụng"** — không auto-fill (FR-03).
- MissingParams: khi generate-pack fail → hiện list key thiếu, link tới field.
- Timeline tab: render `CaseStatusHistory` + badge source `mail:`.

## 3. TESTS

- **bUnit:** list filter/paging; wizard flow; docs upload+verify flow; transition buttons enable/disable theo status.
- **E2E (Gate 4 — BẮT BUỘC cho UI layout mới):** spec `6_Testing/e2e-tests/` — create case → upload → generate → transitions. Playwright chỉ chạy sau khi build xanh + IMPLEMENT xong (Playwright Isolation).

## 4. STOP RULES

- KHÔNG custom HTML/CSS khi component UI Platform có sẵn; data-testid cho mọi action chính.
- Business logic KHÔNG trong page — mọi mutation qua API Gateway.
- KHÔNG mở route public/tenant — SystemAdmin only.
