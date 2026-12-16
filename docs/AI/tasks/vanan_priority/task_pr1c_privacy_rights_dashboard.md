# TASK CARD PR1C — VANAN PRIORITY: PRIVACY RIGHTS + ACCESS AUDIT + DASHBOARD

> Status: ✅ **RV PRODUCTION PASSED 16/12/2026** — pushed `fd791734` + docs `4fcfb0ce`, CD deploy SUCCESS. Verified độc lập: 172/172 Core + 36/36 Integration Priority tests · migration Up() strictly additive (10 creates) · RV evidence: L1 3 tables `PrivacyRequests`/`DataAccessAudits`/`CustomerPrivacySettings` trên PG · L2 no-token 401 · L3 submit Access → 201 `dueAtUtc=+72h`, `slaState:OnTrack` · list/get scoped · **access-history audit live** (SubmitPrivacyRequest/ViewProfile/UpdatePrivacySettings/ExportData — `actorType/endpoint/outcome` đầy đủ) · idempotent resubmit same requestId · export JSON schema 1.0 (profile+consents đúng trạng thái) · PUT/GET settings persist · cancel → `CancelledByCustomer` · L4 internal: list+start-review+complete (`Fulfilled`) — Submitted→UnderReview→Completed, no-key 401 · L5 `PrivacyRetentionWorker` env NOT_SET = default OFF ✅ · SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.1/§5.1/§6/§8.4/AC-09/D-LEGAL · Plan `docs/AI/plans/vanan-priority-master-plan.md` Phase 1/PR1C · Depends: **PR1A**
> Phạm vi: `PrivacyRequest` workflow 72h, `DataAccessAudit` append-only, `CustomerPrivacySetting`, export/erasure/restriction workflow với legal-retention classification, privacy dashboard trong KhachLink Profile, E2E theo Gate 4. KHÔNG làm consent entities cơ bản (PR1A), KHÔNG làm cache enforcement (PR1B), KHÔNG sở hữu migration Customer opt-in flags (PR1D).
>
> **TDD bắt buộc:** viết test T1–T45 (§9) TRƯỚC, xem fail, mới implement. Không implement entity/service/endpoint/component chưa có test. Test DB dùng SQLite thật `DataSource=test_{guid};Mode=Memory;Cache=Shared` theo `6_Tests/VanAn.Core.Tests/TestInfrastructure/VanAnDbContextTestFactory.cs:35` — CẤM EF InMemory.
>
> **Quyết định đã chốt (không tranh luận lại):**
> - **Privacy rights miễn phí** theo SRS §10.3; không metering/phí cho xem/ẩn/xuất/thu hồi/yêu cầu xóa.
> - **Append-only trong retention window:** `DataAccessAudit` không update/delete nghiệp vụ. Xóa chỉ xảy ra trong retention purge worker theo lịch, có dry-run + kill-switch.
> - **Không hard-delete hồ sơ tài chính/kế toán.** Erasure workflow phải classify legal hold; Orders/Accounting/Invoice/Audit evidence/consent evidence được giữ theo nghĩa vụ pháp lý và chuyển sang restricted processing.
> - **Export không lưu payload trên server trong Phase 1.** Export generate on-demand, trả JSON machine-readable, ghi audit. Không tạo file/object-storage mới.
> - **Minor restricted = privacy-protective default.** Nếu `Customer.MinorRestricted=true`, cross-tenant sharing bị chặn và các hide flags mặc định/khóa ở mức bảo vệ cao nhất. **Ownership DB property thuộc PR1D** để tránh duplicate migration; PR1C implement policy/service/UI consume nó.
> - **Single-identity hard stop:** `PrivacyRequestId`, `DataAccessAuditId`, `CustomerPrivacySettingId` là business-key VO bị EF ignore; constructor/factory sync `Id = BusinessKey.Value`.
> - **Platform-level entities:** cả 3 entity PG-only, Base `TenantId=PlatformIds.PlatformTenant`, tenant thật nếu có nằm ở business column `AccessorTenantId`; query cross-tenant phải `.IgnoreQueryFilters()` có comment justification.
> - **UI Platform only:** dashboard dùng `VanAnCard/VanAnButton/VanAnModal` và tokens hiện có; không custom CSS rời. Premium trước hết là clarity/control theo §8.4, không reskin mass-market.

---

## 1. MỤC TIÊU / NON-GOALS

### 1.1. Mục tiêu backend
1. Domain entities:
   - `PrivacyRequest` — state machine + SLA 72h.
   - `DataAccessAudit` — append-only access history.
   - `CustomerPrivacySetting` — one-row-per-customer granular hide/show settings.
2. EF configurations + PG migration additive-only; SQLite Ignore vì PG-only.
3. `IPrivacyRightsService` trong CoreHub:
   - submit/list/cancel privacy request;
   - export machine-readable JSON;
   - settings get/update;
   - access-history query;
   - legal retention classification + erasure/restriction execution.
4. `IDataAccessAuditRecorder` + implementation để các surface ghi audit.
5. Retention worker cho `DataAccessAudit` theo pattern `IdentityDocsRetentionWorker`: dry-run mặc định, SystemSetting kill-switch, batch nhỏ.
6. Outbox events `PrivacyRequestCreated`, `PrivacyRequestCompleted` đúng SRS §6.

### 1.2. Mục tiêu Gateway API
Theo SRS §5.1, dưới base `/api/v1/priority`:
- `GET /privacy/access-history`
- `POST /privacy/requests`
- `GET /privacy/requests`
- `GET /privacy/requests/{id}`
- `GET /privacy/export`
- `GET/PUT /privacy/settings`

