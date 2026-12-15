# TASK CARD PR1B — VANAN PRIORITY: CONSENT ENFORCEMENT GATEWAY

> Status: ✅ IMPLEMENTED + **RV PRODUCTION PASS 5/5 layers 15/12/2026** — T1–T32 green: 36/36 Core mới + 14/14 Integration mới; PR1A regression pass; guard-check ALL PASSED · deploy `c5987233` CD Multi-VPS SUCCESS
> **RV evidence (15/12/2026, prod, on-VPS curl -k):** L1 no-key 401 · missing accessorTenantId 400 · L2 positive 200 `basicProfile{fullName,tier,identityLevel}` + `allowedCategories:[BasicProfile]` + `redactedCategories:[ContactInfo]` + `Cache-Control:no-store` · customer-not-in-PG → generic 404 `not_shared` (fail-closed đúng) · L3 **invalidation subscriber live**: log `Priority consent invalidation applied` cho cả 4 subjects `vanan.cloud.consent.{granted,revoked}` + `vanan.cloud.sharing.grant.{created,revoked}` trong cùng giây với publish · **TTL fallback verified**: SQL revoke grant → cached 200 ≤30s → sau 35s 404 · L4 tenant B no-grant 404 generic, reason `NoSharingGrant` chỉ trong server log (không PII) · L5 structured log fields đúng spec. **Note:** guest stub từ ShopERP SQLite không tồn tại trong PG → not_shared — đúng semantics (canonical customer = PG); RV positive dùng customer PG thật + SQL seed.
> SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.1/§5.3/§6/AC-02/AC-03/AC-04/AC-09 · Plan `docs/AI/plans/vanan-priority-master-plan.md` Phase 1/PR1B · Depends: **PR1A**
> Phạm vi: enforcement layer ở Gateway cho dữ liệu customer cross-tenant: check consent + sharing grant, fail-closed, cache TTL ngắn, invalidation on revoke, field-level filtering/redaction, tenant isolation tests. KHÔNG làm UI, KHÔNG privacy rights workflow, KHÔNG Customer opt-in flags.
>
> **TDD bắt buộc:** viết test T1–T32 (§7) TRƯỚC, xem fail, mới implement. Không implement cache/endpoint/subscriber chưa có test. Test DB dùng SQLite thật `DataSource=test_{guid};Mode=Memory;Cache=Shared` theo `6_Tests/VanAn.Core.Tests/TestInfrastructure/VanAnDbContextTestFactory.cs:35` — CẤM EF InMemory.
>
> **Quyết định đã chốt (không tranh luận lại):**
> - **Fail-closed:** không consent, không sharing grant, grant hết hạn, tenant không hợp lệ, cache/DB error đều không trả dữ liệu. Lỗi hạ tầng ⇒ `503 CONSENT_CHECK_UNAVAILABLE`; thiếu quyền ⇒ response generic không lộ customer tồn tại hay không.
> - **Không sửa behavior endpoint legacy trong PR1B.** Các endpoint hiện có (`/api/customer-context/*`, `/api/customers/*`, forward ShopERP) không bị chặn hay đổi response. Enforcement surface mới là internal Priority API dùng cho PR2B sau này. Anti-regression test phải chứng minh legacy flow y nguyên.
> - **Self-access không cần sharing grant.** Customer đọc dữ liệu của chính mình qua endpoint customer-facing vẫn theo auth hiện có. Enforcement này chỉ áp cho staff/system/accessor tenant đọc customer cross-tenant cho mục đích Priority.
> - **Field minimization:** chỉ trả category được cả consent purpose lẫn sharing grant cho phép. Không trả field rồi che bằng chuỗi mask nếu không cần; chốt **omit field + metadata `redactedCategories`**.
> - **Cache chỉ là optimization, không phải source of truth.** TTL ngắn + invalidation on revoke. Cache miss/error phải query DB; DB error phải deny.
> - **Revocation effective sau khi invalidation event được xử lý.** NATS invalidation là đường immediate; TTL là fallback an toàn. Không claim stronger-than-eventual nếu NATS down.
> - **Không tạo service/csproj mới.** Enforcement service đặt trong Gateway hoặc CoreHub theo boundaries hiện có; card này chốt Gateway vì đây là API-edge policy + cache, còn core consent state nằm PR1A/CoreHub.

