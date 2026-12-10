# Task BR-1: DOMAIN + CASE ENGINE — BusinessRegistrationAggregate

> **SRS:** `docs/requirements/SRS_VanAn_BusinessRegistration_Automation_v1.0.md` §3.2
> **Master plan:** `docs/AI/plans/business-registration-master-plan.md` — phase BR-1
> **Audit:** `br0_audit_report.md` — corrections C1, C4 + Domain Change Bundle §4
> **Mode:** IMPLEMENT · **Domain change:** CÓ — Gate 5 bundle (user chốt 2026-12-09, duyệt khi yêu cầu bắt đầu IMPLEMENT)
> **Phụ thuộc:** BR-0 ✅ (report đã duyệt)

## 1. OBJECTIVE

Tạo aggregate `BusinessRegistrationAggregate` trong `1_Shared/Domain.cs` + EF config + migration PG — nền cho mọi phase sau. Kèm các enum values mới và move `PlatformTenantId` ra shared constant.

## 2. SCOPE — gói Domain change (Q1 bundle, đã gộp HKD/HTX)

### 2.1 Entities mới (Single-Identity: `BaseEntity.Id` là PK duy nhất)

| Entity | Vai trò | Fields chính (chi tiết SRS §3.2) |
|---|---|---|
| `BusinessRegistrationCase` (AggregateRoot) | Case lifecycle | `Kind`{NewRegistration, Amendment} · `Form`{TnhhOneMember, TnhhMultiMember, JointStock, PrivateEnterprise, **HouseholdBusiness, Cooperative**} · `Status` (11 states) · `SubMode`{Service, Owner} · `CaseMailAlias?` · `PortalDossierRef?` · `LinkedTenantId?` · `ProfileJson` · `DossierVersionNote?` · `SubmittedAt?`/`IssuedAt?` · `IssuedTaxCode?`/`IssuedGcnUrl?` · `CloseReason?` |
| `CaseMember` (BaseEntity) | Thành viên/CĐSL/CSHL/chủ hộ/thành viên HTX | `CaseId` FK · FullName · CccdNumber · Address? · CapitalShare? · SharePercent? · IsLegalRepresentative · IsBeneficialOwner · CccdFrontDocKey?/CccdBackDocKey? |
| `CaseDocument` (BaseEntity) | Giấy tờ + mail | `CaseId` · DocKind string (`cccd_front|cccd_back|gpdk_old|gpdk_issued|lease|minutes|auth_letter|quyen_dia_diem|email|other`) · R2Key · ExtractedJson? · VerifiedByAdmin/VerifiedBy?/VerifiedAt? |
| `CaseStatusHistory` (BaseEntity) | Timeline append-only **luôn-ghi** (C1 — AuditTrail toggle-OFF không dùng được) | `CaseId` · FromStatus · ToStatus · ByUserId? · At · Note? · Source? (`"manual"|"mail:{id}"`) |

### 2.2 State machine — transition matrix trong domain method `TransitionTo`

```
Draft → CollectingDocs → DocsReady → PackGenerated → ReadyToSubmit
    → OwnerSubmitted → Issued → Completed (terminal)
SupplementRequested ⇄ {CollectingDocs, PackGenerated}   (loop sửa hồ sơ)
Withdrawn / Rejected = terminal, BẮT BUỘC CloseReason
```

- Mọi transition → append `CaseStatusHistory` row (domain tự tạo, không service).
- `MarkSupplementRequired(note)` / `ResolveSupplement()` helpers cho loop.
- `TenantId` của case = `LinkedTenantId ?? PlatformIds.Registration` (pseudo `…c1e1`).

### 2.3 Enum values mới (đã gói Q1)

- `DocumentKind +=` các mẫu ĐKDN/HKD/HTX — xem bảng mẫu SRS §3.4 (giá trị enum tách theo nhóm; map code-string ↔ enum trong seed, không bắt buộc 1-1 với `DKDN_*` string codes nếu đã có generic kind).
- `AuditableEntityType += BusinessRegistrationCase` (`AuditLog.cs:31-50` — 18 values hiện có).
- `NotificationCategory += BizReg` (`Domain.cs:1416-1426` — payment feature vừa thêm `Payment=9` làm precedent).
- `OcrAssistKind += Cccd` (CoreHub DTO — không phải Domain, liệt kê để wire ở BR-2).

### 2.4 `PlatformTenantId` extract (audit C4/E1)

- `ConciergeController.cs:53` — `internal static` → move ra `1_Shared/Domain/Common/PlatformIds.cs` (`public static readonly TenantId Registration = …c1e1`); ConciergeController đổi sang dùng constant shared. **Không đổi logic.**

### 2.5 EF + migration (audit C2/C4 — PG-only, Gateway host)

- DbSet trên `IVanAnDbContext`/`VanAnDbContext` (PG) — config trong `Aggregates/` configuration files.
- `ShopERPDbContext`: `modelBuilder.Ignore<>` cả 4 entities (precedent `TenantClaimRequest` — `ShopERPDbContext.cs:449-487`).
- EF config: Single-Identity checklist (Ignore business-key VO nếu có); index `(TenantId, Status)` + `(CaseId)` trên children; `ProfileJson`/`ExtractedJson` = `jsonb` (kiểm tra convention json columns hiện có — vd `PayloadJson`).
- Migration: `dotnet ef migrations add AddBusinessRegistrationCase -p <PG project>` — chạy theo hướng dẫn migration hiện có của repo (check `docs/` hoặc scripts).

## 3. TDD (viết test trước — `6_Tests/VanAn.Core.Tests/`)

| Batch | Cases |
|---|---|
| Transition matrix | Mọi cặp hợp lệ/vi phạm; terminal Completed/Withdrawn/Rejected; `CloseReason` bắt buộc; Supplement loop giữ đúng 2 target |
| History | Mỗi transition append đúng 1 row (From/To/At/Source) |
| TenantId fallback | Linked=null → pseudo `…c1e1`; Linked=X → X |
| EF mapping | Round-trip in-memory: case+members+docs+history; IgnoreQueryFilters behavior |

## 4. OUTPUT & VALIDATION

- `guard-check.ps1` + `dotnet build VanAn.sln` + `dotnet test` (Core.Tests) PASS.
- Migration file generated + reviewed (không auto-apply prod).
- Báo cáo: files changed + test count.

## 5. STOP RULES

- `PlatformTenantId` move phải giữ nguyên giá trị `…c1e1` — KHÔNG đổi GUID.
- KHÔNG thêm business logic vào Controllers; KHÔNG đụng `AccountingEntry`.
- Nếu cần field ngoài SRS §3.2 → dừng, hỏi trước khi mở rộng scope.