Thêm internal processing endpoints tối thiểu cho workflow admin/system:
- `GET /api/internal/priority/privacy/requests`
- `POST /api/internal/priority/privacy/requests/{id}/start-review`
- `POST /api/internal/priority/privacy/requests/{id}/complete`
- `POST /api/internal/priority/privacy/requests/{id}/reject`

Internal endpoints dùng `[InternalApiKey]` pattern `NetworkDashboardController`; không public.

### 1.3. Mục tiêu UI
- `PriorityPrivacySection.razor` trong KhachLink Profile:
  1. Consent status + revoke quick actions.
  2. Sharing grants + revoke.
  3. Granular privacy settings toggles.
  4. Access history gần nhất.
  5. Privacy requests + SLA badge.
  6. Export JSON button.
- E2E `6_Testing/e2e-tests/priority-privacy-dashboard.spec.ts` theo Gate 4.

### 1.4. Non-goals
- Không build Priority Hub `/priority` (PR2C).
- Không build admin privacy operations UI (có thể phase sau); Phase 1 chỉ internal API workflow.
- Không xóa/replicate Customer canonical toàn hệ thống ngoài phạm vi legal classification đã chốt ở §6.
- Không implement premium token variant đầy đủ; đó là PR2C. PR1C chỉ dùng tokens/components hiện có và layout premium-clear.
- Không sở hữu migration `Customer.PriorityEnabled/PriorityMode/MinorRestricted` (PR1D). Nếu chưa merge PR1D, policy minor phải compile qua interface/adapter rõ ràng hoặc test được bật sau merge — không duplicate column.

---

## 2. CODE REUSE / EVIDENCE — KHÔNG VIẾT LẠI

| Nhu cầu | Precedent/file hiện có | Cách reuse |
|---|---|---|
| Consent/sharing data | PR1A `IConsentService`, `ISharingGrantService` | dashboard/export/erasure dùng service/API, không query ad-hoc tràn lan |
| Platform entity pattern | `CustomerIdentityDocument` + configuration | copy `PlatformIds.PlatformTenant`, factory Create, logical CustomerId |
| Append-only audit pattern | `1_Shared/Domain/Audit/AuditLog.cs` | copy immutability/factory pattern nhưng tách entity vì retention/volume khác theo SRS |
| Retention worker | `3_CoreHub/Services/IdentityDocument/IdentityDocsRetentionWorker.cs` | copy dry-run + batch + SystemSetting kill-switch; không tạo framework worker mới |
| Encryption | `EncryptedStringConverter` trong `CustomerConfiguration.cs` | encrypt free-text `CustomerNote`, `ResolutionNotes`, `LegalHoldSummary` |
| Customer token auth | `IdentityDocumentsController`, `MembershipApplicationsController` | copy `X-Customer-Token` + `CustomerTokenValidationHelper.ValidateAsync` |
| Internal API auth | `NetworkDashboardController` `[InternalApiKey]` | internal privacy workflow endpoints |
| Profile section pattern | `5_WebApps/KhachLink/Pages/Profile.razor` (`MyConversationsSection`, localStorage `customer_token`, load in `OnAfterRenderAsync`) | mount `PriorityPrivacySection` và tự load trong section |
| UI components | `VanAn.UI.Platform.Components` (`VanAnCard`, `VanAnButton`, `VanAnModal`, data/list components hiện có) | không custom HTML/CSS bypass |
| KhachLink HTTP service | `5_WebApps/KhachLink/Services/MyConversationsHttpService.cs`, `IdentityDocsHttpService.cs` | tạo `PriorityPrivacyHttpService` cùng pattern, đăng ký trong `Program.cs` |
| Test SQLite thật | `VanAnDbContextTestFactory.cs:35` | service/model tests |
| E2E location | `6_Testing/e2e-tests/*.spec.ts` | thêm `priority-privacy-dashboard.spec.ts` vì UI layout change |

---

## 3. DOMAIN MODEL CHI TIẾT

**Chốt placement:** entities đặt trong `1_Shared/Domain/Aggregates/PriorityPrivacyAggregate/` theo cùng precedent/placement của PR1A để tránh merge conflict song song. Namespace/type vẫn thuộc shared domain trong assembly `1_Shared` — single source of truth; không tạo assembly/domain mới và không duplicate class. Enums/VOs privacy cũng nằm trong folder này.

### 3.1. Enums + VOs

```csharp
public record PrivacyRequestId(Guid Value);
public record DataAccessAuditId(Guid Value);
public record CustomerPrivacySettingId(Guid Value);

public enum PrivacyRequestType
{
    Access = 1,
    Export = 2,
    Erasure = 3,
    Restriction = 4
}

public enum PrivacyRequestStatus
{
    Submitted = 1,
    UnderReview = 2,
    Completed = 3,
    Rejected = 4,
    Cancelled = 5
}

public enum PrivacyRequestOutcome
{
    None = 0,
    Fulfilled = 1,
    PartiallyRestricted = 2,
    RejectedLegalBasis = 3,
    CancelledByCustomer = 4
}

public enum DataAccessActorType { Customer = 1, Staff = 2, SystemAdmin = 3, System = 4 }
public enum DataAccessAction { ViewProfile = 1, ExportData = 2, SubmitPrivacyRequest = 3, UpdatePrivacySettings = 4, RevokeConsent = 5, RevokeSharingGrant = 6, ErasureExecuted = 7, RestrictionExecuted = 8 }
public enum DataAccessOutcome { Allowed = 1, Denied = 2, Partial = 3, Error = 4 }
```

