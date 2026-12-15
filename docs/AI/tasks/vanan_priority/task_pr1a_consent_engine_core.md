# TASK CARD PR1A — VANAN PRIORITY: CONSENT ENGINE CORE

> Status: ✅ IMPLEMENTED + **RV PRODUCTION PASS 5/5 layers 15/12/2026** — T1–T28 green: 28/28 Core + 10/10 Integration/Parity + 42/42 Architecture · guard-check ALL PASSED · migration `20261215085856_AddPriorityConsentEngine` additive-only · deploy `d05414e9` CD Multi-VPS SUCCESS
> **RV evidence (15/12/2026, prod api.timlathay.com via on-VPS curl -k):** L1 health 200 + 3 tables/11 indexes live + seed test purpose (3,v99) → POST /consents 201 `consentId 8eafd5fb`, `purposeVersion=99` server-authoritative · L2 GET /consents/me positive data Granted→Revoked; ledger PG đúng 2 rows append-only (grant không update, revoke trỏ `RevokedConsentId`) · idempotent re-POST trả cùng consentId, không append row thứ 2 · L3 outbox `ConsentGranted`+`ConsentRevoked`+`SharingGrantCreated`×2+`SharingGrantRevoked` processed=t, payload không PII · L4 no-token 401 · customer B revoke A → 404 generic · customer B /me rỗng · unknown purpose 400 · tenant không tồn tại trong sharing grant 404 · sharing DELETE idempotent 204 → status Revoked không hard-delete · L5 curl evidence đầy đủ. **Cleanup:** test purpose `ffffffff-…-ff01` đã deactivate (IsActive=false) tránh xung đột seed PR1D; test customer guest stubs giữ lại.
> SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.1/§5.1/§5.2/§6/AC-02/AC-03 · Plan `docs/AI/plans/vanan-priority-master-plan.md` Phase 1/D-PRIV1/D-ARCH1/D-ID1
> Phạm vi: PG-only consent engine trong CoreHub + Gateway API `/api/v1/priority/consents/*` và `/api/v1/priority/sharing/*`; KHÔNG UI, KHÔNG enforcement middleware, KHÔNG dashboard/privacy rights, KHÔNG Customer opt-in flags.
>
> **TDD bắt buộc:** viết test T1–T28 (§8) TRƯỚC, xem fail, mới implement. Không implement entity/service/endpoint chưa có test. Test DB dùng SQLite thật `DataSource=test_{guid};Mode=Memory;Cache=Shared` theo `6_Tests/VanAn.Core.Tests/TestInfrastructure/VanAnDbContextTestFactory.cs:35` — CẤM EF InMemory.
>
> **Quyết định đã chốt (không tranh luận lại):**
> - **D-ID1:** dùng canonical `Customer` hiện có (`1_Shared/Domain.cs:892`); KHÔNG tạo GlobalCustomer hay bảng Customer mới.
> - **D-PRIV1:** consent engine là domain mới duy nhất được thêm trong Phase 1; ledger consent là **append-only**. Sửa sai bằng reversal/revoke event, không update/delete row lịch sử.
> - **D-ARCH1:** KHÔNG tạo `.csproj`/service mới. Entity trong `1_Shared`, EF config trong `3_CoreHub/Infrastructure/Configurations`, service trong `3_CoreHub/Services`, API trong `2_Gateway/Controllers`.
> - **Cross-tenant/platform-level:** các bảng consent/sharing là PG-only, không sync SQLite. Base `TenantId` dùng sentinel `PlatformIds.PlatformTenant` (`00000000-0000-0000-0000-00000000c1e1`) theo precedent `CustomerIdentityDocument`; tenant thật được lưu ở business column riêng (`ScopeTenantId`/`GrantTenantId`). Mọi query cross-tenant phải `.IgnoreQueryFilters()` có comment justification và filter khóa tenant/customer tường minh.
> - **Single-identity hard stop:** mỗi entity có VO business key (`ConsentPurposeId`, `CustomerConsentId`, `SharingGrantId`) nhưng EF ignore VO; constructor/factory sync `Id = BusinessKey.Value`.
> - **CustomerId chỉ là logical FK** (`Guid`, không navigation/FK database). Precedent `CustomerIdentityDocument` — tránh lặp lại sự cố FK cross-tenant và đúng note production.
> - **Encryption:** `EvidenceReference` (có thể chứa IP/device/chữ ký màn hình) phải encrypted at rest bằng `EncryptedStringConverter` theo precedent `CustomerConfiguration.cs` (`DataProtectionProviderAccessor.CreateProtector("Customer.PhoneNumber")`).
> - **Fail-closed:** không có purpose active, không có grant hợp lệ, tenant/customer không resolve, DB exception ở read-path enforcement đều deny. PR1A implement semantics này trong service; PR1B mới gắn enforcement.

