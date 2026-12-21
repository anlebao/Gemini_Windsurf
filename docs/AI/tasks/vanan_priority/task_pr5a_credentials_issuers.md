# TASK CARD PR5A — PORTABLE CREDENTIALS + ISSUER TRUST REGISTRY (Vault evidence → credential sharing + one-time presentation)

> Status: 🔵 READY (2026-12-15) — SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.1 (`credential sharing` purpose), §4.4 defer note, §13 Phase 5 · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2 anti-regression + §3 Phase 5 · Depends: **Phase 1 consent/privacy hoàn chỉnh**; Customer Document Vault DV-1 đã merge; Membership aggregate đã merge
> Phạm vi: issuer registry + customer credential hiện trạng + append-only credential events + one-time presentation cho partner verification. KHÔNG build W3C Verifiable Credentials/chữ ký số/public-key infra; KHÔNG cho tenant đọc trực tiếp giấy tờ vault chỉ vì credential được share.
>
> **TDD bắt buộc:** viết test T1–T38 (§8) TRƯỚC, xem fail, mới implement. Không implement entity/service/endpoint/UI chưa có test.
>
> **HARD STOP riêng card này:** ✅ RESOLVED 2026-12-21 — `ConsentPurposeKind.CredentialSharing=5` + seeded purpose row (migration `SeedPriorityConsentPurposes`, id `...c105`) + `CustomerConsent.ScopeTenantId`/`EvidenceReference` đã có trong code (`PriorityConsentTypes.cs`, `CustomerConsent.cs`, `IConsentService.GrantAsync`). Không tạo consent registry song song trong module credential.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| C-1 | Customer Document Vault là **evidence layer**, không phải credential | Vault giữ file R2/SHA256/review. Credential là claim đã được issuer chứng nhận, partner chỉ thấy claim summary — không tự động thấy file |
| C-2 | Credential trong Phase 5 là **server-verified network credential**, không phải W3C VC cryptographic wallet | Không public/private key, không externally portable JWT. Portability = chủ khách tạo presentation một lần cho tenant trong Vạn An network |
| C-3 | Issuer phải được SysAdmin phê duyệt trước khi phát hành credential | `CredentialIssuer.Status=Active` bắt buộc. HTX/tenant không tự kích hoạt issuer của chính mình |
| C-4 | Credential types v1 giới hạn: `IdentityVerified`, `BusinessLicenseVerified`, `HtxMemberActive` | Không generic free-text credential. Mở rộng type phải qua migration/domain review sau |
| C-5 | Issue evidence rules deterministic | IdentityVerified yêu cầu CCCD/CMND front+back đều Verified trong vault; BusinessLicenseVerified yêu cầu GPKD Verified; HtxMemberActive yêu cầu Member Active tại HTX issuer |
| C-6 | Real-time verification phải validate evidence hiện tại, không chỉ status credential | Khi verify presentation: kiểm tra credential active + issuer active + evidence docs vẫn Verified / member vẫn Active. Background reconcile chỉ để đồng bộ status, không là nguồn an toàn duy nhất |
| C-7 | Presentation là consent một lần, TTL ngắn, single-use | Raw code trả về đúng 1 lần; DB chỉ lưu SHA256 hash. TTL mặc định 10 phút. Verify thành công → Consumed. Không persistent sharing trừ khi khách dùng `/sharing/grants` riêng |
| C-8 | Revocation/audit append-only | `CustomerCredentialEvent` append-only cho issue/suspend/revoke/expire/supersede. Credential current row có thể update nhưng mọi transition phải có event |
| C-9 | Cross-tenant minimum disclosure | API verify chỉ trả credential type, issuer display name, issuer trust level (`Self/Tenant/Partner/Official`), status, issuedAt/expiresAt, validation result. Không trả R2Key, file URL, SHA256 file, phone/email/full name/member number |
| C-10 | Không thay đổi vault download/permission hiện có | Officer download theo membership attachment giữ nguyên. Credential verification không cấp quyền download evidence |
| C-11 | Có 2 cơ chế disclosure rõ ràng: **persistent sharing grant** cho tenant đang phục vụ khách và **one-time presentation** cho partner verification ngắn hạn | Persistent sharing đi qua `SharingGrant`/consent engine PR1B — không tạo registry song song. Presentation là lần chia sẻ một lần, không suy ra quyền xem lâu dài |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify bằng code)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Document Vault entity | `1_Shared/Domain/Aggregates/IdentityDocumentAggregate/CustomerIdentityDocument.cs` L46-145: CustomerId, DocType, R2Key, Sha256, Status Pending/Verified/Rejected/Superseded, ConsentVersion, source flow/ref | Evidence nguồn. Không mở rộng entity này thành credential |
| Vault service | `3_CoreHub/Services/IdentityDocument/IIdentityDocumentService.cs` — attach/list/reuse/download/verify/reject; dedup `(CustomerId,Sha256)`; IDOR rõ | Dùng read model/DB query trong credential issuance; không duplicate upload/download logic |
| Vault endpoints | `2_Gateway/Controllers/IdentityDocumentsController.cs` — customer X-Customer-Token, admin SystemAdmin, officer policy `HtxMembershipOfficer` | Pattern auth/download giữ nguyên; controller credentials mới theo pattern này |
| Membership approval | `3_CoreHub/Services/Membership/MembershipApplicationService.cs` L101-126 — `ApproveAsync` tạo `Member` Active trong cùng UOW | Không sửa approval hot path nếu có thể; dùng reconciliation worker để phát credential eventual-consistent |
| Member lifecycle | `1_Shared/Domain/Aggregates/MembershipAggregate/Member.cs` — exactly-one party; Active/Suspended/Resigned/Terminated; không xóa vật lý | Source of truth cho `HtxMemberActive` real-time validation |
| Membership types | `MembershipTypes.cs` — MembershipType, ApplicationStatus, MemberStatus, IdentityVerificationLevel | Dùng enum thật, không clone |
| Tenant HTX | `TenantType.HTX=5`, `AccountingStandard.TT71_2024` trong `1_Shared/Domain.cs` L4957-4973 | Issuer type HTX chỉ cho tenant type HTX Active |
| Consent foundation | SRS §4.1 yêu cầu `ConsentPurpose`/`CustomerConsent`/`SharingGrant` — implementation thuộc PR1B | Adapter bắt buộc; không giả định schema ngoài contract đã nêu |

