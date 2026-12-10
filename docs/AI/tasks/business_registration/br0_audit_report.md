# BR-0 AUDIT REPORT — Business Registration Automation

> **Ngày:** 2026-12-08 · **Mode:** REVIEW_ONLY (không sửa code)
> **Kết quả:** mọi giả định tái dùng chính = VERIFIED; 4 corrections phát hiện (§3)

## 1. EVIDENCE MATRIX

### A. DocumentTemplate pipeline — REUSE ĐƯỢC ✅

| # | Evidence | Kết luận |
|---|---|---|
| A1 | `DocumentKind` = {DieuLe=1, NghiQuyet=2, QuyetDinh=3, BienBan=4, HopDong=5}; `HtxSector` bắt buộc Common khi không có annex — `DocumentTemplates.cs:10-26, 62-65` | Thêm enum values ĐKDN (Domain change — gói vào Q1). `Sector=Common` cho mọi mẫu ĐKDN |
| A2 | DbSets trên `VanAnDbContext` PG (`VanAnDbContext.cs:208-209`); `ShopERPDbContext` khai DbSet nhưng `modelBuilder.Ignore` (`ShopERPDbContext.cs:186-187,449-450`); `DocumentTemplateService` đăng ký trong `2_Gateway/Program.cs:1407`, dùng `IgnoreQueryFilters` (admin surface, `DocumentTemplateService.cs:14-15,29-40`) | Pipeline là **PG-only, Gateway host** — dossier render nằm phía Gateway; console UI gọi API Gateway (giống `/admin/tenants`) |
| A3 | `GeneratedDocument.SourceRef` maxLen 100, index `(TenantId,GeneratedAt)` — KHÔNG index SourceRef (`DocumentTemplateConfiguration.cs:30-43`) | Query pack theo SourceRef được (volume nhỏ, seq-scan OK); `TenantId` required → dùng tenant của case |
| A4 | `TemplateParamFiller.Render` thay `[P.x]` bằng chuỗi (`DocumentTemplates.cs:170-175`) | Bảng thành viên động = inject markdown-table string vào 1 param — ĐỦ, không cần mở rộng renderer. HTML render: **KHÔNG có Markdig** trong `Directory.Packages.props` → mini renderer internal hoặc dep mới (xem §3-C4) |

### B. OCR — mở rộng kind được ✅

| # | Evidence | Kết luận |
|---|---|---|
| B1 | `GeminiOcrProvider` có `Dictionary<OcrAssistKind,string> Prompts` (`GeminiOcrProvider.cs:17,46`) | Thêm `Cccd` = 1 enum value + 1 prompt entry + 1 case trong `OcrAssistController.TryParseKind` (line 46-55) + `AllowedKinds`/`kind` nếu cần |
| B2 | `POST /api/v1/ocr-assist` — **AllowAnonymous** + rate-limit `ocr-assist` (`OcrAssistController.cs:20-22`) | Sysadmin console gọi được; không cần endpoint riêng |
| B3 | Không log PII: service chỉ log kind/status (`OcrAssistService.cs:46,67`); URL chỉ fetch `AllowedUrlHost` HTTPS (`:91-99`) | CCCD ảnh qua R2 presigned — cùng trust boundary; `AllowedUrlHost` prod = R2 host (verify env khi deploy) |

### C. Upload giấy tờ — TÁI DÙNG ĐƯỢC, có giới hạn ⚠️

| # | Evidence | Kết luận |
|---|---|---|
| C1 | `POST /api/v1/images/upload`: AllowAnonymous, rate-limit `image-upload`, **chỉ jpg/jpeg/png/webp ≤5MB**, `folder` free-form, `kind` chỉ cho folder `onboarding`, trả `Key`+presigned Url (`ImageUploadController.cs:28-99`) | `folder=bizreg` dùng được NGAY (kind=null → key `bizreg/{guid}.ext`). **KHÔNG hỗ trợ PDF** — scan PDF phải chụp ảnh |
| C2 | `AttachmentService` dùng `IAccountingDbContext` (accounting chain — `AttachmentService.cs:24`) | Không tái dùng cho case docs (khác chuỗi dữ liệu); CaseDocument entity riêng đúng thiết kế |

### D. Post-issuance reuse — ĐƯỢC, kèm lưu ý ✅