---

## 1. MỤC TIÊU / NON-GOALS

### 1.1. Mục tiêu
1. `IPriorityConsentEnforcementService` tại Gateway:
   - check access theo `(customerId, accessorTenantId, purpose, dataCategory)`;
   - kết hợp `IConsentService.CheckAsync` và `ISharingGrantService.HasValidGrantAsync` từ PR1A;
   - build/filter shared customer profile theo category.
2. Cache decision TTL ngắn bằng `IMemoryCache` để đạt mục tiêu p95 API <150ms cho cached path.
3. NATS invalidation subscriber consume `ConsentGranted/ConsentRevoked/SharingGrantCreated/SharingGrantRevoked` từ PR1A.
4. Internal enforcement surface:
   `GET /api/internal/priority/shared-profile?customerId=...&accessorTenantId=...&categories=...`
   để test AC-02/03/04 ở API layer trước khi PR2B Staff Inbox tồn tại.
5. Structured logging/audit hooks không chứa PII; PR1C sẽ persist `DataAccessAudit`.
6. Tenant isolation test cross-tenant rõ ràng.

### 1.2. Non-goals
- Không implement Staff Priority Inbox (PR2B).
- Không ghi `DataAccessAudit` persistent (PR1C); chỉ để interface hook/log.
- Không sửa KhachLink UI hay ShopERP UI.
- Không bật/tắt `Priority_Enabled`; flag do PR1D sở hữu. Endpoint internal mới không phụ thuộc flag vì chưa có caller production.
- Không enforce vào legacy customer endpoints trong PR này.

---

## 2. CODE REUSE / EVIDENCE — KHÔNG VIẾT LẠI

| Nhu cầu | Precedent/file hiện có | Cách reuse |
|---|---|---|
| Consent state | PR1A `IConsentService`, `ISharingGrantService` | inject, không query trực tiếp ledger nếu service đã expose semantics |
| Cache | `IMemoryCache` đã đăng ký trong Gateway; `TokenVersionService` dùng TTL ~60s | dùng cùng abstraction; TTL priority ngắn hơn |
| NATS event names | `NatsSyncWorker.BuildSubject` — `vanan.{prefix}.{camel.split}.{routingKey?}` | subscribe đúng `vanan.cloud.consent.>` / `vanan.cloud.sharing.grant.>` |
| NATS ACK/dedup pattern | `DataSyncSubscriber` subscribe `vanan.shoperp.>`, processed events + manual ACK | copy lifecycle/ack/error handling, nhưng invalidation idempotent nên không cần bảng dedup mới |
| Internal API auth | `NetworkDashboardController.cs` dùng `[InternalApiKey]` cho service-to-service | dùng `[InternalApiKey]`; không expose public anonymous |
| Forward/auth customer pattern | `IdentityDocumentsController`, `MembershipApplicationsController` | không đổi; PR1B internal endpoint không dùng customer token |
| Canonical customer data | `Customer` trong `1_Shared/Domain.cs:892` + encrypted fields | đọc qua EF entity; không decrypt/log thủ công |
| Test SQLite thật | `VanAnDbContextTestFactory.cs:35` | dùng cho service/enforcement tests |
| API integration tests | `VanAn.Integration.Tests` hiện có Gateway startup/controller tests | thêm Priority enforcement endpoint tests |

---

## 3. THIẾT KẾ ENFORCEMENT

### 3.1. Types công khai trong Gateway

```csharp
public enum PriorityAccessDenyReason
{
    None = 0,
    NoConsent = 1,
    ConsentRevoked = 2,
    PurposeInactive = 3,
    NoSharingGrant = 4,
    SharingGrantExpired = 5,
    SharingGrantRevoked = 6,
    TenantMismatch = 7,
    CustomerNotFound = 8,
    EnforcementUnavailable = 9
}

public sealed record PriorityAccessDecision(
    bool Allowed,
    PriorityAccessDenyReason Reason,
    Guid CustomerId,
    Guid AccessorTenantId,
    ConsentPurposeKind Purpose,
    SharingDataCategory Category,
    DateTime EvaluatedAtUtc,
    bool FromCache);
```