---

## 3. DATA MODEL — ADDITIVE ONLY (Gateway PG)

Đặt aggregate mới theo modular pattern hiện tại của vault/membership:

```
1_Shared/Domain/Aggregates/CredentialAggregate/
  CredentialIssuer.cs
  CustomerCredential.cs
  CustomerCredentialEvent.cs
  CustomerCredentialEvidence.cs
  CredentialPresentation.cs
  CredentialTypes.cs
```

> Nếu Tech Lead yêu cầu literal `1_Shared/Domain.cs` thì move trước khi implement; không duplicate entity ở hai nơi. Card chọn aggregate folder vì vault/membership hiện tại đã theo pattern đó.

### 3.1. Enums

```csharp
public enum CredentialIssuerType { Platform = 1, Htx = 2, TenantPartner = 3 }
// Master plan issuer trust model: Self/Tenant/Partner/Official verified.
// Giữ riêng organizational type ở trên để không đánh đồng "ai vận hành issuer" với "mức trust".
public enum CredentialIssuerTrustLevel { Self = 1, Tenant = 2, Partner = 3, Official = 4 }
public enum CredentialIssuerStatus { PendingReview = 1, Active = 2, Suspended = 3, Revoked = 4 }

public enum CustomerCredentialType { IdentityVerified = 1, BusinessLicenseVerified = 2, HtxMemberActive = 3 }
public enum CustomerCredentialStatus { Active = 1, Suspended = 2, Revoked = 3, Expired = 4, Superseded = 5 }

public enum CredentialEventType { Issued = 1, Suspended = 2, Reactivated = 3, Revoked = 4, Expired = 5, Superseded = 6 }

public enum CredentialPresentationStatus { Active = 1, Consumed = 2, Expired = 3, Revoked = 4 }
```

### 3.2. `CredentialIssuer` (platform-level pseudo tenant như vault)

```csharp
public class CredentialIssuer : BaseEntity
{
    public CredentialIssuerType IssuerType { get; private set; }
    public CredentialIssuerTrustLevel TrustLevel { get; private set; }
    public Guid? TenantIdValue { get; private set; }       // logical tenant id; required for Htx/TenantPartner, null Platform
    public string DisplayName { get; private set; }
    public string? LegalName { get; private set; }
    public CredentialIssuerStatus Status { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTime? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }

    public static CredentialIssuer Create(...);
    public void Activate(Guid reviewerUserId, string? note);
    public void Suspend(Guid actorUserId, string reason);
    public void Revoke(Guid actorUserId, string reason);
}
```