| # | Evidence | Kết luận |
|---|---|---|
| D1 | `OnboardUnverifiedAsync` — `SourceUrl` bắt buộc trừ khi `SourceSite` bắt đầu `"OCR-"` (`TenantOnboardingService.cs:150-154`) | `SourceSite="BRC-GCN"` + `SourceUrl="brc://case/{id}"` hợp lệ |
| D2 | Dedup MST = `MarkPotentialDuplicateOf` soft flag (`:184-197`); `Tenant.Verify()` **throw khi PotentialDuplicateOf set** (`Tenant.cs:269-275`) | Issued MST trùng tenant cũ → verify bị chặn → resolve qua tab Duplicates hiện có — hành vi đúng, không cần code thêm |
| D3 | `VerifyTenantRequest`: creds sysadmin/service truyền vào (OCR wizard auto-gen password hiện-1-lần — `TenantOcrOnboardingService.cs:128-129,187`) | Reuse auto-gen pattern |
| D4 | `Tenant.ChangeBusinessType(newType, hkdGroup, reason)` (`Tenant.cs:554`); `WithTaxCode`/`WithAddress`/`UpdateProfile` có sẵn (`TenantSettings.cs:139-143`) | Amendment sync đủ primitive |

### E. Tenancy & audit — 1 CORRECTION ⚠️

| # | Evidence | Kết luận |
|---|---|---|
| E1 | Pseudo-tenant tồn tại: `ConciergeController.PlatformTenantId = 00000000-0000-0000-0000-00000000c1e1` — nhưng **`internal static` trong controller** (`ConciergeController.cs:53`). Khác với `PlatformAccountingTenantId` (SystemSetting key, accounting chain — `OrderService.cs:726-744`) | Case dùng `…c1e1`; cần **đưa constant ra `1_Shared/Domain/Common/`** (move nhỏ, không phải logic change) |
| E2 | `IAuditTrailService` = typed methods (`LogCreate/UpdateAsync` + `AuditableEntityType` enum 18 giá trị — `AuditLog.cs:31-50`) và **"Returns null when audit toggle is OFF"** (`IAuditTrailService.cs:15-16`) | **CORRECTION:** timeline pháp lý không thể phụ thuộc toggle → cần child entity `CaseStatusHistory` luôn-ghi; AuditTrail chỉ bổ sung (nếu dùng → thêm enum value `BusinessRegistrationCase=19`, Domain change, gói Q1) |

### F. Registry pattern — mirror được ✅

`VoucherTypeRegistry.Register(def, strategy, intents)` + scoped DI khởi tạo inline `new` + `Register` trong `5_WebApps/ShopERP/Program.cs:296-330` (`VoucherFramework.cs:46-75`). → `RegistrationProcedureRegistry` tương tự, wire ở `2_Gateway/Program.cs` (service chạy Gateway side).

### G. Admin/UI patterns ✅

`/tenants/paged` server-side paging + filter + export CSV đã có (đợt-2/3, `project_state.md`); `ImageUploadService` client có sẵn; `MintSystemAdminTokenAsync` pattern cho admin call.

### H. Notify + metering ✅

`BrevoEmailService`/`CompositeNotificationService` sẵn; eSMS prod `not-configured` → email-first. Metering code = string tự do + rate card trong `8_Metering/vanan-metering` (`feature.ocr` precedent — `TenantOcrOnboardingService.cs:158`).

### I. Data seeds ⚠️ 2 việc thật

| # | Tình trạng |
|---|---|
| I1 | `IndustrySector` enum tồn tại nhưng là sector thô (F&B/…), KHÔNG phải VSIC cấp 4 → cần data mã cấp 4 (~730 mã, QĐ 27/2018) + ~227 ngành có điều kiện (Phụ lục IV LĐT 2020, cập nhật). **Nguồn data phải nhập/compile — công việc data-entry, không phải code** |
| I2 | Mẫu biểu NĐ 168/2025 (Phụ lục I/II) + điều lệ mẫu — `BodyMarkdown` phải soạn + **review pháp lý** trước deploy (SRS NFR đã ghi) |

## 2. GIẢI QUYẾT [G#] + Q#