Interface:

```csharp
public interface IPriorityConsentEnforcementService
{
    Task<PriorityAccessDecision> CheckAccessAsync(
        Guid customerId,
        Guid accessorTenantId,
        ConsentPurposeKind purpose,
        SharingDataCategory category,
        CancellationToken ct);

    Task<SharedCustomerProfileResult> BuildSharedProfileAsync(
        Guid customerId,
        Guid accessorTenantId,
        IReadOnlyCollection<SharingDataCategory> requestedCategories,
        ConsentPurposeKind? visitHistoryPurpose,
        CancellationToken ct);

    void InvalidateCustomer(Guid customerId);
}
```

`SharedCustomerProfileResult`:
- `Found`/`Allowed` booleans hoặc `Status` enum rõ ràng.
- `SharedCustomerProfileDto? Profile` chỉ chứa sections được allow.
- `IReadOnlyList<SharingDataCategory> RedactedCategories`.
- `IReadOnlyList<PriorityAccessDecision> Decisions` cho test/debug nội bộ; không trả hết ra public response nếu có thể lộ policy chi tiết.

### 3.2. Mapping category → purpose + field group

| Requested category | Required consent purpose | Fields phase 1 được phép trả từ canonical Customer |
|---|---|---|
| `BasicProfile` | `ProfileSharing` | `customerId`, `fullName`, `customerTier`, `identityLevel` nếu có sẵn; `preferredName`/`salutation` chỉ khi `Customer.CanDisplayPreferredName == true` |
| `ContactInfo` | `ProfileSharing` | `phoneNumber`, `email` |
| `LoyaltySummary` | `ProfileSharing` | `loyaltyPoints`, `customerTier` |
| `Preferences` | `PreferenceSharing` | Phase 1 chưa có canonical cross-tenant payload ⇒ không trả, chỉ decision support |
| `Credentials` | `CredentialSharing` | Phase 5 mới có payload ⇒ không trả |
| `VisitHistory` | caller phải truyền purpose explicit (`Presence` cho presence-derived use case) | Phase 2 mới có payload ⇒ không trả |

Rules:
- Endpoint không được tự suy diễn purpose khác ngoài mapping trên.
- Nếu category chưa có payload phase 1, service vẫn trả decision đúng nhưng profile không chứa section đó.
- Nếu `Customer.MinorRestricted` (PR1C/PR1D) true thì cross-tenant sharing luôn deny. PR1B phải để hook `IMinorRestrictionPolicy` hoặc check property nếu đã tồn tại sau merge; không implement behavior minor trong PR1B nếu property chưa có — test integration sau khi PR1C/D merge.

### 3.3. Decision algorithm

Cho mỗi `(customer, tenant, purpose, category)`:
1. Validate tenant/customer ids non-empty.
2. Check cache theo key chuẩn ở §4.1.
3. Query consent decision từ `IConsentService.CheckAsync`.
4. Nếu consent deny ⇒ deny, không query grant.
5. Query `ISharingGrantService.HasValidGrantAsync(customerId, accessorTenantId, category)`.
6. Nếu grant invalid ⇒ deny.
7. Nếu cả hai pass ⇒ allow.
8. Catch DB/infrastructure exception tại boundary service:
   - log warning/error không PII;
   - trả deny reason `EnforcementUnavailable`;
   - endpoint map thành 503.

### 3.4. Shared profile builder

`BuildSharedProfileAsync` xử từng category độc lập:
- allow `BasicProfile` → include `basicProfile` object.
- deny `ContactInfo` → omit `contactInfo`, add `ContactInfo` vào `redactedCategories`.
- không bao giờ trả phone/email nếu thiếu consent/grant.
- nếu tất cả requested categories đều deny ⇒ result `NotShared`; endpoint trả generic 404.
- nếu customer không tồn tại ⇒ cùng generic 404 như không shared; log internally khác reason nhưng không trả ra ngoài.