Rules:
- `DisplayName` 3–120 chars; `LegalName` tối đa 200.
- Type Platform ⇒ `TenantIdValue=null` và `TrustLevel=Official`; Htx ⇒ tenant bắt buộc + `TrustLevel=Tenant`; TenantPartner ⇒ tenant bắt buộc + `TrustLevel=Partner`.
- `TrustLevel=Self` chỉ reserved cho self-attested claims tương lai; v1 không issue credential type nào ở mức Self vì không đủ trust cho partner verification.
- Chỉ 1 issuer Active per `(IssuerType,TenantIdValue)`; Platform chỉ 1 issuer Active. Unique filtered index.
- Tenant issuer phải tham chiếu tenant tồn tại; validation ở service vì cross-table.

### 3.3. `CustomerCredential` + evidence + event

```csharp
public class CustomerCredential : BaseEntity
{
    public Guid CustomerId { get; private set; }
    public Guid IssuerId { get; private set; }
    public CustomerCredentialType CredentialType { get; private set; }
    public CustomerCredentialStatus Status { get; private set; }
    public DateTime IssuedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public Guid? SourceMemberId { get; private set; }       // HtxMemberActive only
    public string? MetadataJson { get; private set; }       // max 1000, whitelist keys only, no PII
    public static CustomerCredential Issue(...);
    public void Suspend/Revoke/Expire/Supersede(...);
}
```

`CustomerCredentialEvidence`:
```csharp
public class CustomerCredentialEvidence : BaseEntity
{
    public Guid CredentialId { get; private set; }
    public Guid VaultDocumentId { get; private set; }
}
```

`CustomerCredentialEvent` append-only:
```csharp
public class CustomerCredentialEvent : BaseEntity
{
    public Guid CredentialId { get; private set; }
    public CredentialEventType EventType { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public string? Reason { get; private set; }             // max 300, no PII free text nếu có thể
    public string? MetadataJson { get; private set; }
}
```

Rules:
- Entities đặt pseudo platform tenant giống `CustomerIdentityDocument` vì đây là network-level data, không thuộc một tenant.
- Unique active credential per `(CustomerId, CredentialType, IssuerId)`.
- Không lưu document number/CI number/phone/name trong `MetadataJson`.
- `CustomerCredentialEvent` không update/delete; cấu hình DB không có update trigger cần thiết nhưng service tests enforce.
- FK logical không bắt buộc physical nếu cross aggregate; follow precedent vault.

### 3.4. `CredentialPresentation`

```csharp
public class CredentialPresentation : BaseEntity
{
    public Guid CustomerId { get; private set; }
    public Guid TargetTenantId { get; private set; }
    public string CodeHash { get; private set; }             // SHA256 hex/base64 của raw code
    public string CredentialIdsJson { get; private set; }    // JSON array Guid, max 20 ids/2000 chars
    public CredentialPresentationStatus Status { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? ConsumedAt { get; private set; }
    public Guid? ConsumedByUserId { get; private set; }
    public string ConsentEvidenceReference { get; private set; } // CustomerConsent/evidence id từ PR1B
}
```

Rules:
- Không lưu raw code. Code random tối thiểu 128-bit, base64url, format hiển thị `VPC-<urlsafe>`.
- TTL default 10 phút, config `Priority:CredentialPresentationTtlMinutes` min 2 max 30.
- Single-use. Expiry/revoke fail-closed.
- `TargetTenantId` bắt buộc; không tạo presentation “ai cũng xem được”.

### 3.5. Migration/indexes
- ADD tables only. Indexes: credential `(CustomerId,Type,Status)`, issuer `(TenantIdValue,Type,Status)`, presentation hash unique, presentation `(CustomerId,Status)`, evidence `(CredentialId)`, `(VaultDocumentId)`.
- No SQLite mirror.

---

## 4. BACKEND SERVICES — `3_CoreHub/Services/Credentials/`

### 4.1. `CredentialIssuerService`

Interface:
```csharp
Task<Guid> CreateAsync(CreateCredentialIssuerRequest request, Guid actorUserId, CancellationToken ct);
Task ActivateAsync(Guid issuerId, Guid reviewerUserId, string? note, CancellationToken ct);
Task SuspendAsync(Guid issuerId, Guid actorUserId, string reason, CancellationToken ct);
Task RevokeAsync(Guid issuerId, Guid actorUserId, string reason, CancellationToken ct);
Task<CredentialIssuerDto?> GetAsync(Guid issuerId, CancellationToken ct);
Task<IReadOnlyList<CredentialIssuerDto>> ListAsync(string? status, CancellationToken ct);
```