### 3.2. `PrivacyRequest`

Properties tối thiểu:
- `PrivacyRequestId PrivacyRequestId` ignored
- `Guid CustomerId` logical reference
- `PrivacyRequestType Type`
- `PrivacyRequestStatus Status`
- `PrivacyRequestOutcome Outcome`
- `DateTime RequestedAt` UTC server-side
- `DateTime DueAt` UTC = `RequestedAt + 72h`
- `DateTime? StartedReviewAt`
- `DateTime? CompletedAt`
- `DateTime? CancelledAt`
- `string? CustomerNote` encrypted max 1000 plaintext
- `string? ResolutionNotes` encrypted max 1000 plaintext
- `string? LegalHoldSummary` encrypted max 1000 plaintext
- `Guid? AssignedToUserId` nullable logical platform user/staff
- `string? IdempotencyKey` max 100
- `Guid? CorrelationId`

Domain methods:
- `Create(...)`: status `Submitted`, set DueAt +72h, sync single identity.
- `StartReview(userId, utcNow)`: only `Submitted → UnderReview`.
- `Complete(outcome, notes, legalHoldSummary, utcNow)`: only `Submitted/UnderReview → Completed`.
- `Reject(reason, utcNow)`: only `Submitted/UnderReview → Rejected`.
- `Cancel(utcNow)`: only `Submitted/UnderReview → Cancelled`.
- `IsOverdue(utcNow)`: non-final && `utcNow > DueAt`.
- `SlaState(utcNow)` hoặc service computed: `OnTrack` (>12h còn lại), `DueSoon` (≤12h), `Overdue`, `Closed`.

Indexes:
- `(CustomerId, RequestedAt DESC)`
- `(Status, DueAt)` cho SLA queue
- unique `(CustomerId, Type, IdempotencyKey)` khi key non-null

### 3.3. `DataAccessAudit`

Properties tối thiểu:
- `DataAccessAuditId DataAccessAuditId` ignored
- `Guid CustomerId`
- `DataAccessActorType ActorType`
- `Guid? ActorUserId`
- `Guid? AccessorTenantId` — tenant thật truy cập; null cho customer self/system platform
- `DataAccessAction Action`
- `ConsentPurposeKind? Purpose`
- `SharingDataCategory? DataCategory`
- `string? FieldsAccessed` max 1000 — danh sách field/category, KHÔNG values
- `string Endpoint` max 200
- `DataAccessOutcome Outcome`
- `string? ReasonCode` max 100
- `DateTime AccessedAt` UTC server-side
- `Guid? CorrelationId`

Rules:
- Append-only trong retention window; không method mutate.
- Không chứa value PII (không phone/email/name/preference value). Chỉ metadata field names.
- Indexes `(CustomerId, AccessedAt DESC)`, `(AccessorTenantId, AccessedAt DESC)`, `(ActorType, AccessedAt DESC)`.
- Retention purge là exception hạ tầng, không phải business edit.

### 3.4. `CustomerPrivacySetting`

One row per customer. Properties:
- `CustomerPrivacySettingId CustomerPrivacySettingId` ignored
- `Guid CustomerId` unique
- `bool HideBasicProfileFromTenants`
- `bool HideContactInfoFromTenants`
- `bool HidePreferencesFromTenants`
- `bool HideCredentialsFromTenants`
- `bool HideLoyaltySummaryFromTenants`
- `bool HidePresenceHistoryFromTenants`
- `DateTime UpdatedAt`
- `Guid? CorrelationId`

Methods:
- `CreateDefault(customerId, utcNow)` — tất cả false trừ khi minor policy override.
- `Update(...)` — cập nhật có kiểm tra minor restriction qua service, không domain tự query Customer.
- `ApplyMinorProtection(utcNow)` — set tất cả hide flags true. Method domain thuần, service quyết định khi nào gọi.

---

## 4. EF CORE + MIGRATION

### 4.1. Files
1. `1_Shared/Domain/Aggregates/PriorityPrivacyAggregate/*` — enums, VOs, entities.
2. `3_CoreHub/Infrastructure/Configurations/PrivacyRequestConfiguration.cs`
3. `3_CoreHub/Infrastructure/Configurations/DataAccessAuditConfiguration.cs`
4. `3_CoreHub/Infrastructure/Configurations/CustomerPrivacySettingConfiguration.cs`
5. `3_CoreHub/Infrastructure/IVanAnDbContext.cs` + `VanAnDbContext.cs` DbSets.
6. `3_CoreHub/Infrastructure/ShopERPDbContext.cs` contract DbSets + Ignore PG-only.
7. `3_CoreHub/Infrastructure/Migrations/<timestamp>_AddPriorityPrivacyRights.cs` additive-only.
8. `3_CoreHub/Services/Privacy/*` service + worker.
9. `1_Shared/Domain/OutboxMessage.cs` — chỉ thêm `EventTypes.PrivacyRequestCreated/PrivacyRequestCompleted` constants; implementation write vẫn là `OutboxEvent` như trên.
10. `2_Gateway/Controllers/PriorityPrivacyController.cs` + internal controller.