DTO response phase 1 đề xuất:
```json
{
  "customerId": "guid",
  "basicProfile": { "fullName": "...", "preferredName": "...", "salutation": "Anh", "customerTier": "Gold" },
  "contactInfo": { "phoneNumber": "...", "email": "..." },
  "loyaltySummary": { "points": 120, "tier": "Gold" },
  "allowedCategories": ["BasicProfile", "Preferences", "LoyaltySummary"],
  "redactedCategories": ["ContactInfo"]
}
```
Các object không được serialize `null` noise nếu project config cho phép; nếu không, test vẫn assert phone/email không xuất hiện trong raw JSON.

`allowedCategories` là metadata internal bắt buộc cho caller PR2B: nó liệt kê đúng các category vừa pass consent+grant, kể cả category chưa có canonical payload như `Preferences`/`VisitHistory`. Caller không được suy diễn ngược từ việc section payload có mặt hay không. `redactedCategories` vẫn là danh sách requested bị deny. Nếu tất cả requested categories deny vẫn trả 404 generic như đã chốt.

---

## 4. CACHE + INVALIDATION

### 4.1. Cache key và TTL

Key canonical lowercase:
`priority:access:{customerId:N}:{tenantId:N}:{purpose}:{category}`

Wrapper implementation `PriorityAccessDecisionCache`:
- `IMemoryCache` underlying.
- Positive TTL **30 giây**.
- Negative TTL **10 giây** (tránh hammer DB khi không có consent).
- `EnforcementUnavailable` **không cache**.
- Track keys theo customer bằng `ConcurrentDictionary<Guid, ConcurrentDictionary<string,byte>>` vì `MemoryCache` không enumerate.
- `InvalidateCustomer(customerId)` remove mọi key đã track và remove index.
- Cache hit không được mutate decision object nếu mutable; dùng record immutable.

### 4.2. NATS invalidation subscriber

File đề xuất:
- `2_Gateway/Services/Priority/PriorityAccessDecisionCache.cs`
- `2_Gateway/Services/Priority/PriorityConsentEnforcementService.cs`
- `2_Gateway/Workers/PriorityConsentInvalidationSubscriber.cs`

Subscribe:
- `vanan.cloud.consent.>` — nhận granted/revoked.
- `vanan.cloud.sharing.grant.>` — nhận created/revoked.

Processing:
1. Parse envelope/payload tối thiểu `customerId`.
2. Nếu payload invalid → log warning rồi **ACK/drop** để tránh poison loop; invalid payload là permanent error, không retry vô hạn. Không thêm dead-letter table mới trong card này.
3. Nếu valid → `InvalidateCustomer(customerId)` rồi manual ACK.
4. Exception transient → NAK/no ACK theo pattern subscriber hiện có để redelivery.
5. Invalidate là idempotent ⇒ duplicate delivery an toàn, không cần `ProcessedSyncEvents` mới.

### 4.3. Correctness window

- Khi revoke commit DB nhưng event chưa xử lý: cache có thể allow tối đa TTL còn lại. Đây là trade-off đã chốt; TTL fallback ngắn.
- Khi invalidate event đến trước cache entry được tạo (race): key tracking có thể miss. Để tránh race, cache wrapper phải track key **trước khi** set hoặc subscriber invalidate theo version stamp. Nếu implement version stamp, document rõ. Test T16 phải cover race đơn giản bằng controlled ordering.
- Nếu NATS down: TTL vẫn đảm bảo revoke effective sau ≤30s, không vô hạn.

---

## 5. INTERNAL API SURFACE

### 5.1. Endpoint

`PriorityInternalController` hoặc `PrioritySharedProfileController`:

```csharp
[ApiController]
[Route("api/internal/priority")]
[AllowAnonymous]
[InternalApiKey]
```

`GET /api/internal/priority/shared-profile`

Query:
- `customerId` required Guid
- `accessorTenantId` required Guid
- `categories` optional repeated/comma-separated; default `BasicProfile`
- `visitHistoryPurpose` required khi `categories` chứa `VisitHistory`; MVP chỉ accept `Presence` hoặc `ProfileSharing`. Không có default ngầm vì mapping category này phụ thuộc use case. PR2B staff presence inbox phải truyền explicit `visitHistoryPurpose=Presence`.