Validation:
- Actor SystemAdmin enforced ở controller; service vẫn validate input.
- Htx issuer: tenant tồn tại, `TenantType.HTX`, tenant Active; TenantPartner: tenant tồn tại Active (type bất kỳ trừ platform sentinel); Platform: singleton logical.
- Không activate nếu tenant suspended/inactive/deleted.

### 4.2. `CustomerCredentialService`

Interface:
```csharp
Task<Guid> IssuePlatformCredentialAsync(Guid customerId, CustomerCredentialType type, Guid actorUserId, string? idempotencyKey, CancellationToken ct);
Task RevokeCredentialAsync(Guid credentialId, Guid actorUserId, string reason, CancellationToken ct);
Task<IReadOnlyList<CustomerCredentialDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct);
Task<CredentialValidationResult> ValidateForPresentationAsync(Guid credentialId, CancellationToken ct);
Task<int> ReconcileHtxMemberCredentialsAsync(int batchSize, CancellationToken ct);
Task<int> ReconcileEvidenceCredentialsAsync(int batchSize, CancellationToken ct);
```

Issue rules:
1. Load platform issuer Active. Nếu chưa provisioned → lỗi cấu hình rõ ràng.
2. `IdentityVerified`: query vault `CustomerIdentityDocuments` cùng customer, not deleted, status Verified, cần ít nhất một `IdCardFront` và một `IdCardBack` còn hiệu lực (không Rejected/Superseded). Lưu cả 2 evidence rows.
3. `BusinessLicenseVerified`: cần ít nhất một `BusinessLicense` Verified. Lưu evidence row.
4. Idempotent theo `(customerId,type,issuerId)` active: đã có active → trả credential hiện có; không duplicate event. Race unique index → đọc lại.
5. `HtxMemberActive` không qua platform manual endpoint; reconcile worker tạo bởi HTX issuer.
6. Mọi transition tạo `CustomerCredentialEvent` trong cùng transaction.

Reconcile:
- Htx active members có `MemberCustomerId` non-null tại tenant có issuer Active nhưng chưa credential active → issue.
- Member không còn Active → revoke credential lý do machine-readable `member_not_active`.
- Evidence docs không còn Verified → **OQ-5 CHỐT 2026-12-21:** credential `Revoked` với reason `evidence_invalid` (terminal — KHÔNG auto-reactivate/resurrect; doc thay thế verified đủ điều kiện → issue credential MỚI qua path issue thường, không reactivate row cũ). KHÔNG xóa history.
- Batch size default 100; idempotent khi chạy lại.

### 4.3. Real-time validation

`ValidateForPresentationAsync` phải kiểm tra:
- Credential status Active, chưa Expired.
- Issuer status Active.
- Type evidence:
  - Identity/Business: tất cả evidence required hiện tại vẫn map tới vault docs `Verified`, not deleted. Nếu evidence set không đủ rule hiện hành → invalid.
  - HtxMemberActive: `SourceMemberId` tồn tại, `Member.Status=Active`, member thuộc tenant của issuer.
- Không expose lý do chi tiết cho partner; trả boolean + internal reason cho audit/log.

### 4.4. `CredentialPresentationService`

```csharp
Task<CreateCredentialPresentationResult> CreateAsync(
    Guid customerId, CreateCredentialPresentationRequest request, CancellationToken ct);

Task<VerifyCredentialPresentationResult> VerifyAsync(
    Guid staffUserId, Guid tenantId, string rawCode, string? idempotencyKey, CancellationToken ct);

Task RevokeAsync(Guid presentationId, Guid customerId, CancellationToken ct);
```

Create flow:
1. Validate customer token owner ở controller; service nhận customerId đã auth.
2. Validate target tenant tồn tại Active và `Priority_Enabled` hoặc tenant là partner HTX/participating credential network. Nếu cần flag riêng thì thêm config trong TenantPriorityConfig — không hardcode.
3. Validate tối đa 20 credential ids; tất cả thuộc customer, active, và real-time valid.
4. Ghi consent qua `IConsentService.GrantAsync` (PR1A — contract thật `GrantConsentCommand`): `Purpose=CredentialSharing`, `TenantScopeId=<targetTenantId>`, `Source=ConsentSource.Api`, `EvidenceReference=<pre-generated presentationId>`. Thứ tự bắt buộc để tránh circular ref: pre-generate presentation Id → grant consent (evidence ref = presentationId) → persist `CredentialPresentation` với `ConsentEvidenceReference=<consentId>` — cùng UOW. Không bỏ bước này.
5. Generate raw code random ≥128-bit; store SHA256 hash; TTL 10 phút; status Active.
6. Return raw code exactly once + expiresAt + presentationId. Không endpoint nào trả raw code sau đó.