### 4.2. Config requirements
- EF ignore tất cả business-key VO.
- `CustomerNote`, `ResolutionNotes`, `LegalHoldSummary` encrypted bằng `EncryptedStringConverter` với purpose riêng:
  - `PrivacyRequest.CustomerNote`
  - `PrivacyRequest.ResolutionNotes`
  - `PrivacyRequest.LegalHoldSummary`
- `FieldsAccessed`, `Endpoint`, `ReasonCode` không chứa value PII nên không cần encrypt, nhưng max length và validation bắt buộc.
- Không dùng JSONB/PG-specific nếu làm SQLite test khó; scalar strings đủ cho phase 1.
- Migration additive-only; không đụng bảng cũ.

---

## 5. SERVICE SEMANTICS

### 5.1. `IPrivacyRightsService`

```csharp
public interface IPrivacyRightsService
{
    Task<PrivacyRequestDto> SubmitRequestAsync(SubmitPrivacyRequestCommand command, CancellationToken ct);
    Task<IReadOnlyList<PrivacyRequestDto>> ListMyRequestsAsync(Guid customerId, CancellationToken ct);
    Task<PrivacyRequestDto?> GetMyRequestAsync(Guid customerId, Guid requestId, CancellationToken ct);
    Task<PrivacyRequestDto?> CancelMyRequestAsync(Guid customerId, Guid requestId, string? idempotencyKey, CancellationToken ct);

    Task<PrivacyExportDto> ExportMyDataAsync(Guid customerId, CancellationToken ct);
    Task<CustomerPrivacySettingDto> GetSettingsAsync(Guid customerId, CancellationToken ct);
    Task<CustomerPrivacySettingDto> UpdateSettingsAsync(Guid customerId, UpdatePrivacySettingsCommand command, CancellationToken ct);
    Task<PagedResult<DataAccessAuditDto>> GetAccessHistoryAsync(Guid customerId, int page, int pageSize, CancellationToken ct);

    Task<PrivacyRequestDto> StartReviewAsync(Guid requestId, Guid actorUserId, CancellationToken ct);
    Task<PrivacyRequestDto> CompleteAsync(Guid requestId, CompletePrivacyRequestCommand command, CancellationToken ct);
    Task<PrivacyRequestDto> RejectAsync(Guid requestId, string reason, Guid actorUserId, CancellationToken ct);
}
```

### 5.2. Submit request rules

- `type` required, unknown → 400.
- Idempotent by `(customerId,type,idempotencyKey)`; repeated submit returns existing open/completed request created for key.
- Tối đa một open request cùng type/customer. Nếu đã có open request → trả existing hoặc 409; **chốt 409** với `existingRequestId` để tránh duplicate workflow.
- `Access` và `Export` có thể auto-complete sau khi export/access package generated. Phase 1: submit vẫn tạo row; export endpoint trực tiếp cũng ghi audit. Không tự complete nếu chưa generate thành công.
- `Erasure`/`Restriction` luôn vào workflow review.
- SLA `DueAt=RequestedAt+72h`, không business-hours adjustment.
- Outbox events `PrivacyRequestCreated/PrivacyRequestCompleted` phải dùng runtime path hiện có `IOutboxRepository.EnqueueAsync(new OutboxEvent(...))` trong cùng transaction như PR1A; không dùng legacy `OutboxMessage.Create`.

### 5.3. Access audit recording

`IDataAccessAuditRecorder`:
```csharp
Task RecordAsync(DataAccessAuditEntry entry, CancellationToken ct);
```

Bắt buộc ghi khi:
- Customer xem access history/settings/export.
- Customer submit/cancel privacy request.
- Customer revoke consent/sharing từ dashboard/API PR1A nếu integration đã merge.
- Enforcement/shared-profile endpoint PR1B trả allowed/partial/denied nếu integration đã merge.
- Erasure/restriction execution chạy.

Recorder không được làm fail business operation nếu audit write transient? **Chốt:** audit là compliance-critical cho operations đọc/xuất dữ liệu cá nhân; nếu audit write fail thì operation trả 503/fail-closed. Chỉ invalidate/cache-type operations không cần audit. Test T21.

### 5.4. Settings semantics

- `GET settings` auto-create default row nếu chưa có, trong cùng transaction.
- Update là full replace các boolean đã định nghĩa; không sparse/JSON tự do.
- Nếu `Customer.MinorRestricted=true`:
  - service force tất cả hide flags true;
  - request update cố tắt hide flags trả `409 minor_restricted` hoặc silently force? **Chốt 409** để transparent, dashboard disable toggles và giải thích.
- Privacy settings là additional restriction: nếu hide=true thì cross-tenant sharing bị deny kể cả consent/grant còn hiệu lực. PR1B cần consume khi merge.

---

## 6. EXPORT / ERASURE / RESTRICTION + LEGAL RETENTION

### 6.1. Export format machine-readable

`GET /api/v1/priority/privacy/export` response:
- `Content-Type: application/json; charset=utf-8`
- `Content-Disposition: attachment; filename="vanan-privacy-export-{customerId:N}-{yyyyMMddHHmmss}.json"`
- `Cache-Control: no-store`