| Item | Kết quả |
|---|---|
| [G1] case không cần account khách | ✅ giữ |
| [G2] HTML in-sẵn, không dep PDF | ✅ giữ — Markdig chưa có, mini renderer nội bộ cho subset markdown mẫu dùng |
| [G3] VSIC json resource | ✅ giữ — data source cần nhập (I1) |
| [G4] retention Completed+90d | ✅ giữ — background job cleanup R2 |
| [G5] case không ShopInstance | ✅ giữ — PG-only entities |
| [G6] trạng thái nộp = sysadmin nhập | ✅ giữ |
| [G7] TenantId = pseudo c1e1 | ✅ verified — constant cần extract ra shared |
| Q1 Domain approval | ⏳ chờ user — giờ bao gồm: aggregate mới + `DocumentKind` values + `AuditableEntityType.BusinessRegistrationCase` + `CaseStatusHistory` |
| Q2 HTML đủ | ✅ chốt theo audit A4 |
| Q3 VSIC json | ✅ chốt |
| Q4 mẫu ủy quyền sinh sẵn linh hoạt | ✅ |
| Q5 billing ngoài scope | ✅ |

## 3. CORRECTIONS (SRS cần sửa)

| # | SRS gốc | Sửa thành |
|---|---|---|
| C1 | "Timeline/audit dùng AuditTrailService, không entity riêng" | Audit toggle-OFF mất log → **`CaseStatusHistory` child entity append-only** (CaseId, FromStatus, ToStatus, ByUserId, At, Note); AuditTrail chỉ bổ sung khi ON |
| C2 | (implicit) dossier render bất kỳ đâu | Dossier pipeline = **Gateway PG host** (`DocumentTemplateService` DI ở Gateway); console UI gọi Gateway API |
| C3 | upload "giấy tờ" | Chỉ **ảnh ≤5MB** (jpg/png/webp) — scan PDF không hỗ trợ; kind dùng `folder=bizreg` |
| C4 | — | `PlatformTenantId` extract ra `Domain/Common/` (constant move nhỏ); entities khai DbSet `IVanAnDbContext` + `Ignore` trong `ShopERPDbContext` (precedent `TenantClaimRequest` lines 449-487) |

## 4. DOMAIN CHANGE BUNDLE (Gate 5 — Q1)

Một gói duyệt gồm: ① aggregate `BusinessRegistrationAggregate` (Case + CaseMember + CaseDocument + **CaseStatusHistory**) ② `DocumentKind +=` giá trị mẫu ĐKDN ③ `AuditableEntityType.BusinessRegistrationCase` ④ `OcrAssistKind.Cccd` (enum trong CoreHub DTO — không Domain, liệt kê cho rõ).

## 5. KẾT LUẬN

Kiến trúc SRS khả thi trên codebase hiện có — 90% tái dùng. Điểm làm việc thật: entity+migration, registry+strategies, OCR prompt CCCD, bộ mẫu markdown pháp lý (cần data + review pháp chế), VSIC data, UI console. **Chờ user duyệt SRS đã sửa + Q1 → viết task cards chi tiết BR-1..**

---

## POST-AUDIT DELTA (2026-12-09)

| Thay đổi | Chi tiết |
|---|---|
| Scope mở rộng | User chốt thêm **HKD** (cấp xã, Mẫu 01 TT68) + **HTX** (NĐ 295/2026 — [G10] cần legal verify) vào scope — `LegalForm` enum +2 values, +6 mẫu `HKD_*`/`HTX_*`, +2 strategies |
| `INotificationCenterService` verify ✅ | `3_CoreHub/Services/INotificationCenterService.cs` + `NotificationCategory.Payment=9` (`Domain.cs:1425`) — source update payment gateway chứng minh service hoạt động; dùng cho console badge/notify (thêm `BizReg` category vào Q1 bundle) |
| `IMeteringClient.GetWalletAsync` mới | Wallet gate pattern (fail-open khi metering null) — tái dùng được nếu sau này BizReg cần chặn theo ví phí nền tảng |
| Mail source chốt | Gmail IMAP **primary** + Brevo + Cloudflare — `IRegistrationMailSource` toggle SystemSetting (SRS §3.10) |
| SRS v2.0 tham chiếu | `SRS_VanAn_Business_Formation_Compliance_v2.0.md` (1457 dòng, cover HKD/SME/HTX + compliance lifecycle) — user chốt **chỉ làm tài liệu tham chiếu**, v1.0 vẫn là baseline thực thi |