---

## 1. MỤC TIÊU / NON-GOALS

### 1.1. Mục tiêu
1. Domain entities PG-only:
   - `ConsentPurpose` — catalog purpose có version.
   - `CustomerConsent` — append-only ledger grant/revoke.
   - `SharingGrant` — quyền share theo `CustomerId × GrantTenantId × DataCategory × ExpiresAt`.
2. EF configurations + migration PostgreSQL additive-only.
3. `IConsentService` + `ConsentService` trong CoreHub: grant/revoke/check/list; scope resolution deterministic; idempotent.
4. `ISharingGrantService` + implementation: create/list/revoke sharing grant; revoke là lifecycle state, không hard-delete row.
5. Gateway controller `/api/v1/priority` implement đúng contract SRS §5.1/§5.2.
6. Outbox events `ConsentGranted`, `ConsentRevoked`, `SharingGrantCreated`, `SharingGrantRevoked` trong cùng transaction với write.
7. Test tenant isolation + schema/model guards theo Gate 5.

### 1.2. Non-goals
- Không tạo UI KhachLink/ShopERP.
- Không bật/tắt `PriorityEnabled/PriorityMode/MinorRestricted` trên `Customer` (PR1D).
- Không làm cache, middleware filter field, enforcement probe endpoint (PR1B).
- Không xử lý export/erasure/privacy request (PR1C).
- Không sync consent về SQLite; SQLite chỉ Ignore entity để cùng `IVanAnDbContext` contract.

---

## 2. CODE REUSE / EVIDENCE — KHÔNG VIẾT LẠI

| Nhu cầu | Precedent/file hiện có | Cách reuse |
|---|---|---|
| Canonical Customer | `1_Shared/Domain.cs:877` `record CustomerId(Guid Value)`; `:892` `Customer` | chỉ tham chiếu logical `CustomerId Guid`; không thêm navigation/FK |
| Platform-level entity | `1_Shared/Domain/Aggregates/CustomerAggregate/CustomerIdentityDocument.cs` + config | copy pattern factory `Create`, plain Guid logical FK, `SetTenantId(new TenantId(PlatformIds.PlatformTenant))` |
| Sentinel platform tenant | `1_Shared/Domain/PlatformIds.cs` | dùng `PlatformIds.PlatformTenant`, không tự hardcode GUID rải rác |
| Encrypted string | `3_CoreHub/Infrastructure/Configurations/CustomerConfiguration.cs` | dùng `EncryptedStringConverter` + purpose mới `CustomerConsent.EvidenceReference` |
| PG context + multi-tenancy filter | `3_CoreHub/Infrastructure/VanAnDbContext.cs` | thêm DbSet/config; query platform entity bằng `.IgnoreQueryFilters()` + comment justification |
| SQLite ignore PG-only entities | `3_CoreHub/Infrastructure/ShopERPDbContext.cs` | thêm DbSet contract + `modelBuilder.Ignore<T>()` sau `ApplyConfigurationsFromAssembly` |
| Config auto-discovery | `ApplyConfigurationsFromAssembly` trong VanAnDbContext | chỉ thêm config class, không cấu hình inline trùng lặp |
| Outbox infra | `EventTypes` constants trong `1_Shared/Domain/OutboxMessage.cs`; runtime write path hiện có là `IOutboxRepository.EnqueueAsync(OutboxEvent)` (`3_CoreHub/Infrastructure/Messaging/IOutboxRepository.cs`) | thêm constants/event payload; write `OutboxEvent` cùng transaction — KHÔNG dùng legacy `OutboxMessage.Create` làm implementation mới |
| NATS subject naming | `NatsSyncWorker.BuildSubject` `vanan.{prefix}.{camel.split}` | event type `ConsentGranted` ⇒ `vanan.cloud.consent.granted` khi publish từ PG |
| API customer auth | `2_Gateway/Controllers/IdentityDocumentsController.cs`, `MembershipApplicationsController.cs` | copy pattern `X-Customer-Token` + `CustomerTokenValidationHelper.ValidateAsync` |
| Test factory SQLite thật | `6_Tests/VanAn.Core.Tests/TestInfrastructure/VanAnDbContextTestFactory.cs:35` | dùng factory hoặc pattern connection open giữ lifetime |