Schema:
```json
{
  "schemaVersion": "1.0",
  "generatedAtUtc": "iso",
  "customer": {
    "customerId": "guid",
    "fullName": "...",
    "phoneNumber": "...",
    "email": "...",
    "birthday": "date|null",
    "customerTier": "...",
    "loyaltyPoints": 0,
    "priorityEnabled": false,
    "priorityMode": false,
    "minorRestricted": false
  },
  "consents": [],
  "sharingGrants": [],
  "privacySettings": {},
  "privacyRequests": [],
  "accessHistory": [],
  "legalRetention": {
    "noteVi": "Một số dữ liệu có thể được giữ theo nghĩa vụ pháp lý/kế toán sau khi thu hồi hoặc yêu cầu xóa.",
    "categories": [
      {"key":"orders_accounting_invoices","retentionClass":"legal_hold"},
      {"key":"consent_evidence","retentionClass":"legal_evidence"},
      {"key":"security_access_audit","retentionClass":"retention_window"}
    ]
  }
}
```

Rules:
- Nếu PR1D chưa merge, các priority flags chỉ include khi property tồn tại; sau merge schema vẫn `1.0` vì fields additive.
- Export chỉ self-service qua customer token.
- Export phải ghi `DataAccessAudit` action `ExportData` outcome Allowed/Error.

### 6.2. Legal retention classification matrix

Implement `IPrivacyErasurePlanner` hoặc static policy service. Output typed, không string tự do:

| Data category | Phase-1 classification | Action khi erasure complete |
|---|---|---|
| Orders / AccountingEntries / ElectronicInvoices / payment evidence | `LegalHold` | không xóa; restrict processing; ghi `LegalHoldSummary` |
| System `AuditLog` / security logs | `LegalHold` | không xóa trong Phase 1 |
| `CustomerConsent` ledger | `LegalEvidence` | không xóa rows; append revoke cho purposes không còn được phép xử lý |
| `DataAccessAudit` | `RetentionWindow` | giữ đến hết retention rồi purge worker |
| `PrivacyRequest` | `LegalEvidence` | giữ tối thiểu trong Phase 1; không purge tự động |
| `SharingGrant` active | `RevocableNow` | revoke tất cả, không hard-delete row trong Phase 1 |
| `CustomerPrivacySetting` | `OperationalPrivacyControl` | set maximum hide; không xóa ngay vì cần enforce restriction |
| Customer direct identifiers (`FullName`, phone, email, birthday) | `AnonymizationCandidate` | chỉ pseudonymize nếu planner xác nhận không còn legal-hold business records trong PG; ngược lại restriction-only |
| Preferences/credentials/visit history | `PriorityControlledData` | hide/revoke cross-tenant processing; physical deletion khi các aggregate đó có owner task riêng |

### 6.3. Erasure execution — Phase 1 chốt thận trọng

Khi admin/internal complete `Erasure`:
1. Validate state transition.
2. Chạy planner classify.
3. Revoke tất cả sharing grants active.
4. Append revoke cho consent purposes không cần giữ xử lý; không xóa ledger.
5. Set privacy settings maximum hide.
6. Nếu PR1D đã merge: disable `PriorityEnabled`/`PriorityMode` qua method domain của Customer, không set property trực tiếp.
7. Nếu planner không thấy legal-hold business records trong PG: pseudonymize direct identifiers trong canonical Customer. Pseudonym format deterministic/non-reversible, không chứa phone/email cũ.
8. Nếu có legal hold: KHÔNG pseudonymize; outcome `PartiallyRestricted` + `LegalHoldSummary` mô tả category.
9. Complete request + emit `PrivacyRequestCompleted` trong cùng transaction.
10. Idempotent: complete lại cùng request không chạy side effects lần hai.

**Không xóa Customer row** trong Phase 1 vì customer được replicate/liên kết order/loyalty cross-system. Đây là quyết định an toàn; full physical erasure cross-tenant cần owner architecture task riêng.

### 6.4. Restriction execution

Khi complete `Restriction`:
- revoke sharing grants theo scope request nếu có; Phase 1 request body không có scope phức tạp nên áp maximum hide + revoke tất cả sharing grants.
- không pseudonymize identifiers.
- outcome `Fulfilled` hoặc `PartiallyRestricted` nếu có legal-hold processing bắt buộc.

---

## 7. RETENTION WORKER

File đề xuất: `3_CoreHub/Services/Privacy/PrivacyDataRetentionWorker.cs` hoặc cùng folder pattern `IdentityDocsRetentionWorker`.

Requirements:
- Background service chạy schedule nhẹ (vd 1 lần/ngày) nhưng không hardcode magic không config.
- Chỉ purge `DataAccessAudit` quá retention window.
- Default retention **730 ngày** (24 tháng) qua config/SystemSetting `PrivacyAuditRetentionDays`.
- Dry-run mặc định TRUE khi chưa có SystemSetting explicit.
- Kill-switch SystemSetting `PrivacyRetentionWorker_Enabled` default false/off theo precedent.
- Batch size nhỏ (vd 500) + log count dry-run/deleted, không log customerId hàng loạt nếu không cần.
- Không purge `PrivacyRequest`/consent ledger trong card này.
- Worker phải idempotent và an toàn khi chạy nhiều instance: dùng batch delete theo ids đã select hoặc transaction rõ ràng.

---

## 8. GATEWAY API + KHACHLINK UI

### 8.1. API customer-facing

Base `/api/v1/priority/privacy`, auth `X-Customer-Token`:

| Endpoint | Behavior |
|---|---|
| `GET /access-history?page=1&pageSize=20` | trả history của chính customer, mới nhất trước; pageSize max 50 |
| `POST /requests` `{type, customerNote?, idempotencyKey?}` | tạo PrivacyRequest; duplicate open → 409 + existing id |
| `GET /requests` | list requests của customer + SLA status |
| `GET /requests/{id}` | detail nếu thuộc customer; otherwise 404 |
| `GET /export` | JSON attachment; audit ExportData |
| `GET /settings` | auto-create default; trả booleans + minorRestricted |
| `PUT /settings` | full update; minor restricted cố tắt protection → 409 |

