# Task BR-2: INTAKE — CaseService + Procedure Registry + Strategies + OCR CCCD + VSIC

> **STATUS: ✅ DONE `5f64a061` (2026-12-09)** — TDD 41/41 intake + 19/19 domain.
> ⚠️ VSIC json = SUBSET ~110 mã [G3] — nhập đủ ~730 cấp 4 trước go-live.
> ⚠️ HTX ngưỡng 7 hardcoded kèm [G10] — chưa deploy prod.

> **SRS:** `docs/requirements/SRS_VanAn_BusinessRegistration_Automation_v1.0.md` §3.3, §3.5, §3.6, FR-01..FR-05
> **Master plan:** phase BR-2 · **Mode:** IMPLEMENT · **Phụ thuộc:** BR-1
> **Audit evidence:** F (registry mirror), B (OCR), I1 (VSIC data)

## 1. OBJECTIVE

`3_CoreHub/Services/BusinessRegistration/` — engine intake: `RegistrationCaseService` (CRUD + transitions + docs + members), `RegistrationProcedureRegistry` + 6 strategies, `OcrAssistKind.Cccd`, VSIC catalog. API Gateway endpoints SRS §3.9 phần cases/docs/members/vsic/procedures.

## 2. CHECKLIST

### 2.1 `RegistrationProcedureRegistry` + `IRegistrationProcedureStrategy` (audit F)

- Mirror `VoucherTypeRegistry.Register(def, strategy)` (`VoucherFramework.cs:46-75`, wire `ShopERP/Program.cs:296-330` → mirror ở **`2_Gateway/Program.cs`** — BizReg chạy Gateway PG side).
- `AddRegistrationProcedure<TStrategy>()` extension — 1 definition + 1 strategy. **CẤM** page/form riêng từng thủ tục.
- `RegistrationProcedureDefinition` theo SRS §3.3 (Code, Kind, Form, RequiredDocKinds, DossierTemplateCodes, PostIssueChecklist).

### 2.1a Module boundary (SRS §3.11 — D15)

- **TẤT CẢ DI của module gom trong 1 extension** `AddBusinessRegistrationModule(this IServiceCollection)` (file `3_CoreHub/Services/BusinessRegistration/BusinessRegistrationModule.cs`) — `Program.cs` chỉ gọi 1 dòng; extract service sau này = move block DI này.
- Service module **chỉ inject seam interfaces** (SRS §3.11): `IOcrAssistService`, `DocumentTemplateService`, `ITenantOnboardingService`, `ITenantSearchService`, `INotificationCenterService`, `IImageStorageService`, `IVanAnDbContext` — **cấm** inject service nội bộ khác (accounting, order…) và **cấm** navigation property cross-aggregate (FK = Guid thuần).

### 2.2 Sáu strategies (scope mở rộng 2026-12-09)

| Strategy | Checklist đặc thù | ValidateProfile rules |
|---|---|---|
| `NewTnhh1Strategy` | CCCD chủ sở hữu + ĐDPL | đúng 1 member; member = chủ sở hữu |
| `NewTnhh2Strategy` | CCCD từng thành viên | ≥2 members; tổng vốn = vốn ĐL; %≤100 |
| `NewCpStrategy` | + DS cổ đông sáng lập | ≥3 CĐSL |
| `NewDntnStrategy` | CCCD chủ DN | 1 member (chủ DNTN) |
| `NewHkdStrategy` | + `quyen_dia_diem` doc **bắt buộc** + biên bản hộ gia đình khi >1 member | 1 chủ hộ (IsLegalRepresentative); members cùng hộ; **KHÔNG** vốn ĐL/CSHL/điều lệ |
| `NewHtxStrategy` | + `chuong_trinh_hd` doc | **≥7 members** [G10 — verify ngưỡng theo NĐ 295/2026 trước deploy]; cam kết vốn góp |
| CSHL chung (DN) | — | ≥1 IsBeneficialOwner hoặc khai "cá nhân chi phối" (SRS §2.3-2) |

`BuildSubmissionGuide` per strategy: cơ quan nộp (DN/HTX → cấp tỉnh; HKD → cấp xã), lệ phí, bước VNeID.

### 2.3 `RegistrationCaseService`

- CRUD case + `TransitionTo` (gọi domain guard) + member CRUD + attach doc (R2 key từ `images/upload?folder=bizreg` — ảnh ≤5MB, audit C3) + `VerifyDoc` (set VerifiedByAdmin/By/At).
- `CaseMailAlias` sinh khi tạo case (provider hiện active — đọc SystemSetting `BizReg.MailIngest.*`; BR-5 implement thật, BR-2 chỉ cần generate + lưu).
- Mọi mutation → `CaseStatusHistory` + `AuditTrailService` (SourceRef `BRC:{id}`, khi toggle ON).

### 2.4 OCR `OcrAssistKind.Cccd` (audit B)

- Enum + prompt entry `GeminiOcrProvider.Prompts` (extract: fullName, cccdNumber, dob, issueDate, issuePlace, address) + `OcrAssistController.TryParseKind` + AllowedKinds nếu có whitelist.
- Service method `PrefillMemberFromCccdAsync(caseId, docId)` → `CaseDocument.ExtractedJson` → **KHÔNG auto-verify** — chờ human review (FR-03, pattern OCR onboarding).

### 2.5 VSIC catalog (audit I1, SRS §3.5, [G3])

- `vsic-level4.json` embedded resource trong CoreHub: `{code, name, isConditional, conditionNote}` — **data cần nhập** (~730 mã cấp 4 QĐ 27/2018 + ngành có điều kiện — nguồn văn bản mới nhất khi implement).
- `VsicCatalog` service: `Search(q)` server-side (normalize không dấu); endpoint `GET /api/v1/business-registration/vsic?q=`.
- Conditional flag → validation warning (không chặn); vốn pháp định → warn nếu vốn ĐL < min.

### 2.6 API endpoints (Gateway, SystemAdmin Bearer)

`cases` GET/POST · `cases/{id}` GET · `profile` PATCH · `docs` POST · `docs/{docId}/verify` POST · `members` POST/DELETE · `transition` POST · `vsic` GET · `procedures` GET — SRS §3.9.

## 3. TDD

| Batch | Cases |
|---|---|
| Registry | đăng ký 6 strategies; Resolve theo Code; duplicate code → throw |
| Strategy rules | mọi rule bảng 2.2 — vi phạm → liệt kê lỗi đúng field; HKD: thiếu `quyen_dia_diem` → fail; HTX <7 members → fail |
| CaseService | create→docs→verify→transition end-to-end (in-memory EF); history append |
| OCR | mock Gemini Cccd response → extract fields; fail → warning, không crash |
| VSIC | search không dấu; conditional flag; missing code |

## 4. STOP RULES

- Human-review OCR = **bắt buộc** — cấm auto-write OCR fields thẳng vào member khi chưa VerifiedByAdmin.
- VSIC data + ngành điều kiện là công việc data-entry — nếu chưa có nguồn chuẩn thì seed subset + flag `[G3]`, báo user.
- HTX ngưỡng thành viên [G10] chưa verify → hardcode 7 kèm TODO + báo user, KHÔNG deploy strategy HTX production.
- `SystemSetting` keys `BizReg.MailIngest.*` đọc qua settings service hiện có — KHÔNG tự parse config.