**Cảnh báo không nhầm:** `1_Shared/Domain/Aggregates/MembershipAggregate/ConsentRecord.cs` là evidence/giấy tờ consent của membership HTX, không phải Priority consent engine. Không reuse làm bảng Priority consent.

---

## 3. DOMAIN MODEL CHI TIẾT

**Chốt placement:** đặt entities trong `1_Shared/Domain/Aggregates/PriorityConsentAggregate/` theo precedent `CustomerIdentityDocument` để tránh merge conflict khi PR1A/PR1C chạy song song. Namespace/type vẫn thuộc `VanAn.Shared.Domain` trong assembly `1_Shared` — đây là single source of truth; không tạo assembly/domain mới và không duplicate class ở nơi khác. Enums/VOs của consent engine cũng nằm trong folder này.

### 3.1. Enums + value objects

```csharp
public record ConsentPurposeId(Guid Value);
public record CustomerConsentId(Guid Value);
public record SharingGrantId(Guid Value);

public enum ConsentPurposeKind
{
    IdentityProcessing = 1,
    Presence = 2,
    ProfileSharing = 3,
    PreferenceSharing = 4,
    CredentialSharing = 5,
    Personalization = 6,
    ProactiveCommunications = 7,
    Marketing = 8,
    Recording = 9
}

public enum ConsentLedgerEventType { Granted = 1, Revoked = 2 }
public enum ConsentSource { KhachLinkProfile = 1, PriorityOptIn = 2, StaffAssisted = 3, SystemMigration = 4, Api = 5 }
public enum SharingDataCategory { BasicProfile = 1, ContactInfo = 2, Preferences = 3, VisitHistory = 4, Credentials = 5, LoyaltySummary = 6 }
public enum SharingGrantStatus { Active = 1, Revoked = 2 }
```

Lý do enum explicit values: API parse ổn định, không phụ thuộc thứ tự khai báo. Không dùng string làm source of truth trong domain.

### 3.2. `ConsentPurpose` — versioned catalog

Properties tối thiểu:
- `ConsentPurposeId ConsentPurposeId` (ignored by EF)
- `ConsentPurposeKind Purpose`
- `int Version`
- `string TitleVi` max 200
- `string DescriptionVi` max 2000
- `string LegalBasis` max 300
- `bool IsSensitive`
- `bool IsRequiredForPriority`
- `bool IsActive`
- `DateTime EffectiveFrom` UTC
- `DateTime? EffectiveTo` UTC

Rules:
- Unique `(Purpose, Version)`.
- Không update nội dung legal text của version đã effective; version mới là row mới.
- Cho phép đóng version cũ bằng `EffectiveTo` hoặc `IsActive=false` (catalog lifecycle, không phải ledger).
- Factory static `Create(...)` sync identity.
- Method `bool IsEffectiveAt(DateTime utcNow)`.

**Ownership seed đã chốt:** PR1A chỉ tạo schema/catalog entity; migration seed đủ 9 purposes trong SRS §4.1 thuộc PR1D để tránh insert trùng. Trong unit/integration test của PR1A, test tự seed tối thiểu purpose cần dùng bằng helper test — không rely vào migration production seed. PR1D sẽ dùng stable IDs `00000000-0000-0000-0000-00000000c101` … `c109` theo enum 1–9.

### 3.3. `CustomerConsent` — append-only ledger

Properties tối thiểu:
- `CustomerConsentId CustomerConsentId` (ignored)
- `Guid CustomerId`
- `Guid PurposeId` — logical FK tới `ConsentPurpose.Id`
- `ConsentPurposeKind Purpose` — snapshot để query/audit không phụ thuộc catalog rename
- `int PurposeVersion` — snapshot version đã accept
- `Guid? ScopeTenantId` — `null` = consent global cross-tenant; có giá trị = scope tenant cụ thể
- `ConsentLedgerEventType EventType` (`Granted`/`Revoked`)
- `DateTime EventAt` UTC do server set, không trust client
- `ConsentSource Source`
- `string? EvidenceReference` encrypted, max plaintext 500
- `string? IdempotencyKey` max 100, nullable
- `Guid? CorrelationId` nullable
- `Guid? RevokedConsentId` nullable — bắt buộc có column; chỉ populate trên row revoke để trace ngược tới grant được thu hồi, không update row grant