### 8.2. Internal processing API

`/api/internal/priority/privacy/requests` + `[InternalApiKey]`:
- list theo status/type/overdue với paging.
- start-review/complete/reject.
- complete Erasure/Restriction phải gọi execution service trong transaction/use-case, không chỉ đổi status.

### 8.3. KhachLink HTTP service

Thêm `5_WebApps/KhachLink/Services/PriorityPrivacyHttpService.cs` và đăng ký scoped trong `Program.cs` gần các customer services hiện có.

Methods tối thiểu:
- `GetConsentsAsync()` / `RevokeConsentAsync()` — reuse PR1A endpoints.
- `GetSharingGrantsAsync()` / `RevokeSharingGrantAsync()`.
- `GetSettingsAsync()` / `UpdateSettingsAsync()`.
- `GetAccessHistoryAsync(page=1,pageSize=10)`.
- `GetRequestsAsync()` / `SubmitRequestAsync()` / `CancelRequestAsync()`.
- `GetExportUrl()` hoặc trigger download theo pattern browser hiện có.

Service lấy `customer_token` từ localStorage giống `MyConversationsHttpService`/Profile sections; không inject/query DB.

### 8.4. `PriorityPrivacySection.razor`

Mount trong `5_WebApps/KhachLink/Pages/Profile.razor` theo ordering đã chốt chung với PR1D: `loyalty-hero` → `PriorityOptInSection` (PR1D, nếu đã merge) → **`PriorityPrivacySection`** → Zone 2 contextual cards → các section hiện có. Nếu PR1D chưa merge, privacy section đặt ngay sau loyalty hero; khi PR1D merge, opt-in chèn phía trên privacy. Component tự load trong `OnAfterRenderAsync(firstRender)` để tránh prerender localStorage gap.

Layout đề xuất:
1. Header card premium-clarity:
   - Title “Quyền riêng tư của bạn”
   - subtitle “Bạn kiểm soát ai được xem dữ liệu nào — và có thể thu hồi bất cứ lúc nào.”
   - nút Export JSON.
2. Consent controls:
   - từng purpose: label tiếng Việt dễ hiểu, trạng thái, scope tenant/global, nút Thu hồi nếu granted.
   - không hiển thị legal text dài mặc định; có expand/modal.
3. Sharing grants:
   - tenant display name nếu API cung cấp, category, hạn, trạng thái, nút Thu hồi.
4. Privacy settings:
   - toggles HideBasicProfile/HideContactInfo/HidePreferences/HideCredentials/HideLoyalty/HidePresence.
   - minor restricted → disabled + explanation.
5. Access history:
   - 5–10 rows gần nhất, thời gian relative/absolute rõ, actor type/tenant, category/fields, outcome.
6. Privacy requests:
   - list type/status/SLA badge: xanh `Còn Xh`, vàng `Sắp hết hạn`, đỏ `Quá hạn`, xám `Hoàn tất/Từ chối`.
   - buttons yêu cầu Xem/Xuất/Xóa/Hạn chế qua modal xác nhận.

UI rules:
- Dùng `VanAnCard`, `VanAnButton`, `VanAnModal`, badge/utility classes hiện có.
- Không custom CSS rời ngoài `wwwroot` component CSS hiện có; nếu cần spacing/visual, dùng tokens/utility.
- Không hiển thị raw GUID cho end-user trừ khi cần reference ngắn (8 ký tự) trong privacy request.
- Khi chưa login/token thiếu: section fail-open hide theo pattern Profile, không hiện lỗi đỏ.
- Khi API lỗi sau login: card nhỏ “Không tải được dữ liệu quyền riêng tư” + retry; không crash Profile.

---

## 9. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects:
- Domain/service/worker: `6_Tests/VanAn.Core.Tests/Priority/PrivacyRightsServiceTests.cs`, `PrivacyRetentionWorkerTests.cs`.
- API: `6_Tests/VanAn.Integration.Tests/PriorityPrivacyEndpointTests.cs`.
- UI bUnit: `6_Tests/VanAn.Core.Tests/KhachLink/PriorityPrivacySectionTests.cs`.
- E2E: `6_Testing/e2e-tests/priority-privacy-dashboard.spec.ts`.

### 9.1. Domain/EF tests

| # | Test |
|---|---|
| T1 | `PrivacyRequest.Create` sync `Id == PrivacyRequestId.Value`, status Submitted, DueAt đúng +72h |
| T2 | `DataAccessAudit` factory sync identity + append-only, không có mutation method |
| T3 | `CustomerPrivacySetting.CreateDefault` sync identity + defaults false |
| T4 | EF ignore 3 business-key VOs; không có column identity phụ |
| T5 | Encrypted roundtrip `CustomerNote/ResolutionNotes/LegalHoldSummary` |
| T6 | Unique one-row-per-customer cho `CustomerPrivacySetting` |
| T7 | Valid transitions: Submitted→UnderReview→Completed pass |
| T8 | Invalid transitions: Completed→UnderReview, Rejected→Completed, Cancelled→Complete đều throw |
| T9 | `IsOverdue` đúng ở 71h59, 72h01 và final status không overdue |

### 9.2. Service workflow/idempotency tests