Verify flow:
1. Staff JWT tenant_id phải khớp `TargetTenantId`; staff permission tối thiểu Owner/Staff hoặc `HtxMembershipOfficer` theo tenant type. Không cho anonymous public verify.
2. Hash input, constant-time comparison nếu feasible ở application layer; DB lookup by hash.
3. Expired/revoked/consumed/wrong tenant → generic invalid; không tiết lộ code tồn tại hay không.
4. Transaction: mark Active → Consumed atomically trước khi trả credential summary. Nếu concurrent, chỉ một request thành công.
5. Validate từng credential real-time. Chỉ trả credentials còn valid; nếu bất kỳ credential nào invalid thì vẫn trả kết quả với `allValid=false` và exclude invalid claims hoặc include status redacted? **Quyết định:** exclude invalid claims, trả `validCredentialCount` + `requestedCredentialCount`, không trả lý do nhạy cảm.
6. Ghi `DataAccessAudit` (PR1C `DataAccessAudit.Record` — đã tồn tại, MANDATORY không conditional): staff/tenant accessed credential summary, purpose `CredentialSharing`, reference presentationId.
7. Không trả `CustomerId`, evidence ids, vault keys, member number, phone/email/name.

### 4.5. Persistent credential sharing qua `SharingGrant` PR1B

PR5A phải hỗ trợ luồng sharing grant theo master plan, nhưng **không tạo grant store riêng**:

- Data categories — **OQ-1 CHỐT 2026-12-21 (owner approved granular):** append vào `SharingDataCategory` trong `PriorityConsentTypes.cs`, giữ `Credentials=5` legacy nghĩa "tất cả credential" (back-compat với grant/test hiện có):
  - `CredentialIdentity = 7` ↔ `IdentityVerified`
  - `CredentialBusiness = 8` ↔ `BusinessLicenseVerified`
  - `CredentialMembership = 9` ↔ `HtxMemberActive`
  - (`LoyaltySummary=6` đã chiếm — mới phải là 7/8/9, không reorder enum hiện có.)
- Customer tạo/thu hồi grant qua API sharing chung `/sharing/grants` của PR1B. Enum append + enforcement/read-path phải đi trong cùng PR — không lưu category trong bảng credential riêng.
- Convenience endpoint của PR5A chỉ là wrapper mỏng: chọn credential → map type sang category → gọi đúng consent/sharing service PR1B. Response trả grant id/category, không duplicate snapshot credential.
- Persistent read path cho staff là **session-bound**: staff chỉ đọc credential của khách trong active `PriorityVisitSession` thuộc tenant mình. Không cung cấp endpoint lookup arbitrary customer bằng GUID.
- Khi `SharingGrant` bị revoke/expired hoặc consent `CredentialSharing` bị thu hồi → read path fail-closed ngay ở request tiếp theo. Không cache positive trong PR5A.
- Mọi credential trả qua persistent path vẫn phải real-time valid như §4.3 và minimum disclosure như presentation.

Service contract bắt buộc:

```csharp
Task<IReadOnlyList<CustomerCredentialSummaryDto>> ListSharedForSessionAsync(
    Guid staffUserId, Guid tenantId, Guid prioritySessionId, CancellationToken ct);
```

---

## 5. API CONTRACT — Gateway

### 5.1. SysAdmin issuer admin — `2_Gateway/Controllers/CredentialIssuersAdminController.cs`

| Endpoint | Auth | Mục đích |
|---|---|---|
| `POST /api/v1/admin/credential-issuers` | SystemAdmin | create PendingReview hoặc Active? Mặc định create PendingReview; activate riêng |
| `GET /api/v1/admin/credential-issuers` | SystemAdmin | list/filter status/type |
| `POST /api/v1/admin/credential-issuers/{id}/activate` | SystemAdmin | activate |
| `POST /api/v1/admin/credential-issuers/{id}/suspend` | SystemAdmin | suspend reason |
| `POST /api/v1/admin/credential-issuers/{id}/revoke` | SystemAdmin | revoke terminal reason |

### 5.2. Customer credentials — `2_Gateway/Controllers/CustomerCredentialsController.cs`