Behavior:
- missing/invalid query → `400`.
- service unavailable → `503 { error = "consent_check_unavailable" }` không data.
- no access/not found/all redacted → `404 { error = "not_shared" }` generic.
- partial access → `200` profile chỉ chứa allowed sections + `redactedCategories`.
- response phải có cache header `Cache-Control: no-store` vì là personal data.

### 5.2. Caller contract tương lai

- PR2B ShopERP Staff Inbox phải gọi endpoint này server-side, không gọi trực tiếp PG hay bypass service.
- ShopERP phải truyền tenant hiện tại của staff session làm `accessorTenantId`; không cho client browser truyền arbitrary tenant.
- PR2B request đủ categories cần hiển thị và dùng `allowedCategories` làm access decision duy nhất cho cả payload canonical lẫn dữ liệu local tenant (vd preferences/visit history). Nếu request `VisitHistory`, phải truyền explicit `visitHistoryPurpose=Presence`.
- PR2A check-in/presence nếu cần ghi priority-visible presence phải gọi `IPriorityConsentEnforcementService` hoặc endpoint tương đương; không tự query `CustomerConsent`.
- PR1B không implement các caller đó.

---

## 6. LOGGING / OBSERVABILITY

Log structured fields:
- `customerId`, `accessorTenantId`, `purpose`, `category`, `allowed`, `reason`, `fromCache`, `durationMs`.

Không log:
- fullName/phone/email/birthday/credential/preference values.
- raw customer token/internal API key.

Metrics nếu infrastructure có sẵn thì thêm counters; nếu không, không bắt buộc:
- `priority_enforcement_total{result}`
- `priority_enforcement_cache_hit_total`
- `priority_enforcement_duration_ms`

---

## 7. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects:
- Service/cache: `6_Tests/VanAn.Core.Tests/Priority/PriorityConsentEnforcementServiceTests.cs` nếu service đặt CoreHub; nếu đặt Gateway và Core.Tests không reference Gateway thì đặt `6_Tests/VanAn.Integration.Tests/PriorityEnforcementServiceTests.cs`.
- Endpoint/API: `6_Tests/VanAn.Integration.Tests/PrioritySharedProfileEndpointTests.cs`.
- Subscriber: `6_Tests/VanAn.Integration.Tests/PriorityConsentInvalidationSubscriberTests.cs` hoặc Core.Tests nếu không cần host.

### 7.1. Decision tests

| # | Test |
|---|---|
| T1 | Không consent ⇒ deny `NoConsent`, không query sharing grant |
| T2 | Consent granted global + sharing grant active cùng tenant ⇒ allow |
| T3 | Consent granted nhưng không sharing grant ⇒ deny `NoSharingGrant` |
| T4 | Sharing grant active nhưng consent revoked mới nhất ⇒ deny `ConsentRevoked/NoConsent` theo mapping PR1A |
| T5 | Sharing grant expired ⇒ deny `SharingGrantExpired` |
| T6 | Sharing grant revoked ⇒ deny `SharingGrantRevoked` |
| T7 | Tenant A grant không áp dụng tenant B: accessorTenant B deny |
| T8 | Purpose inactive từ catalog ⇒ deny `PurposeInactive` |
| T9 | Customer không tồn tại khi build profile ⇒ result not-found/not-shared generic |
| T10 | DB exception từ consent service ⇒ deny `EnforcementUnavailable`, không nuốt thành allow |

### 7.2. Field filtering/redaction tests

| # | Test |
|---|---|
| T11 | Chỉ BasicProfile được grant ⇒ response có fullName/tier nhưng raw JSON không chứa phone/email; preferredName/salutation chỉ xuất hiện khi `CanDisplayPreferredName=true` |
| T12 | ContactInfo được grant thêm ⇒ response có phone/email plaintext đúng sau encryption roundtrip |
| T13 | LoyaltySummary được grant ⇒ response có points/tier; không leak contact fields |
| T14 | Request nhiều categories, một category deny ⇒ category đó nằm trong `redactedCategories`; category pass nằm trong `allowedCategories` kể cả khi chưa có payload canonical |
| T15 | Tất cả categories deny ⇒ endpoint 404 generic, response không chứa customerId thật |
| T16 | `Cache-Control: no-store` có trên response 200/404/503 |