Rules:
- Ledger append-only: entity không có method edit; revoke là row mới `EventType=Revoked` trỏ cùng scope/purpose. Không update/delete row grant lịch sử.
- Base `TenantId = PlatformIds.PlatformTenant`; không dùng Base TenantId làm scope.
- Index:
  - `(CustomerId, Purpose, ScopeTenantId, EventAt DESC)` — scope resolution.
  - `(CustomerId, Purpose, EventAt DESC)`.
  - unique filtered/DB-level phù hợp cho idempotency: `(CustomerId, Purpose, ScopeTenantId, IdempotencyKey)` khi `IdempotencyKey IS NOT NULL`.
- Không FK database tới `Customers` (logical reference only). FK tới `ConsentPurposes` được phép nhưng phải `Restrict` và test SQLite/PG compile.

### 3.4. `SharingGrant` — operational grant, không hard delete

Properties tối thiểu:
- `SharingGrantId SharingGrantId` (ignored)
- `Guid CustomerId`
- `Guid GrantTenantId` — tenant được cấp quyền xem category
- `SharingDataCategory DataCategory`
- `SharingGrantStatus Status`
- `DateTime GrantedAt` UTC server-side
- `DateTime? ExpiresAt` UTC
- `DateTime? RevokedAt` UTC
- `ConsentSource Source`
- `string? IdempotencyKey` max 100

Rules:
- Base `TenantId = PlatformIds.PlatformTenant`.
- `Revoke()` chỉ set `Status=Revoked` + `RevokedAt`; endpoint DELETE không xóa physical row.
- `IsCurrentlyValid(now)` = Active và (`ExpiresAt == null || ExpiresAt > now`).
- Unique `(CustomerId, GrantTenantId, DataCategory)` cho grant hiện hành. Nếu revoked muốn grant lại: implementation có thể tạo row mới và phải đảm bảo không có 2 active rows cùng tuple. Chọn một trong hai cách sau rồi test khóa:
  1. unique tuple + reactivate cùng row (ít bảng hơn); hoặc
  2. partial unique active index (PG) + nhiều row lịch sử.
  **Chốt cho card này:** chọn (1) để SQLite test và PG migration đơn giản; reactivate vẫn phải emit `SharingGrantCreated` mới.
- `ExpiresAt` không được ở quá khứ khi tạo; revoke idempotent.

---

## 4. EF CORE + MIGRATION

### 4.1. Files cần thêm/sửa
1. `1_Shared/Domain/Aggregates/PriorityConsentAggregate/*` — enums, VOs, entities.
2. `3_CoreHub/Infrastructure/Configurations/ConsentPurposeConfiguration.cs`
3. `3_CoreHub/Infrastructure/Configurations/CustomerConsentConfiguration.cs`
4. `3_CoreHub/Infrastructure/Configurations/SharingGrantConfiguration.cs`
5. `3_CoreHub/Infrastructure/IVanAnDbContext.cs` — DbSet contract.
6. `3_CoreHub/Infrastructure/VanAnDbContext.cs` — DbSets; không inline config trùng.
7. `3_CoreHub/Infrastructure/ShopERPDbContext.cs` — DbSets contract + Ignore entities (PG-only).
8. `3_CoreHub/Infrastructure/Migrations/<timestamp>_AddPriorityConsentEngine.cs` — PG migration additive-only.
9. `2_Gateway/Controllers/PriorityConsentsController.cs` và `/PrioritySharingController.cs` (hoặc một controller nếu route rõ ràng).
10. `3_CoreHub/Services/ConsentService.cs`, `SharingGrantService.cs` + interfaces.
11. `2_Gateway/Program.cs` hoặc DI extension hiện có — register services scoped.

### 4.2. EF config mandatory
- Mỗi config có `builder.Ignore(e => e.<BusinessKey>);` đúng single-identity.
- `builder.Property(e => e.TenantId)` kế thừa BaseEntity converter hiện có; không map thêm business key.
- `EvidenceReference` dùng `EncryptedStringConverter` + max length ciphertext phù hợp precedent. Không query equality trên trường này.
- DateTime lưu UTC. Test phải assert Kind/roundtrip theo pattern hiện có; không dùng local time.
- Không dùng JSON column PG-specific nếu làm SQLite test khó; các field là scalar.

