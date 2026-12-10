# SRS — BUSINESS REGISTRATION AUTOMATION (Dịch vụ đăng ký/điều chỉnh ĐKDN) v1.0

> **Ngày:** 2026-12-08 · **Trạng thái:** DRAFT v1.0 — chờ user duyệt (Step 4 `newfeaturebuild.md`)
> **Nguồn:** Review codebase 2026-12-08 + user chốt 3 câu hỏi:
> - Phục vụ: **(b) đội dịch vụ của anh làm hộ** — sysadmin console, KHÔNG phải self-serve B2C
> - Nộp hồ sơ: **chủ hộ tự nộp** — hệ thống chỉ sinh hồ sơ hoàn chỉnh + hướng dẫn (Guided Submission)
> - Phạm vi: **mọi loại hình nội địa** — TNHH 1TV · TNHH 2TV+ · CP · DNTN · **HKD** · **HTX** (mở rộng 2026-12-09)
> **Pháp lý nền:** Luật Doanh nghiệp 76/2025/QH15 · NĐ 168/2025/NĐ-CP · NĐ 296/2026/NĐ-CP · TT 68/2025/TT-BTC (biểu mẫu HKD/DN) · Luật HTX 2023 · NĐ 295/2026/NĐ-CP (đăng ký HTX — [G10] verify)
> **Tài liệu tham chiếu:** `SRS_VanAn_Business_Formation_Compliance_v2.0.md` — bản rộng hơn (intake→compliance lifecycle), KHÔNG phải baseline thực thi; SRS này là chuẩn cho pipeline BR-0..BR-7
> **Nguyên tắc:** những điều chưa rõ → giả định kịch bản ĐƠN GIẢN NHẤT (đánh dấu **[G#]**)

---

## 1. BỐI CẢNH & MỤC TIÊU

### 1.1 Bài toán

Đội dịch vụ nhận làm hộ thủ tục đăng ký kinh doanh cho khách. Hiện tại: thu giấy tờ thủ công → soạn hồ sơ thủ công (giấy đề nghị, điều lệ, DS thành viên, BCSHL) → giao khách tự nộp trên cổng quốc gia → theo dõi bằng Excel/chat → khi có GPKD lại nhập tay vào Vạn An để tạo tenant.

**Mục tiêu:** biến quy trình trên thành case pipeline tự động — sysadmin chỉ (1) tạo case, (2) upload giấy tờ khách gửi, (3) review dữ liệu OCR, (4) bấm "Sinh bộ hồ sơ", (5) giao gói cho khách, (6) nhập kết quả. Mọi soạn thảo/kiểm tra/hậu kiểm đều do hệ thống.

**Mô hình tự động đạt được:** khách chỉ cần **gửi giấy tờ + ký/xác thực VNeID đúng 1 lần khi nộp**. Đây là mức tự động cao nhất khả thi — xem §2.2.

### 1.2 Hiện trạng codebase (đã verify 2026-12-08)

| Thành phần | Tái dùng | Ghi chú |
|---|---|---|
| `DocumentTemplate` + `GeneratedDocument` + `TemplateParamFiller` (DocumentAggregate) | ✅ **Engine sinh văn bản** — BodyMarkdown + placeholder `[P.x]` + ParamSchemaJson required-check + versioned + snapshot SHA256 append-only | Đang phục vụ HTX (DocumentKind: DieuLe/NghiQuyet/QuyetDinh/BienBan/HopDong; Sector Common/TradeService/...). Mở rộng DocumentKind + reuse render pipeline |
| `DocumentTemplateService` (RenderAsync→GeneratedDocument, ResolveAsync versioned, ListPlatformAsync) | ✅ 100% — platform templates (IsPlatformDefault, TenantId=Empty) | Mẫu ĐKDN là platform-level, giống hệt mẫu HTX platform |
| `OcrAssistService` + Gemini/Vision providers | ✅ — `OcrAssistKind` enum cần thêm `Cccd` (và có thể `LeaseContract`, `GpdkNew` reuse `Gpdk`) | SSRF-safe (AllowedUrlHost), không log PII — đúng chuẩn cho CCCD |
| `POST /api/v1/images/upload` → R2 | ✅ — lưu R2 key trong case | CCCD/hợp đồng thuê/GPKD đều là ảnh/scan |
| `TenantClaimRequest` (claim queue pattern) | ✅ tham chiếu — entity có `GpkdImageUrl`, lifecycle Submitted→Approved/Rejected | Case engine mở rộng ý tưởng này lên full lifecycle |
| `OnboardUnverifiedAsync` + `VerifyAsync` | ✅ — post-issuance: GPKD cấp → tạo/activate tenant | Đóng vòng vào hệ sinh thái |
| `Tenant.ChangeBusinessType` + `TenantSettings.LegalForm/BusinessField/CharterCapital` | ✅ — đã có sẵn field cho DN profile! | Amendment → sync ngược vào Tenant |
| `VoucherTypeRegistry` + `IVoucherPostingStrategy` pattern | ✅ **mirror nguyên mẫu** → `RegistrationProcedureRegistry` + `IRegistrationProcedureStrategy` | Mỗi thủ tục = 1 definition + 1 strategy: checklist giấy tờ + bộ mẫu + rules validate. Cấm copy-paste form (giống Task PH) |
| `AuditTrailService`/`AuditLogQueue` | ⚠️ — toggle OFF → mất log; timeline chính = `CaseStatusHistory` entity riêng luôn-ghi | Audit chỉ bổ sung (SourceRef `BRC:{caseId}`) |
| `BrevoEmailService`, `EsmsNotificationService`, `CompositeNotificationService` | ✅ — báo tiến độ case cho sysadmin/khách | eSMS cần key prod (đang `not-configured` — flag) |
| `INotificationCenterService` + `NotificationCategory` (Domain.cs:1416 — mới verify 2026-12-09, có `CreateForOwnerAsync` + dedupe ReferenceType/RefId) | ✅ — badge/bell trong console cho MailSuggestion + status changes | Owner-scoped theo tenant → dùng platform pseudo-tenant cho case chưa link; thêm `NotificationCategory.BizReg` (gói vào Q1) |
| Metering `feature.ocr` pattern | ✅ — `feature.bizreg.dossier` per-pack ingest, MeterOnly | Tenant chưa có ví → KHÔNG deny guard |
| Platform pseudo-tenant `00000000-...-c1e1` | ✅ precedent (concierge metering) — case chưa gắn tenant dùng làm TenantId | Tránh domain change về IMustHaveTenant |
| `ITenantSearchService` + dedup MST pipeline | ✅ — check trùng MST/tên nội bộ trước khi sinh hồ sơ | Tra cứu tên trên cổng quốc gia = thao tác thủ công của sysadmin (không API) |

### 1.3 Gap

- Không có case management cho hồ sơ pháp lý (chỉ có claim = 1 chiều).
- Không có danh mục VSIC + ngành có điều kiện.
- Không có bộ mẫu ĐKDN (Điều lệ công ty, Giấy đề nghị, DS thành viên/CSHL, ủy quyền, biên bản họp thay đổi).
- OCR chưa nhận CCCD.
- Không có cầu nối "GPKD được cấp → tenant hệ thống".

---

## 2. PHẠM VI & RÀNG BUỘC PHÁP LÝ

### 2.1 Trong phạm vi

| # | Thủ tục | Loại hình | Ghi chú |
|---|---|---|---|
| S1 | **Đăng ký thành lập mới — doanh nghiệp** | TNHH 1TV · TNHH 2TV+ · Cổ phần · DNTN | Nộp cơ quan ĐKKD cấp tỉnh |
| S1b | **Đăng ký thành lập mới — HKD** | Hộ kinh doanh | Cơ quan đăng ký kinh doanh **cấp xã** (UBND xã/phường); Mẫu 01 TT 68/2025 — không điều lệ, không CSHL |
| S1c | **Đăng ký thành lập mới — HTX** | HTX · Liên hiệp HTX | Luật HTX 2023 + NĐ 295/2026 [G10]; ≥7 thành viên; hồ sơ riêng (điều lệ HTX + chương trình hoạt động + biên bản họp thành lập) |
| S2 | **Đăng ký thay đổi nội dung ĐKDN/ĐKHKD/ĐKHTX** | cùng các loại trên | Đổi tên/trụ sở/ngành/vốn/ĐDPL/thành viên — Thông báo thay đổi + biên bản/NQĐ; HKD thay đổi nộp cấp xã |

### 2.2 Ngoài phạm vi (ghi rõ — tránh scope creep)

| # | Ngoài scope | Lý do |
|---|---|---|
| X1 | **Nộp hồ sơ trực tiếp lên dangkykinhdoanh.gov.vn bằng hệ thống** | Không có public API; NĐ 296/2026 bắt buộc **xác thực điện tử VNeID của người nộp** — bước pháp lý không thể bỏ người. MVP = Guided Submission (xuất bộ hồ sơ + checklist + hướng dẫn). Spike RPA đánh giá riêng (BR-P4) — chỉ làm nếu P0–P3 ổn định và user duyệt. |
| X2 | Giấy phép con (PCCC, ATTP, ANTT, chứng chỉ hành nghề...) | Chỉ **cảnh báo** ngành có điều kiện trong dossier; không sinh hồ sơ phép con. |
| X3 | Thanh toán/phí dịch vụ | Metering chỉ ghi usage; chưa làm billing flow. |
| X4 | Tạm ngừng/chấm dứt/giải thể/chia tách · chi nhánh/VPĐD/địa điểm KD | Procedure types sau — registry cho phép mở rộng. |
| X5 | Đầu tư nước ngoài (IRC/ERC nhà đầu tư NN) | Workflow chuyên viên, không tự suy diễn. |

### 2.3 Ràng buộc pháp lý tác động thiết kế

1. **VNeID bắt buộc ở bước nộp** (NĐ 296/2026): UX tốt nhất = "bộ hồ sơ in/ký sẵn + checklist 3 phút + deep-link cổng" → chủ hộ chỉ xác thực và nộp. Case status `ReadyToSubmit` chờ chủ hộ báo kết quả.
2. **CSHL bắt buộc kê khai** (Luật 76/2025 + NĐ 168): cá nhân ≥25% vốn/cổ phần có quyền biểu quyết hoặc có quyền chi phối → validation domain: nếu không member nào ≥25% thì bắt buộc khai "cá nhân chi phối" (thường = ĐDPL).
3. **Vốn điều lệ**: cam kết góp đủ 90 ngày → hệ thống sinh nhắc hạn trong checklist hậu kiểm.
4. **Ngành nghề**: mã cấp 4 VSIC (QĐ 27/2018/QĐ-TTg); ngành có điều kiện (Phụ lục IV Luật Đầu tư 2020) → cảnh báo bắt buộc hiển thị, không chặn.
5. **PII/CCCD**: Luật 91/2025 — lưu tối thiểu cần cho hồ sơ; precedent `CrawledPhone` (internal-only). Case documents = R2 presigned, TTL, xóa sau khi case `Completed` + N ngày [G4].
6. **Không yêu cầu chứng minh địa điểm** khi đăng ký DN (khác HKD) — checklist giấy tờ KHÔNG bắt hợp đồng thuê cho DN, chỉ gợi ý nếu trụ sở thuê.
7. **HKD — khác biệt pháp lý** (TT 68/2025, đăng ký **cấp xã**): không có điều lệ/BCSHL/vốn điều lệ; thành viên = cá nhân **cùng hộ gia đình** (đại diện = chủ hộ); hồ sơ = Giấy đề nghị Mẫu 01 + bản sao giấy tờ pháp lý cá nhân + biên bản họp thành viên hộ gia đình (nếu >1 người) + giấy ủy quyền chủ hộ (nếu ỦQ) + **văn bản về quyền sử dụng địa điểm** (khác DN!). MST HKD do cơ quan thuế cấp — post-issuance link về `unregistered` tenant HKD sẵn có (Case B onboarding).
8. **HTX — khác biệt pháp lý** (Luật HTX 2023 + NĐ 295/2026 [G10]): **≥7 thành viên** (HTXNN có riêng); đăng ký cơ quan ĐKKD **cấp tỉnh**; hồ sơ = giấy đề nghị + **dự thảo điều lệ** + DS thành viên + **chương trình dự kiến hoạt động** + biên bản họp thành lập + cam kết vốn góp. Synergy: `DocumentTemplate` đang phục vụ governance docs HTX (DieuLe/NghiQuyet...) — mẫu ĐKKD-HTX là codes mới `HTX_*` tách khỏi docs nội bộ.

---

## 3. KIẾN TRÚC ĐỀ XUẤT

### 3.1 Tổng quan

```
SysAdmin console (ShopERP /admin/business-registration/*)
        │
        ▼
2_Gateway: BusinessRegistrationCaseController (SystemAdmin Bearer)
        │
        ▼
3_CoreHub/Services/BusinessRegistration/
   ├─ RegistrationCaseService        — CRUD case + state machine transitions
   ├─ RegistrationProfileBuilder     — map giấy tờ OCR → profile có cấu trúc
   ├─ RegistrationProcedureRegistry  — registry thủ tục (mirror VoucherTypeRegistry)
   ├─ Strategies/                    — NewTnhh1Strategy, NewTnhh2Strategy, NewCpStrategy,
   │                                   NewDntnStrategy, NewHkdStrategy, NewHtxStrategy,
   │                                   AmendmentStrategy...
   ├─ DossierPackService             — chọn bộ mẫu → DocumentTemplateService.RenderAsync
   │                                   → pack HTML in-sẵn + checklist JSON
   ├─ VsicCatalog                    — mã cấp 4 + cờ ngành có điều kiện (seeded JSON/DB)
   └─ PostIssuanceService            — OCR GPKD cấp → upsert tenant → checklist hậu kiểm
        │
        ▼
1_Shared/Domain/Aggregates/BusinessRegistrationAggregate/  (MỚI — Gate 5)
   BusinessRegistrationCase (root) · CaseMember · CaseDocument · CaseStatusHistory (luôn-ghi)
```

### 3.2 Domain model đề xuất (Gate 5 — cần duyệt)

```csharp
public class BusinessRegistrationCase : AggregateRoot        // Single-Identity: Id = PK duy nhất
{
    public enum CaseKind    { NewRegistration = 0, Amendment = 1 }
    public enum LegalForm   { TnhhOneMember = 0, TnhhMultiMember = 1, JointStock = 2,
                              PrivateEnterprise = 3, HouseholdBusiness = 4, Cooperative = 5 }
    public enum CaseStatus  {
        Draft = 0,             // đang nhập profile
        CollectingDocs = 1,    // chờ giấy tờ
        DocsReady = 2,         // đủ checklist + OCR đã review
        PackGenerated = 3,     // đã sinh bộ hồ sơ
        ReadyToSubmit = 4,     // đã giao gói cho chủ hộ
        OwnerSubmitted = 5,    // chủ hộ báo đã nộp cổng
        SupplementRequested = 6,// cơ quan yêu cầu sửa đổi/bổ sung → quay lại CollectingDocs/PackGenerated
        Issued = 7,            // đã có GCNĐKDN
        Completed = 8,         // hậu kiểm xong (+ tenant linked nếu onboard)
        Withdrawn = 9,         // khách rút
        Rejected = 10          // cơ quan từ chối (khác Supplement — từ chối hẳn)
    }

    public CaseKind Kind; public LegalForm Form; public CaseStatus Status;
    public enum SubmissionMode { Service = 0, Owner = 1 }  // ai nộp: đội dịch vụ (có ủy quyền) / chủ hộ tự nộp
    public SubmissionMode SubMode;
    public string? CaseMailAlias;         // brc-{id8}@inbound.domain — per-case email (§3.9)
    public string? PortalDossierRef;      // mã hồ sơ cổng trả — match mail chính xác
    public Guid? LinkedTenantId;        // Amendment: tenant hiện có. New: null → set sau Issued
    public string ProfileJson;          // structured: tên DN dự kiến (3 phương án), trụ sở,
                                        // vốn điều lệ, VSIC codes[], ĐDPL, đại diện pháp luật...
    public string? DossierVersionNote;  // lý do regenerate
    public DateTime? SubmittedAt; public DateTime? IssuedAt;
    public string? IssuedTaxCode; public string? IssuedGcnUrl;   // kết quả
    public string? CloseReason;         // Withdrawn/Rejected reason
    // Guards: transition matrix; Completed terminal; Supplement loop giữ version history
}

public class CaseMember : BaseEntity          // child — thành viên góp vốn / cổ đông SL / CSHL
{
    public Guid CaseId;                        // FK → case
    public string FullName; public string CccdNumber;   // PII — minimize
    public string? Address; public decimal? CapitalShare; public decimal? SharePercent;
    public bool IsLegalRepresentative; public bool IsBeneficialOwner; // ≥25% hoặc chi phối
    public string? CccdFrontDocKey; public string? CccdBackDocKey;    // R2 keys
}

public class CaseDocument : BaseEntity        // giấy tờ intake + kết quả OCR
{
    public Guid CaseId;
    public string DocKind;    // "cccd_front"|"cccd_back"|"gpdk_old"|"gpdk_issued"|"lease"|"minutes"|"auth_letter"|"other"
    public string R2Key;      // presigned khi đọc
    public string? ExtractedJson;  // OCR structured fields
    public bool VerifiedByAdmin; public Guid? VerifiedBy; public DateTime? VerifiedAt;
}
```

- **Timeline:** `CaseStatusHistory` child entity append-only (CaseId, FromStatus, ToStatus, ByUserId, At, Note) — **luôn-ghi**; KHÔNG phụ thuộc `AuditTrailService` vì audit có toggle OFF → mất log (audit finding 2026-12-08). AuditTrail bổ sung khi ON (thêm `AuditableEntityType.BusinessRegistrationCase`).
- **Generated dossier:** `GeneratedDocument` (đã có) với `SourceRef = "BRC:{caseId}"` — snapshot append-only đúng chuẩn legal. Render chạy **Gateway host** (`DocumentTemplateService` DI ở `2_Gateway/Program.cs:1407`); entities PG-only pattern (DbSet trên `IVanAnDbContext` + `Ignore` trong `ShopERPDbContext` — precedent `TenantClaimRequest`).
- **TenantId:** BaseEntity.TenantId = `LinkedTenantId` nếu có, ngược lại **platform pseudo-tenant** `00000000-0000-0000-0000-00000000c1e1` (verified `ConciergeController.cs:53` — constant `internal`, cần extract ra `Domain/Common/`). Không phá IMustHaveTenant.
- **Upload giấy tờ:** ảnh jpg/png/webp ≤5MB qua `POST /api/v1/images/upload?folder=bizreg` (dùng ngay được); **PDF scan không hỗ trợ** — chụp ảnh.
- **DocumentKind:** enum hiện HTX-flavored (DieuLe..HopDong) → thêm values ĐKDN; `Sector=Common` (guard: non-Common bắt buộc ParentCode).
- **CaseMember.CCCD → PII:** chỉ lưu số (cần điền form), ảnh ở R2; retention xóa khi Completed+X ngày [G4].

### 3.3 Procedure Registry (mirror VoucherTypeRegistry)

```csharp
public record RegistrationProcedureDefinition(
    string Code,                 // "DN_NEW_TNHH1" | "DN_NEW_TNHH2" | "DN_NEW_CP" | "DN_NEW_DNTN"
                                 // | "HKD_NEW" | "HTX_NEW" | "*_AMEND_*" (per AmendmentType)
    CaseKind Kind, LegalForm Form,
    IReadOnlyList<string> RequiredDocKinds,      // checklist intake
    IReadOnlyList<string> DossierTemplateCodes,  // bộ mẫu cần render
    IReadOnlyList<string> PostIssueChecklist);   // hậu kiểm steps

public interface IRegistrationProcedureStrategy
{
    RegistrationProcedureDefinition Definition { get; }
    IReadOnlyList<string> ValidateProfile(JsonDocument profile, IReadOnlyList<CaseMember> members); // domain rules
    IReadOnlyDictionary<string,string> BuildTemplateParams(case);   // → DocumentTemplateService
    string BuildSubmissionGuide(case);            // markdown hướng dẫn nộp cho chủ hộ
}
```

Đăng ký DI: `services.AddRegistrationProcedure<NewTnhh1Strategy>()` — `AddRegistrationProcedure` = 1 definition + 1 strategy (giống `AddVoucherType`). **CẤM tạo form/page riêng copy-paste cho từng loại thủ tục** — 1 engine, N strategy.

### 3.4 Bộ mẫu văn bản (DocumentTemplate platform seeds)

| Code | Nội dung | Pháp lý |
|---|---|---|
| `DKDN_GIAYDENNGHI` | Giấy đề nghị đăng ký doanh nghiệp | Phụ lục I NĐ 168/2025 |
| `DKDN_DIEULE_TNHH1` / `DKDN_DIEULE_TNHH2` / `DKDN_DIEULE_CP` / `DKDN_DIEULE_DNTN` | Điều lệ theo loại hình | Mẫu gợi ý — điều lệ do DN tự quyết, cần đủ nội dung bắt buộc Đ.24 Luật 76/2025 |
| `DKDN_DS_THANHVIEN` | Danh sách thành viên (TNHH2+) | Phụ lục I |
| `DKDN_DS_CODONG` | Danh sách cổ đông sáng lập (CP) | Phụ lục I |
| `DKDN_DS_CSHL` | Danh sách chủ sở hữu hưởng lợi | NĐ 168/2025 |
| `DKDN_UYQUYEN` | Giấy ủy quyền nộp/nhận | |
| `TBDK_THAYDOI` | Thông báo thay đổi nội dung ĐKDN | Phụ lục II |
| `TBDK_BIENBAN_HDT` / `TBDK_BIENBAN_DHDCD` | Biên bản họp + NQĐ | Theo loại hình & loại thay đổi |
| `HKD_GIAYDENNGHI` | Giấy đề nghị đăng ký hộ kinh doanh | Mẫu 01 TT 68/2025 — nộp **cấp xã** |
| `HKD_BIENBAN_HOGIADINH` | Biên bản họp thành viên hộ gia đình | Bắt buộc khi hộ >1 thành viên cùng đăng ký |
| `HKD_UYQUYEN_CHUHO` | Giấy ủy quyền cho chủ hộ | Khi thành viên hộ ủy quyền chủ hộ đại diện |
| `HTX_GIAYDENNGHI` | Giấy đề nghị đăng ký HTX | NĐ 295/2026 [G10] |
| `HTX_DIEULE` | Dự thảo điều lệ HTX | Đủ nội dung bắt buộc Luật HTX 2023 |
| `HTX_DS_THANHVIEN` | Danh sách thành viên HTX (≥7) | Cam kết góp vốn từng thành viên |
| `HTX_BIENBAN_THANHLAP` | Biên bản họp thành lập | Thông qua điều lệ + bầu HĐQT/Chủ tịch |
| `HTX_CHUONGTRINH_HD` | Chương trình dự kiến hoạt động | Tài liệu đặc thù ĐKHTX |
| `HD_NOP` | Hướng dẫn nộp + checklist chủ hộ | Nội bộ platform |

> Mã mẫu phụ lục chính xác (I-1, I-2, I-4...) **verify khi implement** theo NĐ 168/2025 — body là markdown chuẩn A4, render → print HTML [G2]. Placeholder mọi trường → `BuildTemplateParams` đổ từ profile.

### 3.5 VSIC catalog

`VsicIndustry` — bảng seed (hoặc embedded JSON → CoreHub service, đơn giản hơn [G3]): `Code` (cấp 4), `Name`, `IsConditional`, `ConditionNote` (vốn pháp định/CCHN/GP con). Data: ~7xx mã cấp 4 + ~227 ngành có điều kiện (Phụ lục IV LĐT 2020 — cập nhật theo văn bản mới nhất khi implement). Picker = search server-side `GET /api/v1/business-registration/vsic?q=` — KHÔNG hardcode. Dùng chung cho DN + HKD (Mẫu 01 kê ngành cấp 4) + HTX.

### 3.6 Luồng case — New Registration

```
Draft → sysadmin nhập profile (tên DN ×3 phương án, trụ sở, vốn, VSIC, ĐDPL)
     → CollectingDocs: checklist động theo strategy; upload ảnh CCCD từng member
        → OCR Cccd → ExtractedJson → sysadmin review/edit → VerifiedByAdmin
     → DocsReady (auto khi đủ checklist + đã verify)
     → PackGenerated: DossierPackService render bộ mẫu → HTML pack + PDF-in-browser
        → validate MissingParams=0 + strategy.ValidateProfile (tổng vốn = vốn ĐL,
          CSHL ≥25% rule, VSIC conditional warnings)
     → ReadyToSubmit: sinh gói nộp (bộ PDF + HD_NOP + checklist theo SubmissionMode)
        → giao: chủ hộ tự nộp (owner) HOẶC đội dịch vụ nộp hộ (service — kèm UYQUYEN)
        → email liên hệ trên cổng = CaseMailAlias → phản hồi rơi vào case
     → OwnerSubmitted: mail biên nhận auto-detect (hoặc sysadmin đánh dấu) + ngày nộp
     → Issued: sysadmin upload ảnh GCN mới → OCR Gpdk → MST + tên chính thức
        → PostIssuanceService: hỏi tạo tenant? → OnboardUnverifiedAsync + VerifyAsync
          (hoặc link tenant Pending có sẵn) → Tenant.Settings.LegalForm/CharterCapital
     → Completed: checklist hậu kiểm xong (dấu, CKS, TK NH, HĐĐT, biển, khai thuế đầu)
   SupplementRequested ⇄ (sửa profile/docs → regenerate pack — GeneratedDocument
                          mới, version mới; pack cũ giữ nguyên audit)
```

### 3.7 Luồng case — Amendment

```
Draft → chọn LinkedTenantId + AmendmentType[] (đổi tên/địa chỉ/ngành/vốn/ĐDPL/thành viên)
     → profile hiện tại prefill từ Tenant.Settings + members hiện có
     → strategy nói biên bản nào cần (HĐTV vs ĐHĐCĐ vs quyết định CSH)
     → CollectingDocs (giấy tờ người mới nếu thay đổi thành viên/ĐDPL)
     → PackGenerated: Thông báo thay đổi + biên bản/NQĐ + DS mới (nếu đổi member) + ủy quyền
     → ... ReadyToSubmit → OwnerSubmitted → Issued
     → PostIssuance: sync Tenant.Settings (TaxCode đổi → MST mới!, Name, Address,
       LegalForm, CharterCapital) + đổi BusinessType nếu chuyển loại hình
     → Completed
```

### 3.8 UI — sysadmin console (UI Platform components, KHÔNG custom HTML)

- `/admin/business-registration` — danh sách case: filter status/kind, search tên DN/MST, badge deadline (OwnerSubmitted >7 ngày chưa Issued → vàng).
- `/admin/business-registration/{id}` — case detail: profile form → docs panel (upload + OCR extract + verify toggle) → members grid (CSHL flag) → dossier panel (bộ mẫu render + preview + download) → status actions + submission guide preview → post-issuance checklist.
- Wizard tạo case: kind → legal form → strategy auto → checklist động.
- Dùng `VanACard`, form components, badge của UI Platform — pattern giống `/admin/tenants` (đợt-3: paging/sort/export).

### 3.9 API surface (Gateway, SystemAdmin Bearer)

| Method | Route | Mô tả |
|---|---|---|
| GET/POST | `/api/v1/business-registration/cases` | list (paged+filter) / create |
| GET/PATCH | `.../cases/{id}` `.../cases/{id}/profile` | detail / update profile JSON |
| POST | `.../cases/{id}/docs` `.../docs/{docId}/verify` | attach R2 key + kind / mark reviewed |
| POST | `.../cases/{id}/members` · DELETE `.../members/{mid}` | member CRUD |
| POST | `.../cases/{id}/generate-pack` | render bộ mẫu → `PackGenerated` |
| GET | `.../cases/{id}/pack` | list GeneratedDocument + download HTML |
| GET | `.../cases/{id}/submission-guide` | markdown hướng dẫn nộp |
| POST | `.../cases/{id}/transition` | status transitions (guard theo matrix) |
| POST | `.../cases/{id}/issued` | upload GCN → OCR → MST → link/create tenant |
| GET | `/api/v1/business-registration/vsic?q=` | tra mã ngành cấp 4 |
| GET | `/api/v1/business-registration/procedures` | danh mục thủ tục từ registry |
| POST | `/api/v1/business-registration/mail-inbound` | **AllowAnonymous + Brevo signature/IP check** — nhận `inboundEmailProcessed` payload |
| GET/POST | `.../cases/{id}/mails` · `.../cases/{id}/mail-suggestion/{mid}/apply|dismiss` | mail log của case + confirm/dismiss transition đề xuất |

### 3.10 Email ingest lane — provider-pluggable (sysadmin toggle)

**Nguồn mail = `IRegistrationMailSource` — 3 provider, sysadmin chọn qua SystemSetting (runtime, không restart):**

| Provider | Cơ chế | Alias per-case | Ghi chú |
|---|---|---|---|
| `gmail` (**primary**) | `MailIngestWorker` poll IMAP (MailKit) mỗi ~2 phút · dedup `Message-ID` · mark-read sau xử lý | `dkkd.vanan+brc{id8}@gmail.com` — **caveat `+`**: nếu cổng từ chối `+` → fallback match theo MST/tên + confirm | 0đ; mailbox thật = kênh dự phòng con người; app password (2FA) — account chuyên dụng, recovery = SĐT owner |
| `brevo` | MX `hs.{domain}`→`inbound1/2.sendinblue.com` → webhook `inboundEmailProcessed` POST JSON | `brc-{id8}@hs.{domain}` — wildcard sạch | Cần verify plan trong account; push tức thì; `GET /v3/inbound/events` resync 30d |
| `cloudflare` | MX `hx.{domain}`→`route*.mx.cloudflare.net` → Email Worker POST `.eml` | `brc-{id8}@hx.{domain}` | 0đ; verify subdomain routing |

**SystemSetting keys (admin console toggle — precedent `Onboarding.*`):**
- `BizReg.MailIngest.Enabled` (master) + `BizReg.MailIngest.Provider` (`gmail|brevo|cloudflare`)
- `BizReg.MailIngest.Gmail.User` / `.AppPassword` (app password — masked UI, revoke được)
- `BizReg.MailIngest.Brevo.Domain` / `BizReg.MailIngest.Cloudflare.Domain` + `BizReg.MailIngest.WebhookToken` (secret path chống spam post — Brevo không ký payload)

**Alias generation động theo provider đang active** — `CaseMailAlias` sinh từ provider+domain config; đổi provider giữa chừng → case cũ giữ alias cũ (mail vẫn match theo alias lưu trong case), case mới dùng alias mới.

```
Cơ quan ĐKKD ──mail──▶ {CaseMailAlias} ──(IMAP poll | Brevo webhook | CF worker)──▶
  RegistrationMailIngestService.Process(rawMail)   ← provider-agnostic
        │
        ▼
    1. Parse To: → match `CaseMailAlias` (deterministic); provider `gmail` + cổng từ chối `+`
       → fallback match MST > PortalDossierRef > tên DN (confidence-scored)
    2. Whitelist sender domain (dangkykinhdoanh.gov.vn + variant) — loại spam
    3. RegistrationMailParser: classify {receipt | supplement | issued | rejected | other}
       + trích dossierRef/MST/tên DN/lý do (parser rules per mail mẫu — [G8] cần mail thật)
    4. Lưu raw .eml → CaseDocument kind="email" (audit + xem lại)
    5. Attachment (GCN PDF): Brevo → `DownloadToken` fetch; gmail → MIME part — → R2 → OCR Gpdk → prefill Issued
        │
        ▼
  MailSuggestion {caseId, suggestedStatus, confidence, parsedFieldsJson}
    → badge trên console "Mail đề xuất: {status} — Xác nhận / Bỏ qua"
    → sysadmin confirm → TransitionTo + CaseStatusHistory ghi source="mail:{mailId}"
    → confidence thấp/không match alias → hàng chờ "mail chưa gán" — sysadmin gán tay
```

- **Resilience:** gmail = mailbox thật (mail nằm INBOX tới khi poll — không mất); brevo = `MailResyncWorker` poll `GET /v3/inbound/events` ≤30d; dedup toàn cục theo `Message-ID`/`uuid` — đổi provider không double-process.
- **submissionMode:** `service` = đội dịch vụ nộp hộ → checklist thêm `DKDN_UYQUYEN` + note VNeID người được ỦQ + mail đi alias của đội; `owner` = chủ hộ tự nộp → guide hướng dẫn chủ hộ điền `CaseMailAlias` làm email liên hệ (hoặc nhân viên forward mail về alias).

### 3.11 Module boundary — extraction-ready (KHÔNG tách deploy; chốt 2026-12-09)

Module chạy **in-process trong Gateway/CoreHub** (module-in-monolith) — nhưng phải giữ boundary sạch để **có thể tách thành service riêng (kiểu `vanan-metering`)** nếu sau này cần (self-serve public, volume lớn, tách đội/data isolation).

**Quy tắc seam — mọi integration BẮT BUỘC đi qua interface inject, cấm gọi thẳng concrete service/entity ngoài module:**

| Integration | Interface seam (ghi nợ tách) | Dùng cho |
|---|---|---|
| OCR giấy tờ | `IOcrAssistService` (`GeminiOcrProvider`) | Cccd, Gpdk parsing |
| Render hồ sơ | `DocumentTemplateService` (concrete — **ghi nợ:** extract `IDocumentTemplateService` khi tách) | DossierPack render + HTML→PDF |
| Onboard tenant | `ITenantOnboardingService` (`OnboardUnverifiedAsync`/`Verify`) | Post-issuance kích hoạt |
| Đọc/ghi Tenant | `IVanAnDbContext` + `ITenantSearchService` — **chỉ đọc**, cấm navigation property vào `Tenant`/`DocumentTemplate` | Link case↔tenant (lưu `LinkedTenantId` Guid thuần), amendment sync |
| Notify | `INotificationCenterService` | Badge/console notify |
| Mail ingest | `IRegistrationMailSource` | 3 providers (§3.10) |
| File upload | `IImageStorageService` (R2) | .eml, attachment, pack output |

**Boundary cứng đã áp dụng:**
- Entity: aggregate riêng `1_Shared/Domain/Aggregates/BusinessRegistrationAggregate/` — **không navigation property** sang aggregate khác (FK lưu Guid thuần: `LinkedTenantId`, `CaseDocument.DocumentId`…)
- DB: 4 bảng prefix `BusinessRegistration*` — tách schema riêng = đổi `ToTable` + 1 migration
- API: route prefix `/api/v1/business-registration/*` — extract = move controller + service folder sang host mới
- Config: namespace `BizReg.*` — tách = đổi prefix settings
- DI: mọi service module đăng ký gom 1 extension `AddBusinessRegistrationModule()` ở `Program.cs` — extract = move 1 dòng DI block

**Checklist khi tách (ghi nợ — không làm bây giờ):** contract DTO package cho 7 seam trên · schema/DB riêng · JWT internal + `Issued→onboard` thành event/outbox (mất atomic) · alias mail + webhook URL trỏ host mới · console UI chuyển gọi API service mới.

**Tiêu chí để cân nhắc lại tách:** module mở self-serve cho khách (volume >> hiện tại) · đội dịch vụ tách pháp nhân/data isolation · deploy/scale riêng theo SLA.

---

## 4. YÊU CẦU CHỨC NĂNG (FR)

| FR | Mô tả | Ưu tiên |
|---|---|---|
| FR-01 | Tạo case NewRegistration: chọn LegalForm → strategy → checklist giấy tờ động (member count → DS thành viên; ĐDPL khác CSH → ủy quyền nội bộ...) | P0 |
| FR-02 | Intake giấy tờ: upload ảnh → R2 → `CaseDocument` row; OCR `OcrAssistKind.Cccd` trích Họ tên/Số CCCD/Ngày cấp/Nơi cấp/Địa chỉ → prefill member | P0 |
| FR-03 | Review flow: mọi field OCR qua human-review trước verify (pattern OCR onboarding — bắt buộc, KHÔNG auto-trust) | P0 |
| FR-04 | Validation domain per LegalForm: DN — tổng `CapitalShare` = vốn điều lệ, `SharePercent` ≤100, CSHL ≥1 IsBeneficialOwner (auto-suggest ≥25%); TNHH1 đúng 1 member; CP ≥3 cổ đông SL; **HTX ≥7 thành viên**; **HKD** — 1 chủ hộ (IsLegalRepresentative) + thành viên cùng hộ gia đình, bắt buộc doc `quyen_dia_diem`; CCCD 12 số; ngành có điều kiện → warning bắt buộc xem | P0 |
| FR-05 | VSIC picker server-side + cờ ngành điều kiện + note điều kiện (vốn pháp định → warning nếu vốn ĐL < min) | P0 |
| FR-06 | Sinh bộ hồ sơ: `generate-pack` → render đủ mẫu của strategy → MissingParams=0 mới cho sinh → `GeneratedDocument` per mẫu + pack manifest JSON | P0 |
| FR-07 | Xuất gói: HTML in-sẵn A4 per doc + gộp (zip tùy chọn [G2]); mỗi doc kèm hash/version | P0 |
| FR-08 | Submission guide: markdown động theo strategy — checklist giấy tờ kèm nộp, bước VNeID, lệ phí, cơ quan cấp tỉnh theo trụ sở | P0 |
| FR-09 | State machine + guards + audit (mọi transition → AuditTrail `BRC:{id}`) | P0 |
| FR-10 | Supplement loop: `SupplementRequested` → sửa profile → regenerate pack (version mới, không ghi đè) | P0 |
| FR-11 | Issued: upload GCN → OCR → MST/tên → `IssuedTaxCode` + hỏi tạo tenant (OnboardUnverified→Verify) hoặc link sẵn | P0 |
| FR-12 | Hậu kiểm checklist động: dấu · treo biển · CKS+token · TK NH + thông báo thuế · HĐĐT (cảnh báo máy tính tiền nếu bán lẻ/F&B) · khai thuế ban đầu · vốn góp 90 ngày (tính deadline từ IssuedAt) | P0 |
| FR-13 | Amendment: chọn tenant + loại thay đổi → prefill → biên bản phù hợp → sau Issued sync `Tenant.Settings` + `ChangeBusinessType` nếu đổi loại hình | P1 |
| FR-14 | Dedup cảnh báo: MST mới trùng tenant hiện có → cảnh báo khi issued-link (tái dùng duplicate pipeline); tên DN gần giống tenant khác → warning mềm | P1 |
| FR-15 | Metering: `feature.bizreg.dossier` per generate-pack (MeterOnly, fail-safe) | P1 |
| FR-16 | Notify: `INotificationCenterService` (bell/badge console, pseudo-tenant) + email Brevo khi case đổi trạng thái quan trọng (ReadyToSubmit/Issued/Supplement) — recipient = sysadmin handler + (khách nếu có email trong profile); MailSuggestion cũng bắn badge qua NotificationCenter | P2 |
| FR-17 | **Email ingest — provider-pluggable `IRegistrationMailSource`:** 3 provider (`gmail` IMAP poll — primary · `brevo` inbound webhook · `cloudflare` Email Worker) → chung `Process(rawMail)` → parse `To:` alias → match case → `RegistrationMailParser` classify {receipt/supplement/issued/rejected/other} → **gợi ý transition** (không auto-apply, sysadmin confirm) → `.eml` → `CaseDocument` kind=`email` | P1 |
| FR-18 | Per-case `CaseMailAlias` sinh theo provider active (gmail `+alias` / brevo wildcard / cf wildcard) — email liên hệ trên cổng ĐKKD + Reply-To gửi pack → mail rơi đúng case; alias cũ vẫn match sau khi đổi provider | P1 |
| FR-19 | Attachment mail (GCN PDF): Brevo `DownloadToken` / gmail MIME → R2 → `OcrAssistService` kind `Gpdk` → extract MST → gợi ý `Issued` + prefill post-issuance | P1 |
| FR-20 | Resilience: dedup `Message-ID`/`uuid` toàn cục; gmail = INBOX tự resilient; brevo = resync `GET /v3/inbound/events` ≤30d | P2 |
| FR-21 | `SubmissionMode`: `service` (đội dịch vụ nộp hộ — checklist thêm `DKDN_UYQUYEN` + lưu ý VNeID người được ỦQ) hoặc `owner` (chủ hộ tự nộp) — guide/checklist động theo mode | P0 |
| FR-22 | **Sysadmin toggle nguồn mail:** SystemSetting `BizReg.MailIngest.Enabled` + `.Provider` (gmail/brevo/cloudflare) + config per-provider — đổi runtime không restart; admin console card "Nguồn mail" hiện provider active + trạng thái ingest gần nhất | P1 |

## 5. PHI CHỨC NĂNG (NFR)

- **Bảo mật/PII:** CCCD số lưu DB; ảnh R2 presigned; retention: xóa CaseDocument khi Completed+90 ngày [G4]; không log PII (pattern OcrAssistService).
- **Audit:** mọi transition + generate-pack + verify doc → AuditTrailService; GeneratedDocument append-only + SHA256.
- **Accuracy:** mẫu văn bản phải review bởi người có chuyên môn pháp lý trước khi seed production; versioned → luật đổi = template version mới.
- **Không dependency mới cho MVP:** markdown→HTML in browser (print CSS A4). QuestPDF/DOCX đánh giá riêng khi có nhu cầu file sửa được [G2].
- **Metering:** MeterOnly + fire-and-forget (G9 pattern).
- **Domain:** entities mới → Single-Identity (BaseEntity.Id only), constructor sync nếu có VO; EF Ignore VO nếu dùng.

---

## 6. GIẢ ĐỊNH

| # | Giả định |
|---|---|
| [G1] | Case không yêu cầu account khách hàng trên platform — chủ hộ nhận gói hồ sơ qua kênh ngoài (zalo/email) + trang status public (nếu cần sau). |
| [G2] | Dossier output MVP = **HTML in-sẵn A4** (browser print → PDF), KHÔNG tạo DOCX/PDF server-side. Điều lệ vẫn soạn đầy đủ — khách chỉ ký. Nếu cần DOCX → thêm dep sau. |
| [G3] | VSIC catalog = seeded JSON vào CoreHub resource (không bảng DB) — ít đổi; nếu cần admin sửa → promote lên bảng sau. |
| [G4] | Retention ảnh giấy tờ: Completed+90 ngày xóa R2 + row (background job hoặc manual); số CCCD trong member giữ vì cần cho amendment sau. |
| [G5] | Case không gắn ShopInstance — platform-level, không routed sync; chỉ khi post-issuance tạo tenant mới chọn ShopInstance. |
| [G6] | Trạng thái nộp cổng = **hệ thống detect từ email phản hồi** (Brevo inbound — §3.9) + sysadmin xác nhận 1 lần; nút mark thủ công giữ làm fallback cho phản hồi chỉ có trên cổng (không qua mail). |
| [G8] | Format email của cổng `dangkykinhdoanh.gov.vn` **chưa verify** — cần 2-3 mail mẫu thật (biên nhận/yêu cầu bổ sung/thông báo cấp GCN) từ hộp nhân viên để xây parser. |
| [G9] | Inbound lane = **Gmail IMAP primary + Brevo + Cloudflare, sysadmin toggle** (user chốt 2026-12-09, `BizReg.MailIngest.Provider` SystemSetting). Brevo/CF chưa verify — Gmail là baseline chắc chắn 0đ; caveat dấu `+` trong alias gmail → kiểm tra form cổng có chấp nhận không. |
| [G10] | **HTX legal specifics chưa verify** — NĐ 295/2026/NĐ-CP (đăng ký tổ hợp tác/HTX/LH HTX) + biểu mẫu chính xác + ngưỡng thành viên từng loại (HTX ≥7, HTXNN riêng?) cần Legal Reviewer xác nhận toàn văn trước khi seed mẫu `HTX_*` |
| [G7] | TenantId của case = LinkedTenantId ?? platform pseudo-tenant — KHÔNG sửa IMustHaveTenant. |

## 7. TDD PLAN (Step 2)

| Test batch | Nội dung |
|---|---|
| Domain unit | transition matrix hợp lệ/vi phạm; terminal Completed; Supplement loop; CloseReason bắt buộc khi Withdrawn/Rejected |
| Strategy unit | ValidateProfile: tổng vốn khớp vốn ĐL; percent ≤100; CSHL rule; TNHH1 chỉ 1 member; CP ≥3 cổ đông SL; **HTX ≥7 members + có chương trình hoạt động**; **HKD chủ hộ + quyen_dia_diem doc**; checklist động đúng theo member/ĐDPL |
| Params/render | BuildTemplateParams → MissingParams=0 với profile đầy; thiếu field → liệt kê đúng key; annex merge |
| OCR | Cccd kind → extract fields (mock Gemini response); fail → Provider=none + warning |
| Service | create → docs → verify → generate → transitions end-to-end (in-memory EF); issued → tenant link call đúng |
| VSIC | search q; conditional flag; vốn pháp định warning |
| Amendment | prefill từ tenant; sync settings sau issued; ChangeBusinessType event |

## 8. METRICS THÀNH CÔNG

- Thời gian soạn bộ hồ sơ 1 case: giờ → **< 10 phút** (không kể chờ giấy tờ khách).
- 100% case có audit trail + dossier versioned.
- 0 hồ sơ bị trả về vì thiếu trường bắt buộc (MissingParams=0 guard).
- Tenant tạo từ GPKD cấp: < 2 phút, không nhập tay MST/tên.

## 9. CÂU HỎI CÒN MỞ (duyệt trước IMPLEMENT)

| Q | Nội dung | Đề xuất |
|---|---|---|
| Q1 | Domain entities mới (`BusinessRegistrationAggregate`) — **Gate 5 approval?** | Đề xuất duyệt — không có entity hiện hữu đủ model case lifecycle + members + docs |
| Q2 | Dossier output: HTML-in đủ hay cần DOCX? | MVP HTML; DOCX khi khách thật sự yêu cầu sửa |
| Q3 | VSIC: seed JSON hardcode hay bảng DB? | JSON resource (đơn giản); schema `code,name,conditional,note` |
| Q4 | Người được ủy quyền nộp = đội dịch vụ hay chủ hộ? | Chủ hộ tự nộp (đã chốt) → template `DKDN_UYQUYEN` chỉ dùng khi khách ủy quyền cho đội mình nộp hộ — vẫn sinh sẵn để linh hoạt |
| Q5 | Phí dịch vụ có cần hóa đơn/contract trong case? | Ngoài scope MVP — ghi metering event, billing thủ công |