| # | Test |
|---|---|
| T10 | Submit Erasure creates request + outbox `PrivacyRequestCreated` cùng transaction |
| T11 | Submit cùng idempotency key 2 lần trả cùng request, không duplicate |
| T12 | Submit cùng type khác key khi đang open → 409/existingRequestId |
| T13 | Customer cancel open request pass; cancel completed request fail |
| T14 | SLA state OnTrack/DueSoon/Overdue/Closed đúng boundary 12h |
| T15 | StartReview chỉ internal actor, set AssignedToUserId/StartedReviewAt |
| T16 | Complete request emits đúng một `PrivacyRequestCompleted` |
| T17 | Reject requires reason; outcome/status/notes encrypted đúng |
| T18 | Get/List chỉ trả requests của customer token; customer khác không thấy |
| T19 | Page access history clamp pageSize max 50 và sort mới nhất trước |
| T20 | GET settings lần đầu auto-create default row và lần sau không duplicate |
| T21 | Audit write fail khi export → export fail-closed 503, không trả data |
| T22 | Audit rows không chứa plaintext PII values — scan FieldsAccessed/Endpoint/ReasonCode với phone/email seed |

### 9.3. Settings/minor policy tests

| # | Test |
|---|---|
| T23 | Update settings full replace persist đúng booleans + UpdatedAt |
| T24 | MinorRestricted=true force hide flags true |
| T25 | MinorRestricted=true cố update hide=false → 409 và DB không đổi |
| T26 | MinorRestricted=false update bình thường |
| T27 | Hide setting là additional restriction: policy evaluator/service trả deny dù consent+grant đang allow (integration với PR1B khi đã merge; nếu chưa merge test ở policy interface nội bộ) |

### 9.4. Export/erasure/restriction tests

| # | Test |
|---|---|
| T28 | Export schema có `schemaVersion`, customer positive data, consents/grants/settings/request/audit arrays đúng customer |
| T29 | Export không include customer khác; tenant filter/cross-tenant isolation pass |
| T30 | Export response headers `application/json`, attachment filename, `Cache-Control: no-store` |
| T31 | Erasure complete revoke tất cả active sharing grants và append consent revocations, không xóa ledger rows |
| T32 | Erasure với order/accounting legal hold → outcome PartiallyRestricted, customer identifiers không bị pseudonymize |
| T33 | Erasure không legal hold → identifiers pseudonymized không chứa phone/email/name cũ; row Customer vẫn tồn tại cho FK |
| T34 | Complete Erasure idempotent: gọi 2 lần không revoke/pseudonymize side effects lần hai |
| T35 | Restriction complete set maximum hide + revoke sharing nhưng không pseudonymize identifiers |

### 9.5. API/security tests

| # | Test |
|---|---|
| T36 | Thiếu/sai customer token trên mọi customer endpoint → 401; token A không đọc/cancel request B |
| T37 | Internal endpoints thiếu/sai internal key → 401/403 |
| T38 | Unknown request type, malformed note quá dài, invalid page → 400; không 500 |

### 9.6. UI bUnit tests

| # | Test |
|---|---|
| T39 | Chưa có customer_token → section không render và không gọi API |
| T40 | Có token + positive API data → render consent/sharing/settings/access-history/request rows |
| T41 | Nút revoke consent gọi đúng endpoint rồi refresh trạng thái revoked |
| T42 | Toggle settings gọi PUT và hiển thị trạng thái mới; lỗi 409 minor hiển thị explanation |
| T43 | SLA badge render đúng xanh/vàng/đỏ/xám theo due time mock |
| T44 | API fail sau login → error card retry, không crash Profile |
| T45 | Export button gọi đúng export endpoint/download helper |

### 9.7. E2E bắt buộc theo Gate 4

`6_Testing/e2e-tests/priority-privacy-dashboard.spec.ts` tối thiểu:
1. Seed/login customer test có consent + sharing grant + access audit positive.
2. Mở `/profile` → privacy section visible, có dữ liệu thật (không assert empty state).
3. Revoke một consent → UI cập nhật revoked.
4. Toggle một privacy setting → reload vẫn persist.
5. Access history có row positive sau export/action.
6. Export JSON trả file/response có `schemaVersion`.
7. Submit Erasure request → row xuất hiện với SLA badge `Còn`/`Sắp hết hạn`.
8. Regression non-priority customer journey: Profile vẫn render được khi không có priority data.

**TDD order:** T1–T9 trước entity/config; T10–T22 trước service/API; T23–T35 trước policy/export/erasure; T36–T38 trước controller security hardening; T39–T45 trước component; E2E viết cùng commit UI theo Gate 4 nhưng chạy sau deploy/RV.

---

## 10. OBSERVABILITY / SECURITY / MULTI-TENANCY

- Log chỉ ids/action/status/reason/duration; không log note free-text hay export payload.
- Dashboard/API không trả internal `ActorUserId` chi tiết cho customer nếu không cần; hiển thị actor type/tenant đã đủ.
- Rate limit export endpoint nếu Gateway đã có middleware phù hợp; nếu chưa, thêm note follow-up chứ không tự build framework.
- Access history chỉ self-service; staff xem audit của customer phải qua admin/internal flow sau, không nằm trong dashboard public.
- Mọi query platform-level dùng `.IgnoreQueryFilters()` với comment justification và filter CustomerId/AccessorTenantId tường minh.
- Export có thể chứa PII — bắt buộc no-store, không cache, không log response body.

---

## 11. DEPLOYMENT NOTES