### 4.3. Migration rules
- Additive-only: chỉ `CREATE TABLE` + indexes cho 3 bảng mới. Không alter/drop/rename bảng/column cũ.
- Không seed catalog trong migration PR1A; seed production thuộc PR1D để tránh duplicate ownership.
- Không tạo bảng trong SQLite migrations vì PG-only. SQLite chỉ Ignore entity.
- Phải chạy được `dotnet ef migrations script` hoặc tối thiểu migration build compile.

---

## 5. CONSENT SERVICE SEMANTICS

### 5.1. Interface đề xuất bắt buộc

```csharp
public interface IConsentService
{
    Task<ConsentDto> GrantAsync(GrantConsentCommand command, CancellationToken ct);
    Task<ConsentDto> RevokeAsync(RevokeConsentCommand command, CancellationToken ct);
    Task<IReadOnlyList<ConsentStatusDto>> ListCurrentAsync(Guid customerId, Guid? tenantScopeId, CancellationToken ct);
    Task<ConsentDecision> CheckAsync(Guid customerId, ConsentPurposeKind purpose, Guid? requestingTenantId, CancellationToken ct);
}
```

`ConsentDecision` tối thiểu: `Allowed`, `ReasonCode`, `ConsentId?`, `PurposeVersion?`, `EvaluatedAt`.

### 5.2. Scope resolution deterministic

Khi check cho `(customerId, purpose, requestingTenantId)`:
1. Lấy ledger rows `IgnoreQueryFilters` có `CustomerId` đúng, `Purpose` đúng, và (`ScopeTenantId == null` hoặc `== requestingTenantId`).
2. Sắp xếp `EventAt DESC`, tie-breaker `CreatedAt DESC`, sau đó `Id` DESC/deterministic.
3. Trạng thái hiện tại là `Granted` nếu row mới nhất là Granted; ngược lại denied.
4. Nếu không có row ⇒ deny `NO_CONSENT`.
5. Nếu purpose catalog không active/effective ⇒ deny `PURPOSE_INACTIVE` kể cả có row grant cũ.
6. Tenant-scoped grant không áp dụng cho tenant khác. Global grant áp dụng cho mọi tenant cho tới khi có revoke mới hơn áp dụng được.

Ví dụ bắt buộc test:
- grant global t1 → revoke global t2 ⇒ deny mọi tenant.
- revoke global t2 → grant tenant A t3 ⇒ allow tenant A nhưng deny tenant B.
- grant tenant A t1 → revoke tenant A t2 ⇒ deny tenant A; không ảnh hưởng tenant B.

### 5.3. Idempotency/race
- Grant lặp lại khi trạng thái hiện tại đã Granted với cùng `IdempotencyKey` ⇒ trả row/effect cũ, không append duplicate.
- Revoke khi đã revoked với cùng key ⇒ trả kết quả hiện tại, không duplicate.
- Revoke khi chưa từng có grant active cho purpose/scope ⇒ **no-op denied state**, không append row mới (tránh ledger noise); revoke theo `consentId` của một grant cụ thể vẫn append row revoke nếu grant đó đang effective.
- Không dùng retry vô hạn. DB unique violation ⇒ đọc lại row cùng key và trả idempotent result.
- `EventAt` do server set trong transaction, không nhận từ client.

### 5.4. Sharing check mapping dùng cho PR1B

`SharingGrantService.HasValidGrantAsync(customerId, tenantId, category)` chỉ kiểm grant. Quyết định cross-tenant cuối cùng ở PR1B phải AND với consent purpose mapping:

| DataCategory | Required purpose |
|---|---|
| BasicProfile, ContactInfo, LoyaltySummary | ProfileSharing |
| Preferences | PreferenceSharing |
| Credentials | CredentialSharing |
| VisitHistory | Presence hoặc ProfileSharing theo use case; PR1B phải truyền purpose explicit, không suy diễn ngầm |

PR1A expose cả hai service riêng; không giấu policy enforcement vào `SharingGrantService`.

---

## 6. GATEWAY API CONTRACT

Base route `[Route("api/v1/priority")]`, `[ApiController]`. Mọi endpoint customer-facing dùng pattern auth hiện có:
- header `X-Customer-Token`
- `CustomerTokenValidationHelper.ValidateAsync`
- không cho phép caller truyền customerId override; customerId lấy từ token.
- Không business logic trong controller: validate input shape → service → DTO.

### 6.1. Consents endpoints (SRS §5.1)