### 7.3. Cache + invalidation tests

| # | Test |
|---|---|
| T17 | Lần đầu cache miss, lần hai cache hit; underlying consent service chỉ gọi 1 lần |
| T18 | Positive entry hết TTL 30s ⇒ query lại DB/service |
| T19 | Negative entry hết TTL 10s ⇒ query lại |
| T20 | `InvalidateCustomer` xóa mọi key của customer đó nhưng không xóa key customer khác |
| T21 | Revoke consent → publish/feed event `ConsentRevoked` vào subscriber → check tiếp theo deny và không dùng cache cũ |
| T22 | Revoke sharing grant → subscriber invalidate → check tiếp theo deny |
| T23 | Duplicate invalidation event xử lý idempotent, không throw |
| T24 | Payload thiếu/invalid customerId không crash subscriber; ACK/drop theo behavior đã chốt và log warning |

### 7.4. API/security/performance/regression tests

| # | Test |
|---|---|
| T25 | Thiếu/sai internal API key ⇒ 401/403; không trả profile |
| T26 | `accessorTenantId` missing/malformed ⇒ 400; không query DB |
| T27 | API layer tenant isolation: seed customer consent/share tenant A, call accessor tenant B ⇒ 404/not_shared |
| T28 | Cached check p95 nhẹ: 100 lần check sau warm cache, p95 local <150ms (nếu CI flake thì chuyển thành benchmark report nhưng vẫn phải đo RV) |
| T29 | Regression legacy: `GET /api/customer-context/me` và `/api/customers/me` response/status không đổi khi không có priority data |
| T30 | Regression legacy: `POST /api/customer-context/me/check-in` không bị chặn bởi enforcement layer trong PR1B |
| T31 | `allowedCategories` exact-set: request `BasicProfile,Preferences,VisitHistory,LoyaltySummary`, grant đúng một số category ⇒ metadata khớp, không suy diễn từ section payload |
| T32 | Request có `VisitHistory` nhưng thiếu/sai `visitHistoryPurpose` ⇒ 400; truyền explicit `Presence` ⇒ check đúng purpose `Presence` và không fallback ngầm |

**TDD order:** T1–T10 trước enforcement service; T11–T16 + T31–T32 trước profile builder/controller; T17–T24 trước cache/subscriber; T25–T30 là API/regression guards. Không implement caller PR2B trong card này.

---

## 8. SECURITY / MULTI-TENANCY REQUIREMENTS

- Mọi query tới platform-level consent/grant phải đi qua service PR1A đã có `.IgnoreQueryFilters()` justification; enforcement không thêm query ad-hoc thiếu filter.
- Endpoint internal không public anonymous. `[InternalApiKey]` bắt buộc.
- Không để browser KhachLink gọi endpoint internal này. Nếu cần public future, phải có task/SEC review riêng.
- Deny response phải generic để không oracle customer existence/consent state.
- Không trả full `Decisions` ra ngoài nếu chứa lý do chi tiết; lý do chi tiết chỉ log server-side cho ops.
- Raw response test phải assert không chứa encrypted ciphertext lẫn plaintext PII bị deny.

---

## 9. DEPLOYMENT NOTES

1. Deploy sau PR1A migration/app đã ổn định.
2. Subscriber mới có thể start trước khi có events — an toàn.
3. Nếu chưa có caller internal endpoint, exposure risk thấp nhưng vẫn phải `[InternalApiKey]`.
4. Khi PR2B lên, Staff Inbox phải dùng endpoint/service này; không được bypass.
5. Không cần feature flag vì không đổi legacy behavior; nếu owner muốn kill-switch endpoint internal, dùng config/reverse proxy hoặc thêm flag sau PR1D, không thuộc card này.

---

## 10. RUNTIME VERIFICATION (RV) — 5 LAYERS, POSITIVE-DATA ASSERT

