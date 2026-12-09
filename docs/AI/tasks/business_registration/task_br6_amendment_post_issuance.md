# Task BR-6: AMENDMENT + POST-ISSUANCE — Sync tenant, hậu kiểm, notify

> **SRS:** §3.7, FR-11..FR-16 · **Master plan:** phase BR-6 · **Mode:** IMPLEMENT · **Phụ thuộc:** BR-5
> **Audit evidence:** D1–D4 (onboarding reuse, dedup MST), H (notify/metering)

> **Status: DONE (code mới nhất — xem git log)** — 12/12 tests, tổng 110/110 bizreg tests. Còn lại: retention job dry-run → confirm rồi bật `BizReg.Retention.Enabled`; Brevo email notify (chỉ badge); eSMS flag sau.

## 1. OBJECTIVE

Đóng vòng: ① Amendment cases (prefill từ tenant → biên bản phù hợp → sau Issued sync `Tenant.Settings`/`ChangeBusinessType`) ② Post-issuance (GCN → OCR → tạo/link tenant) ③ checklist hậu kiểm động ④ notify.

## 2. CHECKLIST

### 2.1 Amendment (SRS §3.7, FR-13)

- `Kind=Amendment` + `LinkedTenantId` + `AmendmentType[]` (đổi tên/địa chỉ/ngành/vốn/ĐDPL/thành viên).
- Prefill profile từ `Tenant.Settings` (`LegalForm`/`CharterCapital`/`BusinessField` — audit D4) + members hiện có nếu trước đó có case.
- Strategy chọn biên bản theo LegalForm + loại thay đổi (HĐTV / ĐHĐCĐ / quyết định CSH / HKD: đơn thay đổi cấp xã).
- Sau `Issued`: `PostIssuanceService.SyncTenantFromCase` → `WithTaxCode`/`WithAddress`/`UpdateProfile` + `ChangeBusinessType` nếu đổi loại hình (audit D4 — reason param + event sẵn). **MST đổi → MST mới.**

### 2.2 Post-issuance new registration (FR-11, audit D1–D3)

- `POST .../cases/{id}/issued`: upload ảnh GCN → `OcrAssistKind.Gpdk` → MST + tên chính thức → `IssuedTaxCode`/`IssuedAt`.
- Flow tạo tenant: `OnboardUnverifiedAsync` với `SourceSite="BRC-GCN"` + `SourceUrl="brc://case/{id}"` (audit D1) → `VerifyAsync` + auto-gen owner creds (audit D3 precedent `TenantOcrOnboardingService.cs:128-129,187`).
- Dedup: MST trùng tenant → `MarkPotentialDuplicateOf` → `Verify()` throw → resolve tab Duplicates sẵn có (audit D2 — đúng hành vi, không code thêm).
- HKD: post-issuance link tenant `unregistered` Case B sẵn có (MST do cơ quan thuế cấp — nhập/OCR từ thông báo MST).
- `LinkedTenantId` set → case TenantId chuyển từ pseudo sang tenant thật.

### 2.3 Checklist hậu kiểm (FR-12)

`PostIssueChecklist` per strategy (definition đã có BR-2): dấu · treo biển · CKS+token · TK NH + thông báo thuế · HĐĐT (cảnh báo máy tính tiền nếu bán lẻ/F&B) · khai thuế ban đầu · vốn góp đủ 90 ngày (deadline từ `IssuedAt`) · HKD: khai thuế HKD/TT152 · HTX: ĐK tài khoản + bộ sổ HTX.
- Checklist = JSON items trong case hoặc bảng con nhẹ — tick trên console; `Completed` khi hết required items.

### 2.4 Notify (FR-16, audit H)

- `INotificationCenterService.CreateForOwnerAsync` (pseudo-tenant — category `BizReg` đã thêm BR-1) cho badge console.
- Brevo email → sysadmin handler + khách (nếu profile có email) khi ReadyToSubmit/Issued/SupplementRequested. eSMS flag sau (prod key chưa config).

### 2.5 Retention job [G4]

Background job: case `Completed` +90d → xóa CaseDocument rows + R2 keys (ảnh giấy tờ/CCCD); giữ `CccdNumber` trong member (cần cho amendment sau).

## 3. TDD

| Batch | Cases |
|---|---|
| Amendment | prefill đúng từ tenant; sau Issued → Settings sync đúng field; ChangeBusinessType event bắn |
| Post-issuance | issued → onboard call đúng params; MST trùng → potential-duplicate path; HKD link unregistered tenant |
| Checklist | Completed chỉ khi required items xong; deadline 90d tính từ IssuedAt |
| Retention | job xóa đúng doc cũ, giữ doc case chưa Completed |

## 4. STOP RULES

- `OnboardUnverifiedAsync`/`VerifyAsync` dùng signature hiện có — KHÔNG sửa service onboarding; thiếu param → báo user.
- MST đổi trên tenant Active: kiểm tra guard `WithTaxCode` trước — nếu guard chặn → báo user, không bypass.
- Retention job = xóa dữ liệu — dry-run log trước, confirm rồi mới bật destructive.