| Method/path | Request | Response/error |
|---|---|---|
| `GET /api/v1/priority/consents/me?tenantScopeId={guid?}` | token | `200 {items:[{purpose,version,status,scopeTenantId,grantedAt,revokedAt?}]}`
| `POST /api/v1/priority/consents` | `{purpose, tenantScopeId?, consentVersion?, source?, evidenceReference?, idempotencyKey?}` | `201/200 ConsentDto`; unknown purpose → `400`; inactive → `409`; unauthenticated → `401` |
| `POST /api/v1/priority/consents/{consentId}/revoke` | `{reason?, idempotencyKey?}` | append revoke row tương ứng purpose/scope của consentId; `404` nếu consent không thuộc customer token |

Notes:
- Nếu `consentVersion` client gửi khác version active hiện tại, service phải quyết định rõ: **chốt** dùng active version server-side và trả `PurposeVersion` thực tế; client không được chọn version cũ. Nếu muốn legal re-consent, PR sau xử lý.
- Revoke là row mới, không update row grant.

### 6.2. Sharing endpoints (SRS §5.2 — tối thiểu để PR1C dashboard dùng)

| Method/path | Request | Response/error |
|---|---|---|
| `GET /api/v1/priority/sharing/me` | token | grants của customer (active + expired/revoked, có status) — đúng SRS §5.2 |
| `POST /api/v1/priority/sharing/grants` | `{tenantId,dataCategory,expiresAt?,idempotencyKey?}` | create/reactivate grant; tenant không tồn tại → `400/404` theo service lookup |
| `DELETE /api/v1/priority/sharing/grants/{grantId}` | token | mark revoked; không hard delete; idempotent `204/200` |

Không cần endpoint staff cross-tenant trong PR1A. PR1B sẽ quyết định enforcement surface.

---

## 7. OUTBOX / NATS EVENTS

Thêm constants vào `1_Shared/Domain/OutboxMessage.cs` `EventTypes`:
- `ConsentGranted`
- `ConsentRevoked`
- `SharingGrantCreated`
- `SharingGrantRevoked`

Payload JSON snake/camel theo convention hiện có, không chứa PII:
```json
{
  "eventId": "guid",
  "customerId": "guid",
  "purpose": "ProfileSharing",
  "purposeVersion": 1,
  "scopeTenantId": "guid|null",
  "occurredAtUtc": "iso",
  "correlationId": "guid|null"
}
```

Sharing payload: `grantId`, `customerId`, `tenantId`, `dataCategory`, `expiresAtUtc`, `occurredAtUtc`.

Rules:
- Outbox write trong cùng transaction với entity write bằng `IOutboxRepository.EnqueueAsync(new OutboxEvent(...))` — runtime path hiện có. Precedent constructor hiện dùng `new TenantId(PlatformIds.PlatformTenant)` + `new ElectronicInvoiceId(Guid.Empty)` cho non-invoice/platform event; copy đúng pattern này, không tạo outbox abstraction mới.
- Routing key null/platform-level. Với `BuildSubject`, PG publish ra `vanan.cloud.consent.granted`, `vanan.cloud.consent.revoked`, `vanan.cloud.sharing.grant.created`, `vanan.cloud.sharing.grant.revoked` (đúng camel-split thực tế của worker; test T21 chốt string).
- Không publish trực tiếp NATS từ service; luôn qua outbox.
- Không dùng `OutboxMessage.Create` cho implementation mới; class đó là legacy/parallel type. Nếu implementation phát hiện worker thực tế đọc bảng/type nào khác, phải theo worker đó và cập nhật test — không enqueue vào bảng không ai consume.
- PR1B subscriber invalidation chỉ consume events này.

---

## 8. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects:
- Domain/service/model: `6_Tests/VanAn.Core.Tests/Priority/ConsentEngineTests.cs` + `SharingGrantServiceTests.cs`.
- Controller/auth/API: `6_Tests/VanAn.Integration.Tests/PriorityConsentEndpointTests.cs` — project này đã reference `2_Gateway/VanAn.Gateway.csproj`; dùng WebApplicationFactory/harness hiện có, không tách mock-only làm thay thế integration test.
- Schema/model guard: `6_Tests/VanAn.Integration.Tests/SharedSchemaParityTests.cs` hoặc file mới `PriorityPlatformEntityModelTests.cs`.

### 8.1. Domain/EF tests (Core.Tests — SQLite thật)