**Điều kiện:** PR1A đã RV pass; có test customer thật + consent + sharing grant active cho tenant A; có tenant B không có grant.

### Layer 1 — API health/auth
- `GET /health` 200.
- Call endpoint không internal key ⇒ 401/403.
- Call đúng key nhưng thiếu `accessorTenantId` ⇒ 400.

### Layer 2 — positive data + redaction
- Call tenant A categories `BasicProfile,ContactInfo` khi cả hai được grant ⇒ 200, response có fullName và phone/email thật của test customer.
- Thu hồi grant ContactInfo trong DB/API PR1A, đợi invalidation/ TTL → call lại ⇒ 200 nhưng raw response không chứa phone/email và `redactedCategories` có ContactInfo.

### Layer 3 — revocation immediate
- Warm cache bằng một call allow.
- Revoke consent qua API PR1A.
- Xác nhận subscriber xử lý event rồi call lại ngay ⇒ 404 `not_shared`.
- Positive assert: trước revoke response từng có data; không chấp nhận test chỉ thấy deny từ đầu.

### Layer 4 — tenant isolation
- Call accessor tenant B trong khi grant chỉ cho tenant A ⇒ 404 generic.
- Log server có reason tenant/no grant nhưng response không lộ.

### Layer 5 — operational/manual
- Restart Gateway: cache mất nhưng endpoint vẫn 200 positive data sau query DB.
- Tắt NATS tạm thời, revoke → xác nhận TTL fallback ≤30s (test manual/ops; không yêu cầu chờ lâu trong RV chính, có thể giảm TTL bằng config test nếu có).
- Không echo internal key/token vào RV report.

---

## 11. ROLLBACK PLAN

### App rollback
1. Disable/remove `PriorityConsentInvalidationSubscriber` bằng deploy rollback.
2. Remove internal endpoint khi rollback app; bảng consent/sharing PR1A vẫn giữ nguyên.
3. Cache in-memory tự mất khi process restart; không có state rollback riêng.

### Event rollback
- Nếu subscriber gây crash loop: scale/deploy revision trước; events NATS/outbox không bị mất nếu chưa ACK. Invalidation là idempotent nên replay an toàn.
- Nếu payload invalid gây poison: fix parser hoặc dead-letter/ACK theo ops decision; không sửa ledger consent.

### Data rollback
- Không rollback/xóa consent ledger trong card này. Mọi vấn đề data do PR1A xử lý theo append-only reversal.
- Nếu endpoint rò dữ liệu: chặn route `/api/internal/priority/*` ngay tại Gateway/reverse proxy, revoke/rotate internal API key, rồi deploy fix.

---

## 12. ACCEPTANCE CRITERIA / DEPENDENCIES / OPEN QUESTIONS

### Acceptance
- T1–T32 green, build các project bị đụng pass.
- AC-02 tenant isolation pass ở API layer.
- AC-03 revocation sau invalidate deny ngay; TTL fallback bounded ≤30s.
- AC-04 field filtering không leak phone/email khi không được grant.
- p95 cached enforcement đo được <150ms trong RV.
- Legacy endpoints không đổi behavior (T29/T30).

### Dependencies
- **PR1A bắt buộc:** entities, services, events, API grant/revoke.
- Không phụ thuộc PR1C/PR1D, nhưng Gate P1→P2 cần kết hợp chúng để test flag/minor behavior end-to-end.

### Open questions cần owner xác nhận
1. Response cho deny nên là `404 not_shared` (privacy-preserving, card đang chốt) hay `403 consent_denied` (dễ debug nhưng lộ oracle)?
2. TTL positive 30s/negative 10s là đề xuất kỹ thuật; cần owner chấp nhận revocation window tối đa khi NATS down.
3. Endpoint internal shared-profile là test/enforcement surface tạm cho Phase 1. Nếu owner không muốn expose trước PR2B, có thể giữ nhưng chỉ enable trong test environment — cần quyết định trước implementation.
4. Minor restriction hook phụ thuộc `Customer.MinorRestricted` do PR1C/D sở hữu; cần merge-order rõ để tránh duplicate implementation.