1. Deploy sau PR1A migration/app.
2. Migration privacy additive-only có thể chạy trước app mới.
3. Retention worker mặc định dry-run/off cho tới khi owner bật explicit SystemSetting.
4. Dashboard có thể deploy trước PR1D; nếu không có priority data, section vẫn render trạng thái not-granted hoặc hide theo design đã test.
5. DPIA/legal review là release gate của toàn Phase 1; PR1C phải cung cấp classification matrix và test evidence cho DPIA note.

---

## 12. RUNTIME VERIFICATION (RV) — 5 LAYERS, POSITIVE-DATA ASSERT

**Điều kiện:** PR1A deployed; test customer thật có ít nhất 1 consent, 1 sharing grant, 1 access audit/action để không assert empty.

### Layer 1 — API/schema
- PG có 3 bảng mới; `PrivacyRequests` insert test positive.
- `GET /api/v1/priority/privacy/settings` bằng token trả settings thật, không empty/error.

### Layer 2 — export/access history
- `GET /privacy/export` trả JSON có customer test positive data + `schemaVersion`.
- Sau export, `GET /privacy/access-history` có row `ExportData` mới nhất.
- Raw access-history không chứa phone/email value.

### Layer 3 — workflow 72h
- `POST /privacy/requests` type Erasure → response có `dueAt` đúng khoảng 72h.
- Internal start-review/complete trên môi trường test → status Completed và event outbox `PrivacyRequestCompleted`.
- Positive assert: sharing grant trước đó Active, sau erasure Revoked.

### Layer 4 — UI runtime
- Mở KhachLink `/profile` bằng browser thật: privacy section hiển thị consent/sharing/access history positive.
- Revoke consent từ UI → reload vẫn revoked.
- Toggle setting → reload persist.
- Không có lỗi console blocking; nếu API fail thì retry card xuất hiện, không crash whole Profile.

### Layer 5 — tenant/customer isolation + worker
- Customer B không xem được request/history customer A (API test bằng token B).
- Bật retention worker dry-run trên test env với audit giả quá hạn seed trực tiếp DB: log count dry-run >0; không delete khi dry-run true.
- Không echo token/secret vào report.

---

## 13. ROLLBACK PLAN

### App rollback
1. Revert KhachLink/Gateway/CoreHub deploy về version trước.
2. Bảng mới vẫn tồn tại nhưng app cũ không đọc/ghi ⇒ an toàn.
3. Nếu dashboard gây lỗi UI nhưng backend ổn: có thể chỉ rollback KhachLink hoặc hide section bằng deploy config; không xóa data.

### Data rollback
- Không xóa `PrivacyRequest`, `DataAccessAudit`, consent ledger khi rollback app — đây là compliance evidence.
- Nếu migration chưa có production data ngoài test và owner yêu cầu, có thể migration Down xóa 3 bảng; không auto trong pipeline.
- Nếu erasure chạy sai:
  - grants/consents đã revoke không “unrevoke” tự động; customer phải grant lại explicit để có evidence mới.
  - pseudonymized identifiers không restore từ backup trừ khi owner/legal phê duyệt quy trình disaster recovery riêng.

### Worker rollback
- Tắt `PrivacyRetentionWorker_Enabled` hoặc đặt dry-run true.
- Nếu purge nhầm do config retention sai, không restore từ app; phục hồi backup là quy trình ops/legal riêng.

---

## 14. ACCEPTANCE CRITERIA / DEPENDENCIES / OPEN QUESTIONS

### Acceptance
- T1–T45 green, build các project bị đụng pass.
- AC-09: customer xem/ẩn/xuất/thu hồi/yêu cầu xóa + xem access history; SLA 72h visible/enforced.
- Export machine-readable và no-store.
- Erasure/restriction không xóa dữ liệu legal hold và có classification rõ ràng.
- Privacy dashboard dùng UI Platform + E2E spec tồn tại theo Gate 4.
- Mass-market/non-Priority profile không regression.

### Dependencies
- **PR1A bắt buộc** cho consent/sharing data và endpoints.
- **PR1B soft-integration** để access audit đầy đủ cho shared-profile enforcement; nếu merge sau, PR1C vẫn phải cung cấp recorder và có integration test khi Gate P1.
- **PR1D soft-dependency** cho `Customer.MinorRestricted`/priority flags; PR1C không duplicate migration. Gate P1 phải test minor behavior sau khi PR1D merge.

### Open questions cần owner xác nhận
1. Retention periods chính xác theo luật/contract: card đề xuất `DataAccessAudit` 730 ngày; cần legal xác nhận trước production purge non-dry-run.
2. Full physical erasure cross-tenant của Customer/profile replicas chưa thuộc Phase 1 vì replication/legal hold phức tạp; owner cần xác nhận chiến lược “restriction + pseudonymization khi không legal hold” là đủ cho PDPD launch hay cần task riêng.
3. Internal privacy processing endpoint hiện chỉ `[InternalApiKey]`; nếu ops yêu cầu SystemAdmin user-level audit thật, cần bổ sung identity mapping trong task tiếp theo.
4. SRS không nêu list endpoint `GET /privacy/requests` nhưng dashboard cần list; card thêm endpoint này như additive API và cần sync SRS nếu owner yêu cầu strict contract.
5. Premium visual token set chính thức thuộc PR2C; PR1C chỉ đạt “premium clarity” bằng UI Platform hiện có. Nếu owner muốn gold/serif ngay Phase 1, phải pull token work sang trước và cập nhật scope.