| # | Test |
|---|---|
| T1 | `ConsentPurpose.Create` sync `Id == ConsentPurposeId.Value`; VO ignored không có column riêng |
| T2 | `CustomerConsent` grant factory sync `Id == CustomerConsentId.Value` và Base TenantId = PlatformTenant |
| T3 | `SharingGrant` factory sync `Id == SharingGrantId.Value`; `IsCurrentlyValid` đúng khi active/chưa hết hạn |
| T4 | EF model cho 3 configs có `builder.Ignore` business keys — assert entity properties không có column `ConsentPurposeId/CustomerConsentId/SharingGrantId` |
| T5 | Save/load `EvidenceReference` round-trip bằng encrypted converter (không assert ciphertext vì key test khác nhau; assert plaintext đúng sau load) |
| T6 | `ConsentPurpose` unique `(Purpose,Version)` — insert duplicate fail |
| T7 | Ledger append-only: grant + revoke là 2 rows; không update row grant |
| T8 | `ExpiresAt` quá khứ khi tạo SharingGrant bị reject domain/service |
| T9 | Revoke SharingGrant 2 lần idempotent, chỉ một `RevokedAt` đầu tiên hoặc no-op rõ ràng |

### 8.2. Consent service semantics

| # | Test |
|---|---|
| T10 | Không có consent row ⇒ `CheckAsync` deny `NO_CONSENT` |
| T11 | Grant global ⇒ allow tenant A và tenant B |
| T12 | Grant tenant A ⇒ allow A, deny B |
| T13 | Grant global rồi revoke global mới hơn ⇒ deny cả A/B |
| T14 | Revoke global rồi grant tenant A mới hơn ⇒ allow A, deny B |
| T15 | Tie `EventAt` vẫn deterministic theo tie-breaker; không flaky ordering |
| T16 | Purpose inactive/effective-expired ⇒ deny `PURPOSE_INACTIVE` dù có grant cũ |
| T17 | Grant duplicate cùng idempotency key ⇒ không append row thứ hai |
| T18 | Revoke duplicate cùng idempotency key ⇒ không append row thứ hai; revoke khi chưa có grant active là no-op không tạo ledger noise |
| T19 | Race hai grant cùng key song song ⇒ một write thắng, write còn lại trả cùng kết quả; tổng rows đúng |
| T20 | Query luôn filter đúng CustomerId: seed customer khác có grant nhưng customer target vẫn deny |

### 8.3. Outbox/API/security tests

| # | Test |
|---|---|
| T21 | Mỗi grant/revoke tạo đúng một `OutboxEvent` `ConsentGranted/ConsentRevoked` cùng transaction; payload không chứa evidence/PII |
| T22 | Sharing create/revoke tạo đúng outbox event; event type camel-split đúng subject expected |
| T23 | `GET/POST /api/v1/priority/consents*` thiếu `X-Customer-Token` ⇒ 401; token customer A không đọc/revoke được consent customer B |
| T24 | Input purpose unknown/tenant malformed/expiresAt invalid ⇒ 400/409 rõ ràng, không 500 |

### 8.4. Regression/anti-regression bắt buộc

| # | Test |
|---|---|
| T25 | `ShopERPDbContext` model Ignore 3 entity mới: `FindEntityType(...) == null` và không tạo migration/table SQLite |
| T26 | `SharedSchemaParityTests` không đỏ: vì entity PG-only không nằm trong parity; nếu có thay đổi mapping shared thì phải fail sớm |
| T27 | Existing customer/profile endpoints không đổi behavior khi chưa có priority data — smoke query customer by phone/email vẫn hoạt động |
| T28 | Outbox existing event types/migration không bị đổi tên hay reorder làm break worker |

**TDD order:** T1–T9 trước entities/config; T10–T20 trước service; T21–T24 trước controller/outbox; T25–T28 chạy sau implementation như regression guard. Không xóa test fail nếu không hiểu root cause.

---

## 9. PERFORMANCE / SECURITY / MULTI-TENANCY REQUIREMENTS

- `CheckAsync` phải là read query indexed; mục tiêu nền cho PR1B p95 <150ms sau cache. PR1A log slow query nếu >100ms trong test perf nhẹ (không cần load test).
- Không log `EvidenceReference` plaintext, token, IP/device. Log chỉ ids/purpose/status.
- `.IgnoreQueryFilters()` chỉ trong repository/service method có comment:
  `// PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.`
- Không trả grants của tenant khác trong `GET` customer. Staff/SystemAdmin chưa có quyền xem trong PR1A.
- Rate limit write endpoints theo pattern Gateway hiện có nếu đã có middleware; nếu chưa, không tự invent — ghi TODO follow-up nhưng không block PR1A.

---

## 10. DEPLOYMENT NOTES