| Endpoint | Auth | Mục đích |
|---|---|---|
| `GET /api/v1/credentials/my` | X-Customer-Token | list credential summaries của chính customer |
| `POST /api/v1/credentials/{id}/sharing` | X-Customer-Token + rate limit | convenience wrapper tạo persistent `SharingGrant` qua PR1B `{tenantId, expiresAt?, consentVersion}`; revoke dùng `/sharing/grants/{id}` chung |
| `POST /api/v1/credentials/presentations` | X-Customer-Token + rate limit | create one-time presentation `{targetTenantId, credentialIds[], consentVersion}` |
| `DELETE /api/v1/credentials/presentations/{id}` | X-Customer-Token | revoke trước khi dùng |

### 5.3. Partner verification — `2_Gateway/Controllers/PartnerCredentialsController.cs`

| Endpoint | Auth | Mục đích |
|---|---|---|
| `POST /api/v1/partner/credentials/verify-presentation` | staff JWT tenant | input `{code}` → consume + return summaries tối thiểu |
| `GET /api/v1/partner/credentials/by-session/{prioritySessionId}` | staff JWT tenant | persistent sharing read trong active priority session; yêu cầu sharing grant category còn hiệu lực + consent `CredentialSharing` |

### 5.4. Platform credential admin — có thể gộp `CredentialIssuersAdminController` hoặc tách `CustomerCredentialsAdminController`

| Endpoint | Auth | Mục đích |
|---|---|---|
| `POST /api/v1/admin/customers/{customerId}/credentials/{type}/issue` | SystemAdmin | issue Identity/Business sau khi vault docs verified |
| `POST /api/v1/admin/credentials/{id}/revoke` | SystemAdmin | revoke reason |

Rate limits: customer presentation create 10/ngày + 3/10 phút; verify 60/giờ/staff. Dùng policy infrastructure hiện có.

---

## 6. BACKGROUND RECONCILIATION

File dự kiến: `3_CoreHub/Services/Credentials/CredentialReconciliationWorker.cs` hoặc service + hosted wrapper theo pattern worker hiện có. Register trong Gateway host nếu worker cần PG; nếu pattern hiện có là ShopERP host thì follow architecture thật, nhưng KHÔNG tạo host mới.

- Interval config `Priority:CredentialReconcileIntervalMinutes` default 5, min 1 max 60.
- Xử lý batch Htx + evidence như §4.2.
- Worker fail một batch không kill host; log structured counts, không log customer id ở Information.
- Verification endpoint không phụ thuộc worker đã chạy vì có real-time validation.

---

## 7. UI THIN SURFACES

### 7.1. KhachLink `/priority/credentials`
- Page mới hoặc section trong Priority Hub tùy PR2C design; nếu page mới → NavMenu/Sitemap + E2E theo Gate 4.
- Hiển thị credential cards: loại, issuer display name, trạng thái, ngày cấp/hết hạn. Không hiển thị evidence file mặc định; link “Giấy tờ của tôi” đi vault hiện có nếu cần.
- Flow “Chia sẻ cho đối tác”:
  1. Chọn tenant đích từ QR/partner context (không free-text GUID).
  2. Chọn credential types cụ thể.
  3. Hiển thị consent copy rõ ràng + version.
  4. POST presentation → hiển thị mã/QR một lần + countdown expiry.
- Sau khi đóng dialog không thể xem lại raw code; có nút thu hồi nếu chưa dùng.

### 7.2. ShopERP staff/partner verify
- Component/page nhỏ `/partner/credentials/verify` hoặc tích hợp vào Priority Inbox nếu PR2B/PR5B design sẵn.
- Nhập/scan mã `VPC-...`; POST verify; hiển thị badges xanh/đỏ tối thiểu.
- Không hiển thị CustomerId; nếu cần đối chiếu người dùng, dùng mini-profile/session riêng đã có consent.
- Khi invalid: message chung “Mã không hợp lệ, đã hết hạn hoặc đã sử dụng”.

### 7.3. SysAdmin UI
Nếu đã có admin surface cho vault review, thêm actions issue credential trong cùng queue sau khi Verified. Không build admin app mới. Nếu chưa có UI phù hợp, API-only trong PR5A và UI admin defer sang PR5B/ops task — phải ghi rõ trong acceptance.

---

## 8. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects: domain/service → `VanAn.Core.Tests` với SQLite in-memory cho EF behavior + PG-specific migration review nếu cần; controller/integration → `VanAn.Integration.Tests`; bUnit → `VanAn.Core.Tests`/`VanAn.ShopERP.Tests` theo host.

### 8.1. Domain tests

