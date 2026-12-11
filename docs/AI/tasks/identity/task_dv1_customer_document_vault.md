# TASK CARD — DV-1: Customer Document Vault (tái sử dụng giấy tờ đã upload)

> **Ngày:** 2026-12-10 · **Trạng thái:** DRAFT → implement Phase 0+1+2
> **Nguồn:** User request 2026-12-10 — "giấy tờ đã upload (CCCD, GPKD, tài liệu khác) phải được tái sử dụng ở các lần onboarding/xác minh sau"
> **Audit:** dò codebase cùng phiên — kết quả §1.
> **Mode:** IMPLEMENT · **Domain change:** CÓ (entity mới `CustomerIdentityDocument` + `MembershipDocument` += nullable col — additive only)
> **Tuân thủ:** SRS Membership §12 (KHÔNG lưu CCCD plaintext — chỉ ref + level) · NĐ 13/2023 (PII nhạy cảm → consent + retention Phase 3)

---

## 1. AUDIT — hiện trạng (đã verify trong code)

| Luồng | Ai upload | Lưu ở đâu | Tái dùng? |
|---|---|---|---|
| Claim shop | Owner ẩn danh (`Claim.razor` → `/api/v1/images/upload` → R2 `gpkd-claims/`) | `TenantClaimRequest.GpkdImageUrl` | ❌ gắn 1 claim |
| Onboarding OCR | SysAdmin (`OcrOnboardingWizard`) | `CrawlSource.PhotoUrls` (provenance tenant) | ❌ gắn tenant, không gắn người |
| Xin vào HTX | Customer (`MembershipRegister.razor`) | `MembershipDocument` per-application | ❌ hồ sơ khác = upload lại |
| CTV/Shipper | — | `CollaboratorVerificationService` = SMS OTP + ví cọc | ❌ không có giấy tờ |
| Buyer đổi điểm | — | `Customer.IdentityLevel=Verified` (SMS OTP) | ❌ không có ảnh |

**BUG phát hiện (phải fix trước):** `ImageUploadResult` trả `{Url, Key}` nhưng client `UploadResultBody` chỉ đọc **`Url` — presigned GET hết hạn 7 ngày** (`ImageUploadService.cs:75-80`, `167`). Nghĩa là `GpkdImageUrl` + mọi `MembershipDocument.StorageReference` = **link chết sau 7 ngày** — officer HTX (`MembershipApplications.razor` — hiện còn không render docs) + SysAdmin (`ClaimsQueue.razor:76`) xem muộn là mất bằng chứng.

**Pattern đúng đã có trong codebase:** `CaseDocument.R2Key` + presign-at-read (`BusinessRegistrationController:70` `r2Storage.GetPresignedDownloadUrl(d.R2Key, 120)`); storefront banner lưu key (`ImageUploadController:97-98`); `TenantSearchService:64-74` resolve key→presigned với fallback null-safe.

## 2. OBJECTIVE

Khi customer (buyer / shop owner / CTV) đã upload giấy tờ 1 lần, các luồng sau (xin vào HTX khác, xác minh CTV, claim shop, đăng ký kinh doanh…) **tái sử dụng được bằng 1 click** — không upload lại, không review lại bằng chứng đã verify.