1. Deploy migration PG trước hoặc cùng app như pattern hiện tại; migration additive nên backward compatible.
2. App version cũ không đọc bảng mới ⇒ an toàn khi migration chạy trước.
3. NATS subjects mới chưa có subscriber cũng an toàn; events nằm outbox/worker retry.
4. Không bật logic Priority nào vì chưa có feature flag trong PR1A.

---

## 11. RUNTIME VERIFICATION (RV) — 5 LAYERS, POSITIVE-DATA ASSERT

**Điều kiện RV:** deploy lên môi trường có migration mới; tạo test customer thật qua flow/API hiện có; không dùng empty `200 []` làm PASS.

### Layer 1 — API migration/schema
- `GET /health` Gateway 200.
- Query PG: 3 bảng mới tồn tại với indexes; vì production seed thuộc PR1D, PR1A RV seed trực tiếp 1 test purpose active vào `ConsentPurposes` bằng SQL/test harness rồi xóa/giữ theo môi trường test.
- Tạo consent qua API bằng token test cho test purpose đó → response có `consentId` non-empty + `purposeVersion=1`.

### Layer 2 — behavioral API
- `GET /consents/me` trả item vừa tạo (positive data).
- Revoke consent → `GET` thể hiện status revoked.
- Ledger PG có đúng 2 rows (grant + revoke), row grant không bị update.

### Layer 3 — event/outbox
- Query outbox có `ConsentGranted` + `ConsentRevoked` với payload customerId đúng.
- Nếu worker chạy, log publish subject `vanan.cloud.consent.*` không lỗi NATS.

### Layer 4 — tenant isolation
- Tạo tenant scope A, query với scope B → không áp dụng consent A.
- Token customer B không đọc/revoke được consent customer A.

### Layer 5 — manual/browser smoke
Không có UI trong PR1A. Dùng Swagger/REST client hoặc curl có token; lưu evidence request/response IDs trong RV log. Không echo secret/token vào report.

---

## 12. ROLLBACK PLAN

### App rollback
1. Revert deploy app về version trước.
2. Bảng mới vẫn tồn tại nhưng không có code đọc/ghi ⇒ an toàn.
3. Events outbox chưa publish có thể còn; worker cũ không hiểu event type mới. Trước rollback phải drain/đánh dấu dead-letter hoặc đảm bảo worker ignore unknown event — verify trong RV trước rollback.

### DB rollback (chỉ khi bắt buộc)
- KHÔNG auto rollback migration trong deploy pipeline.
- Nếu chưa có dữ liệu production ngoài seed: có thể chạy migration Down xóa 3 bảng mới.
- Nếu đã có consent production: không xóa. Chỉ rollback app và giữ bảng evidence. Mọi quyết định purge phải có owner/legal approval.

### Feature rollback
- PR1A chưa expose behavior tới end-user; rollback bằng cách không deploy PR1B/PR1C/PR1D.
- Nếu API bị abuse, có thể chặn route `/api/v1/priority/*` ở Gateway config/reverse proxy mà không ảnh hưởng endpoint cũ.

---

## 13. ACCEPTANCE CRITERIA / DEPENDENCIES

### Acceptance
- T1–T28 green, build các project bị đụng pass.
- Migration additive-only; schema PG có đủ tables/indexes cho consent engine (seed purposes được kiểm ở PR1D).
- API contract hoạt động với customer token và không rò cross-customer/tenant.
- Ledger append-only và outbox events đúng.
- Không thay đổi behavior hiện có khi Priority chưa bật.

### Dependencies
- Không phụ thuộc PR1B/C/D.
- Phụ thuộc pattern auth customer token hiện có đã hoạt động.
- Phụ thuộc quyết định sentinel platform tenant trong master plan; nếu owner chọn nullable Base TenantId thay sentinel, phải update card trước khi implement.

### Open questions cần owner xác nhận nhưng không block format TDD
1. SRS nói `CustomerConsent.TenantId nullable`; implementation hiện tách Base `TenantId=PlatformTenant` + `ScopeTenantId nullable` để phù hợp multi-tenancy filter. Cần owner xác nhận đây là ánh xạ đúng của SRS.
2. `consentVersion` client có được phép chọn version cũ không? Card chốt không; cần legal/product xác nhận.
3. FK database từ tenant-scoped consent/sharing tới bảng `Tenants`: card chọn logical reference để tránh coupling/sync edge cases; nếu owner yêu cầu FK cứng trên PG canonical, phải quyết trước migration.