| # | Test |
|---|---|
| T1 | `CredentialIssuer.Create` validate Platform/Official không tenant, Htx/TenantPartner bắt buộc tenant + trust level Tenant/Partner đúng, display name length |
| T2 | Issuer transitions PendingReview→Active/Suspended/Revoked guard đúng; terminal Revoked không reactivate |
| T3 | `CustomerCredential.Issue` validate customer/issuer/type/expires; status Active ban đầu |
| T4 | Credential transition invalid throws; mỗi valid transition có event type tương ứng |
| T5 | `CredentialPresentation` validate non-empty ids, max 20, TTL bounds, không lưu raw code |

### 8.2. Issuer service tests

| # | Test |
|---|---|
| T6 | Create HTX issuer cho tenant type HTX Active → PendingReview; tenant không HTX → reject |
| T7 | Duplicate active issuer same tenant/type bị chặn; race unique index đọc lại/409 không 500 |
| T8 | Activate tenant suspended/deleted → fail; activate valid → status Active + audit fields |
| T9 | Suspend/revoke issuer → validation credentials sau đó fail-closed |

### 8.3. Credential issue/reconcile tests

| # | Test |
|---|---|
| T10 | IdentityVerified thiếu front hoặc back Verified → không issue |
| T11 | IdentityVerified có front+back Verified → credential Active + 2 evidence rows + 1 Issued event |
| T12 | Rejected/Superseded/deleted docs không được chấp nhận làm evidence |
| T13 | BusinessLicenseVerified đúng doc type; IdCard không thể issue business credential |
| T14 | Issue cùng customer/type/issuer hai lần/idempotency race → 1 active credential duy nhất, không duplicate event |
| T15 | Revoke credential → status Revoked + append-only event; revoke lại idempotent/409 theo contract |
| T16 | Htx reconcile: member Active + issuer Active → credential HtxMemberActive created; member của tenant khác không dùng issuer này |
| T17 | Htx reconcile idempotent khi chạy 2 lần; member business tenant không tạo customer credential |
| T18 | Member Suspended/Resigned/Terminated → reconcile revoke credential; reactivate member không tự resurrect credential revoked nếu policy yêu cầu issue mới |
| T19 | Evidence reconcile: required doc bị supersede/delete → credential `Revoked` + event (OQ-5, terminal); replacement verified → credential cũ KHÔNG resurrect, issue mới qua path thường |

### 8.4. Presentation tests

| # | Test |
|---|---|
| T20 | Create presentation happy path: consent service called đúng purpose/scope/target/evidence; DB chỉ hash không raw |
| T21 | Create với credential không thuộc customer/inactive/invalid evidence → reject toàn bộ, không partial presentation |
| T22 | Raw code entropy/format; hai lần create không trùng hash; response không persist được reread |
| T23 | Expired/revoked/consumed/wrong tenant/unknown code đều generic invalid |
| T24 | Verify happy path: consume atomically, trả đúng summaries tối thiểu; không CustomerId/evidence ids/PII |
| T25 | Race hai verify cùng code → đúng một request success, request kia invalid |
| T26 | Credential valid lúc tạo nhưng member/doc invalid trước verify → excluded/fail-closed, `allValid=false` |
| T27 | Issuer suspended sau create → verify fail/exclude claims |
| T28 | Customer revoke trước verify → invalid; revoke sau consumed → no-op/409 deterministic |

### 8.5. API/UI/security tests

| # | Test |
|---|---|
| T29 | Customer endpoints: no token 401; IDOR list/presentation chỉ owner; rate-limit create |
| T30 | Staff verify tenant mismatch 403/generic invalid; non-staff/no JWT 401 |
| T31 | API JSON schema verify không chứa `customerId`, `r2Key`, `sha256`, `phone`, `email`, `fullName`, `memberNumber`, `vaultDocumentId` |
| T32 | Tenant isolation: tenant A staff không verify presentation target tenant B; tenant A không query credentials customer chỉ bằng id |
| T33 | bUnit KhachLink: consent copy hiển thị trước create; raw code chỉ trong dialog một lần; close/reopen không fetch lại raw |
| T34 | bUnit ShopERP: invalid code message generic; valid result badges không hiển thị identity/document identifiers |
| T35 | Persistent sharing wrapper map đúng credential type → granular data category (`CredentialIdentity`/`CredentialBusiness`/`CredentialMembership` per OQ-1); không tạo row grant riêng trong credential tables; unknown type → hard failure rõ |
| T36 | `by-session` happy path: active session đúng tenant + sharing grant active → chỉ trả credential type thuộc category đã share, real-time valid |
| T37 | Revoke sharing grant/consent → request `by-session` ngay sau đó deny/empty; không positive cache |
| T38 | `by-session` tenant mismatch/session ended/arbitrary customer không session → 403/404; response không chứa CustomerId/evidence identifiers |