**Nguyên tắc thiết kế:**
- Giấy tờ gắn **người** (`CustomerId` = Vạn An Network ID — cross-tenant by design, xem `MembershipApplicationsController` endpoint `my`), KHÔNG gắn transaction (claim/application).
- DB lưu **R2 key**, presigned URL sinh on-demand lúc đọc (TTL 60–120').
- Dedup theo **SHA-256** — cùng file upload 2 lần → cùng vault entry (tiết kiệm storage).
- `Verified` 1 lần → các luồng sau chỉ attach reference (tiết kiệm review effort).
- CCCD/GPKD = PII nhạy cảm (NĐ13): consent version ghi lại; retention/purge = Phase 3.

## 3. SCOPE & PHASING

| Phase | Nội dung | Domain change | Effort |
|---|---|---|---|
| **0 — Fix presigned-URL bug** | Client đọc `Key`; Claim + Membership attach lưu **key**; read path presign (back-compat: value `http*` → passthrough) | Không | nhỏ |
| **1 — Vault core** | Entity `CustomerIdentityDocument` + EF + migration PG + `IdentityDocumentService` + controller + reuse ở membership attach (`VaultDocumentId`) | CÓ — additive | trung bình |
| **2 — UI dùng vault** | KhachLink `MembershipRegister`: picker "Giấy tờ đã lưu" + auto-vault khi upload · ShopERP `MembershipApplications`: render docs + presigned link + badge verify | Không | trung bình |
| **3 — Tuân thủ + mở rộng (sau)** | Retention/purge job · consent versioning · CTV doc requirement · BizReg member CCCD → vault (`CaseMember.CccdFront/BackDocKey`) · claim→vault link khi claimant login | chưa | — |

### 3.0 Phase 0 — chi tiết

- `ImageUploadService.cs`: `UploadResultBody` += `Key` · `ImageUploadOutcome` += `Key` (nullable).
- `Claim.razor`: `_uploadedImageUrl` = `outcome.Key ?? outcome.Url` (giữ tên field API — giá trị giờ là key).
- `MembershipRegister.razor`: signature + paper form attach → truyền `upload.Key`.
- `TenantClaimService` (`MapToDto`): inject `IR2StorageService?` (null-safe như `TenantSearchService`) — `GpkdImageUrl` bắt đầu `http` → passthrough (dữ liệu cũ); ngược lại → `GetPresignedDownloadUrl(key, 120)`.
- `MembershipDocumentService.ListForApplicationAsync`: cùng resolve cho `StorageReference`.

### 3.1 Phase 1 — Domain (additive, Gate 5 OK — phần plan được duyệt)

**File:** `1_Shared/Domain/Aggregates/IdentityDocumentAggregate/CustomerIdentityDocument.cs`

```csharp
public enum IdentityDocumentType { IdCardFront=1, IdCardBack=2, BusinessLicense=3,
                                   Signature=4, PaperForm=5, Portrait=6, Other=7 }
public enum IdentityDocumentStatus { Pending=0, Verified=1, Rejected=2, Superseded=3 }

public class CustomerIdentityDocument : BaseEntity   // AggregateRoot-lite, không event
{
    public Guid CustomerId { get; private set; }          // Vạn An Network ID — logical FK (không hard FK, precedent LinkedTenantId)
    public IdentityDocumentType DocType { get; private set; }
    public string R2Key { get; private set; }             // R2 object key — KHÔNG lưu presigned URL
    public string? Sha256 { get; private set; }           // dedup + integrity
    public IdentityDocumentStatus Status { get; private set; } = Pending;
    public Guid? VerifiedByUserId { get; private set; }
    public DateTime? VerifiedAt { get; private set; }
    public string? ReviewNote { get; private set; }
    public string SourceFlow { get; private set; }        // "membership"|"claim"|"onboarding"|"manual"
    public Guid? SourceRefId { get; private set; }        // applicationId/claimId nguồn
    public string ConsentVersion { get; private set; }
    public string? FileName { get; private set; }
    public string? ContentType { get; private set; }
    public long? FileSizeBytes { get; private set; }

    static Create(customerId, docType, r2Key, sha256?, sourceFlow, sourceRefId?, consentVersion, fileName?, contentType?, sizeBytes?)
      → TenantId = PlatformIds.PlatformTenant (pseudo — KHÔNG FK Tenants, precedent BizReg)
    void MarkVerified(reviewedByUserId)      // Pending → Verified
    void MarkRejected(reviewedByUserId, note) // Pending → Rejected (note bắt buộc)
    void MarkSuperseded()                     // → Superseded (doc mới thay thế)
}
```

- `MembershipDocument` += `VaultDocumentId` (Guid?, nullable — doc attach từ vault thay vì upload mới).
- EF `CustomerIdentityDocumentConfiguration`: table `CustomerIdentityDocuments`; unique `(CustomerId, Sha256)` **filtered** `WHERE "Sha256" IS NOT NULL` (dedup, cho phép null hash); index `(CustomerId, DocType, Status)`; TenantId required no-FK.
- `IVanAnDbContext` += `DbSet<CustomerIdentityDocument>` · `VanAnDbContext` wire · `ShopERPDbContext` `modelBuilder.Ignore` (PG-only precedent).
- Migration: `dotnet ef migrations add AddCustomerIdentityDocument` — PG context (xem convention `3_CoreHub/Infrastructure/Migrations/`).

### 3.2 Phase 1 — Service + API

`IIdentityDocumentService` / `IdentityDocumentService` (CoreHub, inject `IVanAnDbContext` + `IR2StorageService?` null-safe):

| Method | Semantics |
|---|---|
| `AttachAsync(customerId, req)` | Dedup `(CustomerId, Sha256)` → trả `{documentId, deduplicated}`; mới → `Pending` |
| `ListForCustomerAsync(customerId)` | docs của chính mình + presigned `Url` (120') + status |
| `GetForReuseAsync(customerId, docType)` | doc mới nhất status != Rejected/Superseded cho picker |
| `VerifyAsync(documentId, reviewerUserId)` / `RejectAsync(documentId, reviewerUserId, reason)` | SystemAdmin |
| `ResolveForOfficerAsync(documentId)` → presigned URL | chỉ dùng nội bộ khi officer xem doc đã attach vào application |

`IdentityDocumentsController` (Gateway, route `api/v1/identity-docs`):
- `POST ""` — X-Customer-Token (reuse `CustomerTokenValidationHelper`) → `{documentId, deduplicated}`
- `GET "my"` — own docs
- `GET "{id}/url"` — own → `{url}` presigned 60' (IDOR: `doc.CustomerId == caller`)
- Admin: `GET /api/v1/admin/identity-docs?customerId=&status=` + `POST {id}/verify` + `{id}/reject` — Policy SystemAdmin.

**Membership reuse:** `AttachMembershipDocumentRequest` += `VaultDocumentId?` → `AttachAsync` nhánh vault: load vault doc + IDOR `doc.CustomerId == applicantCustomerId` → `MembershipDocument.Create(StorageReference=vault.R2Key, Hash=vault.Sha256, VaultDocumentId)`.

### 3.3 Phase 2 — UI

- `MembershipHttpService` (KhachLink) += `ListVaultDocsAsync`, `AttachVaultDocAsync`, `UploadToVaultAsync`.
- `MembershipRegister.razor`: sau upload thành công → `POST identity-docs` (sourceFlow `membership`) → attach qua `vaultDocumentId`; section "📁 Giấy tờ đã lưu" → pick → attach không upload.
- `MembershipApiClient` (ShopERP) += `ListDocumentsAsync(applicationId)`; `MembershipApplications.razor` += cột/expand docs — link presigned + badge `VaultDocumentId != null ? "từ vault" : ""` + status.

## 4. TDD — viết test TRƯỚC (6_Tests/VanAn.Core.Tests)

| Batch | File | Cases |
|---|---|---|
| Entity | `IdentityDocument/CustomerIdentityDocumentTests.cs` | Create guard (customerId/key rỗng → throw) · TenantId=pseudo · transition matrix Pending→Verified/Rejected/Superseded · terminal guard · reason bắt buộc |
| Service | `IdentityDocument/IdentityDocumentServiceTests.cs` | Attach mới → Pending · **dedup: cùng sha256 → cùng id + flag** · hash null → luôn tạo mới · `ListForCustomer` chỉ của owner (IDOR) · presigned url có mặt khi r2 mock ok, null khi r2 null |
| Membership reuse | `MembershipDocumentServiceTests` (mới/mở rộng) | attach qua vaultId copy đúng R2Key+Hash+VaultDocumentId · vault doc của người khác → UnauthorizedAccess · legacy `http*` passthrough, key → presigned trong DTO |
| Claim resolve | `TenantClaimServiceTests` | `GpkdImageUrl` key → dto url presigned · `http*` → passthrough |
| EF | round-trip in-memory | vault entity map đúng, unique index metadata |

## 5. VALIDATION

- `dotnet build` các project đụng + `dotnet test` Core.Tests + ShopERP bUnit nếu đụng UI.
- Migration: `dotnet ef migrations script` review — chỉ CREATE TABLE + ALTER ADD COLUMN, **0 DROP**.
- RV sweep (lần sau): `POST identity-docs` 401 no token · `GET my` shape.

## 6. STOP RULES

- KHÔNG đổi `Customer` entity (IdentityLevel giữ nguyên semantics OTP).
- KHÔNG lưu presigned URL vào bất kỳ cột nào — chỉ key.
- KHÔNG cho phép cross-customer read vault trừ SystemAdmin (officer HTX xem qua MembershipDocument attach, không xem thẳng vault).
- Claim ẩn danh KHÔNG được link vault (không chứng minh ownership) — chỉ fix store-key.
- Officer HTX KHÔNG được verify vault doc — verify là quyền SystemAdmin (Phase 2).

## 7. PROGRESS LOG

- **2026-12-10:** Audit codebase — bảng §1 (bug presigned-7-ngày phát hiện). Card created.
- **2026-12-11 (IMPL Phase 0+1+2 — code done):**
  - Domain `CustomerIdentityDocument` + `MembershipDocument.VaultDocumentId` · EF config + unique `(CustomerId,Sha256)` filtered · `ShopERPDbContext` Ignore + DbSet (satisfy `IVanAnDbContext`)
  - `IdentityDocumentService` (attach/dedup-sha256/list/verify/reject/presign-120') + `IdentityDocumentsController` (`api/v1/identity-docs` POST/GET my/GET {id}/url + admin verify/reject) + DI Gateway
  - Membership reuse: `AttachAsync(..., vaultDocumentId)` copy R2Key+Hash + IDOR guard + `IsUsable`; `ListForApplicationAsync` presign-at-read
  - Phase 0: `ImageUploadService` đọc `Key` · Claim/MembershipRegister lưu KEY · `TenantClaimService` presign-at-read
  - Phase 2: KhachLink `IdentityDocsHttpService` + vault picker `MembershipRegister.razor` (upload→sha256→vault→attach ref) · ShopERP `MembershipApiClient.ListDocumentsAsync` + expand docs `MembershipApplications.razor` (badge "từ ví giấy tờ")
  - Migration `20261211061639_AddCustomerIdentityDocumentVault` — additive, 0 DROP (script verified)
  - Tests **47**: entity 8 + service 17 + membership 7 + claim presign 2 (+13 claim cũ pass) · build CoreHub/Gateway/KhachLink/ShopERP 0 err
  - Fix kèm: `.bat`/`.ps1` MIME map (install-portal-fill 404 "Failed - No file")
  - **Còn:** RV prod (migration apply trên PG thật + endpoint smoke) · admin review UI (Phase 2 phần officer verify) · Phase 3 NĐ13 (retention/purge/encryption)
- **2026-12-12 (IMPL flag + SysAdmin review UI — TDD):**
  - `ShowIdentityDocs` nav flag (16th): domain `KhachLinkNavFlags` default true (mọi preset) · EF `NavFlags_ShowIdentityDocs` column default true · migration `20261211075712_AddKhachLinkShowIdentityDocsNavFlag` (additive 1 cột) · DTOs Gateway/KhachLink/ShopERP + 3 mapping spots `KhachLinkInstanceController` + `KhachLinkInstanceHttpService` (response DTO + map) + audit JSON `KhachLinkInstanceService` · `_flagToggles` += "Giấy tờ của tôi" · `MyIdentityDocsSection` gate `[CascadingParameter NavFlags]` (ẩn UI + skip load khi OFF; chỉ gate UI, API không chặn)
  - SysAdmin review page `/admin/identity-docs`: `IdentityDocsAdminApiClient` (`GatewayAdminApiClientBase`, role SystemAdmin — list?customerId&status / verify / reject) + `IdentityDocs.razor` (filter status+customerId, presigned view, Verify, Reject modal bắt buộc lý do) + DI + sitemap link card "⚙️ Quản Trị Hệ Thống"
  - Tests **9 mới**: domain flag 5 (`KhachLinkNavFlagsIdentityDocsTests`) + bUnit review page 4 (`IdentityDocsPageTests` — render/actions, filter query param, verify POST+reload, reject reason-required+POST) · TDD red xác nhận CS1061 trước khi thêm property · Core 219/219 + ShopERP tests pass · build KhachLink/ShopERP/Gateway 0 err
  - **Còn:** RV prod (2 migrations apply trên PG thật + smoke endpoints + bật/tắt flag trên app2) · Phase 3 NĐ13 (retention/purge/encryption) · customer delete/replace doc trong vault (`Superseded` chưa có endpoint/UI) · vault picker các flow khác (CTV verify, onboarding)
- **2026-12-12 (IMPL đợt 3 — lifecycle + NĐ13 Phase 3 + picker claim, TDD):**
  - **Customer lifecycle:** `SoftDelete()` entity · `DeleteAsync` + `ReplaceAsync` (ownership guard; old → Superseded khi Pending|Verified, Rejected/Superseded giữ nguyên; dedup-same-file → no-op không supersede chính mình) · mọi query += `!IsDeleted` · **dedup giờ chỉ match doc usable** (Pending|Verified) — fix bug: unique `(CustomerId,Sha256)` chặn re-upload sau Reject → index đổi non-unique `IX_` (service enforce dedup) · migration `20261211093123_AlterIdentityDocsDedupIndex` (drop+create index)
  - **API:** `DELETE /api/v1/identity-docs/{id}` · `POST {id}/replace` · `GET {id}/download` (owner, decrypt .enc) · `GET admin/identity-docs/{id}/download` (SysAdmin) · `GET {id}/officer-download` (HtxMembershipOfficer — IDOR qua MembershipDocuments→Applications tenant match)
  - **NĐ13 encryption-at-rest (opt-in):** `IdentityDocCrypto` AES-256-GCM (nonce12+tag16+cipher) — folder `identity-docs` của `/api/v1/images/upload` tự mã hóa khi có `IdentityDocs:EncryptionKey` (base64 32B); key `.enc` → DTO.Url trỏ download endpoint (server decrypt), presigned chỉ trả ciphertext. Membership officer doc list: key `.enc` → URL = officer-download endpoint. **Doc cũ plaintext vẫn presigned — mixed mode an toàn.**
  - **NĐ13 retention:** `IdentityDocsRetentionWorker` (24h, pattern BizRegRetentionWorker) — purge Rejected/Superseded/IsDeleted +30d → R2 DeleteObjects + SoftDelete · DRY-RUN mặc định, destructive khi `IdentityDocs.Retention.Enabled="true"` · registered Gateway Program.cs
  - **Client:** `IdentityDocsHttpService` += `DeleteDocAsync`/`ReplaceDocAsync` · `MyIdentityDocsSection` nút Xóa (confirm) + Thay thế (InputFile→sha256→folder identity-docs→replace) · **Claim.razor vault picker GPKD** (filter BusinessLicense+usable+non-.enc) → `_uploadedImageUrl=doc.R2Key`; upload mới khi có token → attach vault sourceFlow "claim" consent "claim-v1"
  - **CI fix kèm:** W12-G7 exempt `IdentityDocumentsController` (mixed-auth: X-Customer-Token + method-level SystemAdmin — precedent MembershipApplicationsController)
  - **Tests mới 21:** service 12 (delete/replace/enc-url/content/officer-content) + crypto 7 + retention 2 — **64/64 IdentityDoc xanh** · regression Membership+Claims+IdentityDoc **159/159** · builds CoreHub/Gateway/KhachLink 0 err
  - **Còn:** RV prod (3 migrations apply + smoke + toggle flag app2) · vault picker các flow khác (CTV verify, onboarding)
- **2026-12-12 (RV prod + encryption folder uniformization):**
  - **Folder uniformization** (coverage mã hóa đồng nhất khi `IdentityDocs:EncryptionKey` được cấu hình — sha256 client tính trên plaintext nên dedup không vỡ): `Claim.razor` upload → `identity-docs` khi có `customer_token` (authed, vault-bound), `gpkd-claims` khi anonymous (officer xem trực tiếp — KHÔNG được encrypt key mồ côi) · `MembershipRegister` paper form `membership-paper-forms` → `identity-docs` · **signature giữ `membership-signatures`** — bypass vault (direct attach, không VaultDocumentId → encrypt sẽ làm officer view hỏng)
  - **RV prod PASS:**
    - CI `43e84d28` **success** (W12-G7 exemption + dedup-index fix đều xanh; Accounting Tests cancelled = pre-existing)
    - Deploy image `ghcr.io/anlebao/vanan-gateway:43e84d28` trên `vanan-gateway` VPS (auto-migrate EF khi startup)
    - PG prod: `__EFMigrationsHistory` có đủ `20261211061639` + `20261211075712` + `20261211093123` · `CustomerIdentityDocuments` tồn tại, index dedup đã non-unique `IX_` (UX_ đã drop) · `NavFlags_ShowIdentityDocs` column = t trên 8 instances
    - Endpoints live: `GET my` 401 · `DELETE` 401 · `GET download` 401 · `POST` 400 model-validation (route tồn tại) · admin review 302→login
    - **Flag round-trip E2E:** DB set false → `by-domain` trả `showIdentityDocs:false` → revert true → `true` (lookup direct DB, no cache)
    - `app2.khachvip.online` không có CustomDomain row → PWA fallback FullCommerce default → flag mặc định ON (muốn toggle riêng app2 cần tạo instance — quyết định ops)
- **2026-12-12 (OPS prod — encryption armed + retention destructive, commit `fd834ef7`):**
  - **Encryption LIVE:** `IDENTITYDOCS_ENCRYPTION_KEY` (base64 32B, openssl rand) → `.env.gateway` trên VPS + compose env `IdentityDocs__EncryptionKey` → gateway recreate Healthy, key 44 chars in-container · **CD-durable:** preserve-pattern `EXISTING_ID_KEY`/`FINAL_ID_KEY` + `DEPLOY_IDENTITYDOCS_ENCRYPTION_KEY` envs allowlist + secrets mapping — deploy sau không xóa key · **backup offline:** `C:\VibeCoding\secure-keys\identity-docs-encryption-key-20261211.txt` (chmod 600, NGOÀI repo — key không in ra conversation)
  - **Retention destructive:** `SystemSettings["IdentityDocs.Retention.Enabled"]="true"` (TenantId=Guid.Empty, upsert ON CONFLICT Key) — worker tick đầu đã đọc key đúng; vault rỗng → 0 purge, an toàn
  - **Verify:** health 200 · identity-docs 401 no-token · no errors in gateway logs post-recreate
  - **Note:** `BizReg.Retention.Enabled=false` (vẫn dry-run — feature khác, không đụng)
  - **Còn:** vault picker các flow khác (CTV verify/onboarding = N/A — không có doc upload) · app2 = ShopERP không qua KhachLinkInstance (flag PWA-side chỉ áp cho KhachLink instances)