### 8.6. E2E (Gate 4 — sau implement + build xanh)
Spec `6_Testing/e2e-tests/priority-credentials.spec.ts`:
1. Seed verified vault docs → admin issue IdentityVerified → customer thấy credential.
2. Customer tạo presentation cho tenant partner → staff nhập code → badges đúng; dùng lại code → invalid.
3. Supersede một evidence doc → verify presentation mới không còn credential invalid.
4. HTX member active reconcile → HtxMemberActive xuất hiện; suspend member → presentation verify không còn claim.

---

## 9. ACCEPTANCE

- [ ] Vault evidence và credential tách bạch rõ; partner verify không cấp quyền xem/download giấy tờ.
- [ ] Issuer phải Active do SystemAdmin approve mới phát huyệu lực; issuer suspended/revoked fail-closed.
- [ ] Identity/Business credentials chỉ issue từ đúng loại vault docs Verified; HtxMember chỉ từ Member Active của đúng HTX.
- [ ] Presentation one-time TTL ngắn, raw code không lưu DB, single-use, target tenant enforced.
- [ ] Real-time validation phát hiện evidence/member invalid ngay cả khi reconcile worker chưa chạy.
- [ ] Credential transitions append-only qua event table; không update/delete history.
- [ ] Consent `CredentialSharing` (TenantScopeId=target, Source=Api, EvidenceReference=presentationId) ghi cho mỗi presentation + `DataAccessAudit` mandatory khi verify/by-session đọc.
- [ ] Persistent credential sharing đi qua `SharingGrant` PR1B theo đúng category; revoke chặn ngay session-bound read; không registry song song.
- [ ] Cross-tenant response minimum disclosure; không PII/evidence identifiers.
- [ ] T1–T38 viết trước + PASS local/CI; guard-check PASS; additive migration; E2E PASS sau deploy.

---

## 10. RV 5-LAYER (sau deploy — positive-data assert, rule T4)

1. **API:** seed/verify docs thật → issue credential → `GET /credentials/my` assert có type cụ thể, không `200 []`.
2. **Static assets:** KhachLink/ShopERP credential surfaces load không 404.
3. **Playwright runtime:** tạo presentation không console error; raw code chỉ xuất hiện một lần.
4. **UI flow:** staff pilot verify code thật → consume; retry cùng code invalid; revoke evidence → presentation mới không còn claim.
5. **Manual browser:** suspend issuer hoặc member → verify fail-closed; kiểm tra `CustomerCredentialEvents` append-only có rows đúng.

STOP at first failure. Rollback: tắt feature/endpoint qua config; schema additive không cần rollback migration. Không xoá credential events đã ghi.

---

## 11. DEPENDENCIES & OPEN QUESTIONS

**Depends cứng:** PR1B consent purpose + scope/evidence; PR1C DataAccessAudit nếu đã tách; DV-1 vault; Membership aggregate. Đọc trước khi implement: `CustomerIdentityDocument`, `IdentityDocumentService`, `IdentityDocumentsController`, `MembershipApplicationService`, `Member`, actual PR1B consent API.

| # | Open question — STOP hỏi owner nếu chưa rõ |
|---|---|
| OQ-1 | ✅ CHỐT 2026-12-21 — owner duyệt granular: append `CredentialIdentity=7`/`CredentialBusiness=8`/`CredentialMembership=9` vào `SharingDataCategory` (giữ `Credentials=5` legacy = all). |
| OQ-2 | `IdentityVerified` yêu cầu front+back có đúng chính sách KYC hiện tại không? Nếu chỉ một mặt + portrait là đủ, phải cập nhật rule và consent/legal copy trước implement. |
| OQ-3 | HTX issuer auto-created PendingReview khi HTX onboard hay SystemAdmin tạo thủ công? Card cho phép tạo thủ công/API; PR5B có thể auto-provision trong onboarding. |
| OQ-4 | Tenant thường (không HTX) có được làm issuer trong pilot không? Card hỗ trợ type TenantPartner nhưng issuance rules v1 chỉ Platform/HTX; cần owner quyết nếu partner được issue riêng. |
| OQ-5 | ✅ CHỐT 2026-12-21 — owner duyệt `Revoked` (terminal, không reactivate; replacement verified → issue credential mới). |
