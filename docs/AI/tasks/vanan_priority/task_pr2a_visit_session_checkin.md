# TASK CARD PR2A — PRIORITY VISIT SESSION + CHECK-IN/OUT + TIMEOUT

> Status: ✅ IMPLEMENTED + RV PROD PASS 16/12/2026 — commit 1d1d7150 · CD 358d38db · RV: check-in 201 (240m expiry), session+visit link+outbox verified SQLite, idempotent existing:true, checkout Completed+OpenSessionKey cleared, timeout worker Expired+PrioritySessionEnded processed ~65s, 401 no-token, flag-OFF tenant denied, sessions/active contract shape no-PII · SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §4.2/§4.3/§5.3/§6/§7.2/§7.4/AC-06 · Master plan `docs/AI/plans/vanan-priority-master-plan.md` Phase 2/PR2A, regression guards §2, Q2
> Phạm vi: `PriorityVisitSession` tenant-scoped trong ShopERP SQLite, public `POST /api/v1/priority/check-in` + `check-out` + customer `GET /sessions/active`, wrap visit hiện có, booking check-in hook, timeout job, outbox events. KHÔNG staff inbox/notification policy UI (PR2B), KHÔNG premium UX/vanity (PR2C), KHÔNG phụ thu (PR2D).
>
> **CARD NHẠY CẢM — đọc kỹ trước khi implement:**
> - Không implement khi PR1B chưa xong. Consent enforcement là release gate, không phải optional.
> - Mọi behavior mới gate sau `Priority_Enabled`; flag OFF phải byte-compatible với flow hiện tại.
> - Không lộ `CustomerId` trong payload client-side/SignalR (AC-06). `CustomerId` chỉ đi trong server-internal API/outbox cần thiết.
> - **TDD bắt buộc:** viết test T1–T32 (§6) TRƯỚC, xem fail, mới implement. Test SQLite thật `DataSource=test_{guid};Mode=Memory;Cache=Shared` cho unique/race — CẤM EF InMemory.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (không tranh luận lại)

| # | Quyết định | Hệ quả |
|---|---|---|
| A1 | `PriorityVisitSession` là **tenant-scoped operational data, canonical trong ShopERP SQLite** | Theo D-ARCH1: tenant-scoped data → SQLite. PG/Gateway chỉ orchestrate/validate consent rồi gọi internal write endpoint. `3_CoreHub/Infrastructure/VanAnDbContext.cs` Ignore whole entity; không tạo PG table. |
| A2 | Không xây presence mới; wrap đúng nền tảng hiện có | QR/geofence dùng `IVisitRecorder` + `StoreVisitEvent`; booking hook dùng `BookingService.CheckInAsync` hiện có. BLE cấm tuyệt đối (D-PRES). |
| A3 | Consent/eligibility check ở Gateway trước khi forward write | Public Gateway endpoint xác thực `X-Customer-Token` qua identity authority hiện có (`CustomerTokenValidationHelper` forward `/api/customer-identity/me`), kiểm tenant feature + customer Priority Mode + consent `Presence`; sau đó gọi đúng ShopERP internal endpoint của tenant bằng `[InternalApiKey]`. ShopERP internal endpoint không tự quyết consent. |
| A4 | Session timeout default = **240 phút (4h)**; configurable per-tenant | Q2 chốt. Override pilot qua `SystemSetting` key `Priority:{tenantId}:SessionTimeoutMinutes`, range 30–720. Không tạo cột timeout trong `TenantPriorityConfig` ở card này để tránh đụng ownership PR2D. |
| A5 | Một customer chỉ có **một session mở/tenant** | Enforce bằng `OpenSessionKey` unique nullable (`priority-open:{tenant}:{customer}`), clear khi end. Race loser đọc lại session hiện có và trả idempotent result. |
| A6 | Session là state machine operational, không phải ledger append-only | Cho phép update status/action columns. Outbox events là append-only fact. Không update/delete `StoreVisitEvent` history ngoài enrichment link được chốt ở A8. |
| A7 | `StoreVisitEvent.PrioritySessionId` là nullable logical link, không FK cứng | `StoreVisitEvent` SQLite-only (`Domain.cs:6746`, PG ignore tại `3_CoreHub/Infrastructure/VanAnDbContext.cs:389`). Không tạo FK cross-database. |
| A8 | Dedupe hit vẫn link session khi hợp lệ | Nếu `VisitRecorder` dedupe 4h trả visit cũ, cho phép `LinkPrioritySession` khi visit chưa link hoặc cùng session; không overwrite session khác. Đây là enrichment giống `AssignCustomer` (`Domain.cs:6815`), không phải sửa business history. |
| A9 | Timeout = background job + lazy check | Worker đóng batch mỗi 60s để emit event đúng giờ; read/action path cũng lazy-expire để không bao giờ thao tác trên session quá hạn. |
| A10 | Không hardcode tenant, không service/csproj mới | Domain trong `1_Shared`, service trong `3_CoreHub` hoặc module ShopERP hiện có, controller trong host hiện có (D-ARCH1). |
| A11 | PR2A cần `Priority_Enabled` + `Customer.PriorityEnabled/PriorityMode` đã có từ PR1D | Master wave chỉ ghi depends PR1B nhưng runtime cần opt-in flags. Nếu PR1D chưa merge, STOP hỏi owner; không tự thêm duplicate schema khác spec PR1D. |
| A12 | MVP implementation giữ nguyên helper hiện có chỉ như **single-instance/same-instance pilot compatibility**; chưa coi đây là giải pháp multi-VPS token portability | Token hiện được mint/validate qua `/api/customer-identity/me` ở ShopERP bằng DataProtection key cục bộ. Named client `shoperp` mặc định không chứng minh được token của customer thuộc VPS/instance khác. PR2A không tự di cư cơ chế token trong card này; trước pilot multi-VPS phải có quyết định OQ-5 (central validation/shared keyring/canonical identity service). |
| A13 | Session/visit chỉ reference canonical `CustomerId`; KHÔNG yêu cầu row `Customer` local trong tenant ShopERP và KHÔNG check `Customer.TenantId == tenantId` | `Customer.TenantId` hiện là tenant nơi record được tạo/merge, không phải membership toàn network. `StoreVisitEvent`/session đều logical reference không FK; Gateway đã validate identity canonical trước khi forward. Điều này tránh chặn cross-tenant check-in khi replication local chưa hoàn chỉnh. Profile/preferences local nếu có là enrichment của PR2B, không phải điều kiện tạo session. |

---

## 2. AUDIT HIỆN TRẠNG / CODE REUSE (evidence đã verify)

| Nhu cầu | Hiện có | Cách reuse |
|---|---|---|
| Visit append/dedupe 4h | `5_WebApps/ShopERP/Modules/CustomerContext/VisitRecorder.cs:15-136` | mở rộng bằng detailed result (`visitId/created/deduped`) trong khi giữ `RecordAsync` bool wrapper cho callers cũ; không duplicate dedupe/outbox/metering logic |
| Visit realtime generic | `5_WebApps/ShopERP/Modules/CustomerContext/VisitNotifier.cs` broadcast `CustomerArrived` qua `/orderHub` | giữ nguyên cho arrival hiện tại; priority-specific realtime là PR2B |
| Self check-in geofence | `5_WebApps/ShopERP/Controllers/CustomerContextController.cs:261-282` | không thay đổi contract cũ; endpoint priority mới wrap cùng recorder |
| Gateway forward cũ | `2_Gateway/Controllers/CustomerContextController.cs:29-30` | precedent forward; priority endpoint mới phải routing đúng tenant multi-VPS |
| Multi-VPS ShopERP resolve | `2_Gateway/Controllers/ProductsController.cs:34-63` | copy pattern thành resolver nhỏ dùng cho priority; fallback named client `shoperp` |
| Customer token validation | `2_Gateway/Services/CustomerTokenValidationHelper.cs` | reuse nguyên helper/named client `shoperp` làm identity authority hiện có (A12); chỉ multi-VPS route internal business endpoint, không tạo overload validate theo tenant trong MVP |
| Internal service-to-service auth | `InternalApiKey` filter + `X-Internal-Api-Key` precedent `MirrorOrdersController`, `InternalCustomerTokenController` | bảo vệ ShopERP internal write endpoint |
| StoreVisitEvent shape | `1_Shared/Domain.cs:6746-6826` | thêm nullable `PrioritySessionId`; constructor optional cuối; method `LinkPrioritySession` |
| Shift foundation | `Shift` `Domain.cs:2143+` | PR2B dùng; PR2A không implement eligibility fan-out |
| Outbox/NATS | `3_CoreHub/Infrastructure/OutboxMessage.cs`; `NatsSyncWorker.BuildSubject` `3_CoreHub/Services/NatsSyncWorker.cs:235-243` | enqueue cùng transaction SQLite; subject thực tế test khóa |
| Background toggles | `BackgroundServiceToggleService.cs:22-37` | đăng ký `PrioritySessionTimeoutWorker` vào KnownServices + honor toggle |
| Session/consent semantics | `task_pr1a_consent_engine_core.md` §5 | `Presence` purpose bắt buộc; fail-closed |

---

## 3. DATA MODEL — ADDITIVE ONLY

### 3.1. Enum + VO mới trong `1_Shared/Domain.cs`

```csharp
public record PriorityVisitSessionId(Guid Value);

public enum PriorityCheckInMethod
{
    Qr = 1,
    Geofence = 2,
    Booking = 3,
    Manual = 4
}

public enum PriorityVisitSessionStatus
{
    Active = 1,
    Acknowledged = 2,
    Assigned = 3,
    Completed = 4,
    Expired = 5,
    Cancelled = 6
}

public enum PrioritySessionEndReason
{
    Checkout = 1,
    Timeout = 2,
    PriorityModeOff = 3,
    ConsentRevoked = 4,
    StaffCompleted = 5,
    Cancelled = 6
}
```

### 3.2. Entity `PriorityVisitSession` — SQLite-only, tenant-scoped

| Field | Type | Rule |
|---|---|---|
| `PriorityVisitSessionId` | VO ignored | single-identity: ctor `Id = PriorityVisitSessionId.Value` |
| `CustomerId` | Guid | logical reference canonical Customer; không navigation/FK |
| `CheckInMethod` | enum string/int theo config hiện có | QR/geofence/booking/manual |
| `Status` | enum | default Active |
| `CheckedInAt` | DateTime UTC | server-set, không trust client |
| `ExpiresAt` | DateTime UTC | `CheckedInAt + tenant timeout` |
| `EndedAt` | DateTime? | set khi closed |
| `EndReason` | enum? | null khi đang mở |
| `BookingId` | Guid? | logical reference nếu method Booking |
| `OpenSessionKey` | string? max 100 | unique khi non-null; clear khi close |
| `IdempotencyKey` | string? max 100 | unique khi non-null |
| staff lifecycle columns cho PR2B | `AcknowledgedAt/By`, `AssignedToStaffUserId/AssignedAt`, `CompletedAt/CompletedBy` nullable | PR2A tạo schema để PR2B không phải alter hot table; PR2A chưa expose action endpoints |

Indexes mandatory:
- unique filtered/Nullable semantics trên `OpenSessionKey` (SQLite unique index; multiple NULL allowed);
- unique `IdempotencyKey` khi non-null;
- `(TenantId, CustomerId, CheckedInAt)`;
- `(TenantId, Status, ExpiresAt)` cho timeout worker/inbox.

Domain methods:
- `Create(...)` validate tenant/customer không empty, expiry > now, method hợp lệ.
- `IsOpen()` = Active/Acknowledged/Assigned và `EndedAt == null`.
- `IsExpiredAt(now)`.
- `Checkout(now)` → Completed + EndReason.Checkout.
- `Expire(now)` → Expired + Timeout.
- `Cancel(now, reason)` → Cancelled.
- `MarkStaffCompleted(...)` dùng cho PR2B.
- Guard: đã closed thì không transition; repeated same close phải idempotent ở service layer, không throw 500.

### 3.3. Mở rộng `StoreVisitEvent` additive

- `Guid? PrioritySessionId` nullable.
- Constructor thêm optional parameter cuối `Guid? prioritySessionId = null` để không break callers hiện có.
- `LinkPrioritySession(Guid sessionId)`:
  - empty → throw;
  - đã link cùng session → no-op;
  - đã link session khác → `InvalidOperationException`.

### 3.4. Optional additive enum `VisitSource.Booking = 6`

CHỈ thêm nếu implementer cần ghi visit booking đúng nguồn. Nếu thêm: scan consumers `VisitSource.` hiện tại (`VisitRecorder`, `VisitClaimHandler`, Guard scan, tests) và bổ sung display mapping nếu có. Không đổi numeric values hiện có.

### 3.5. EF/migration

- `ShopERPDbContext`: DbSet + inline config hoặc configuration theo precedent SQLite-only; `3_CoreHub/Infrastructure/VanAnDbContext.cs`: `Ignore<PriorityVisitSession>()`.
- SQLite migration additive-only: `CREATE TABLE PriorityVisitSessions`, indexes; `ALTER TABLE StoreVisitEvents ADD COLUMN PrioritySessionId TEXT NULL`.
- PG migration: **không có** cho session. Nếu migration scaffold sinh bảng PG do config scan, đó là bug phải sửa bằng Ignore.
- `SharedSchemaParityTests` phải pass vì whole entity absent PG là hợp lệ; `StoreVisitEvent` cũng absent PG nên property mới không vi phạm parity.

---

## 4. IMPLEMENTATION

### 4.1. Timeout config service

`3_CoreHub/Services/Priority/PrioritySessionTimeoutProvider.cs` (hoặc module ShopERP nếu không cần share):

```csharp
Task<TimeSpan> GetTimeoutAsync(Guid tenantId, CancellationToken ct);
```

- Default 240 phút.
- Đọc `SystemSetting` key `Priority:{tenantId}:SessionTimeoutMinutes` bằng `.IgnoreQueryFilters()` có comment tenant-scoped ops config.
- Parse int; invalid/<30/>720 → log warning + fallback 240.
- Cache 60s maximum; test có thể fake clock/provider.
- Không expose PII, không owner UI trong card này.

### 4.2. Service write — `PriorityVisitSessionService`

Interface tối thiểu:

```csharp
Task<PriorityCheckInResult> CheckInAsync(PriorityCheckInCommand cmd, CancellationToken ct);
Task<PriorityCheckOutResult> CheckOutAsync(Guid tenantId, Guid sessionId, Guid customerId, CancellationToken ct);
Task<PriorityVisitSession?> GetActiveSessionAsync(Guid tenantId, Guid customerId, DateTime utcNow, CancellationToken ct);
Task<int> ExpireDueSessionsAsync(DateTime utcNow, int batchSize, CancellationToken ct);
```

`CheckInAsync` chạy trong ShopERP SQLite:
1. Validate tenant/customer/method/idempotency.
2. Lazy-expire session mở quá hạn của customer.
3. Nếu đã có open session cùng tenant/customer: trả `existing=true`, không tạo duplicate, không event mới.
4. Nếu `IdempotencyKey` đã tồn tại: trả session cũ.
5. Ghi/nhận visit trước bằng API detailed của `IVisitRecorder` với source/confidence mapping:
   - QR → `VisitSource.Qr`, `Confirmed`
   - Geofence → `Geofence`, `Inferred`
   - Booking → `Booking` nếu enum được thêm; fallback `Manual`, `Confirmed`
   - Manual → `Manual`, `Confirmed`

   `RecordAsync` bool hiện tại không đủ vì dedupe hit không trả `visitId`. Refactor additive kiểu `RecordDetailedAsync(...) → {visitId, created, deduped}` và giữ `RecordAsync` wrapper backward-compatible. Vì recorder hiện `SaveChanges` và catch race có `ChangeTracker.Clear()`, **không được** để session/outbox đang tracked trong cùng DbContext khi gọi recorder. Sequence an toàn: recorder hoàn tất trước; sau đó mới add/update session + visit-link + outbox trong transaction riêng. Nếu crash giữa hai bước, visit append-only vẫn đúng nhưng chưa link; retry/dedupe path có thể link lại — không tạo link tới session chưa tồn tại.
6. Tạo session status Active, `OpenSessionKey` unique.
7. Trong cùng transaction với session write: load visit theo `visitId`, gọi `LinkPrioritySession(sessionId)` nếu chưa link/cùng session; enqueue outbox event `PriorityCheckInCompleted`. Payload internal tối thiểu `eventId/sessionId/tenantId/customerId/method/bookingId/occurredAtUtc/correlationId`.
8. Metering fire-and-forget caller `priority`, serviceCode `priority.checkin`, idempotency `priority-checkin:{sessionId}`; fail-open G9, không block check-in.
9. Race unique `OpenSessionKey`/idempotency: catch `DbUpdateException`, clear tracker ở transaction/session-write step, reload existing, trả idempotent; không retry vô hạn. Nếu race xảy ra sau khi visit đã ghi, không xóa/sửa history — chỉ không overwrite link của session khác.

`CheckOutAsync`: chỉ customer owner của session hoặc staff internal flow được gọi; close nếu open, enqueue `PrioritySessionEnded` cùng transaction. Nếu đã closed → trả current idempotent.

### 4.3. Gateway public API

Controller mới `2_Gateway/Controllers/PriorityCheckInController.cs`, route `/api/v1/priority`.

`POST /check-in` request:

```json
{
  "tenantId": "guid",
  "method": "Qr|Geofence|Booking",
  "bookingId": "guid|null",
  "idempotencyKey": "string<=100",
  "deviceId": "string|null"
}
```

Flow:
1. `tenantId` required, tồn tại, active. Resolve ShopERP client đúng tenant theo `Tenant.ShopInstanceId → ShopInstance.BaseUrl` (copy resolver pattern `ProductsController`).
2. `X-Customer-Token` required; validate bằng `CustomerTokenValidationHelper.ValidateAsync` hiện có qua identity authority mặc định (A12). Không tạo overload validate theo tenant trong MVP. Sau khi có `customerId`, forward write/read nghiệp vụ tới đúng ShopERP instance đã resolve ở bước 1.
3. Customer identity đã được validate ở bước 2 là đủ cho write; ShopERP không yêu cầu row Customer local hay match `Customer.TenantId` (A13). ShopERP chỉ recheck tenant scope/input integrity.
4. Check `Priority_Enabled` tenant. Nếu chưa có service lookup trên Gateway theo PR1D, STOP hỏi — không bypass.
5. Check customer `PriorityEnabled && PriorityMode ON` và consent `Presence` qua enforcement service PR1B. Fail-closed: thiếu consent/tenant/customer không resolve/enforcement lỗi → 403/503 theo semantics, không tạo session.
6. Rate limit public theo precedent (`concierge-public` hoặc policy hiện có) — tối thiểu per-customer+tenant 10/phút; config không hardcode rải rác.
7. Forward nội bộ `POST /api/internal/priority/check-in` kèm `X-Internal-Api-Key`; body có customerId server-side, không trust client.
8. Trả `201/200` `{sessionId,status,checkedInAt,expiresAt,existing}` — **không trả CustomerId**.
9. Downstream ShopERP unavailable → 503; client được phép fallback normal flow nhưng không fake success.

`POST /check-out` request `{tenantId,sessionId}` + customer token. Gateway validate + forward internal. Response không customerId.

`GET /sessions/active?tenantId={guid}` + customer token — read model tối thiểu cho PR2C Priority Hub/experience:
1. Gateway validate token + tenant Priority flag giống check-in. Read không cần consent mới ngoài eligibility vì customer đọc dữ liệu của chính mình; consent/enforcement vẫn fail-closed nếu contract PR1B yêu cầu Presence cho dữ liệu session.
2. Forward internal `GET /api/internal/priority/sessions/active?tenantId=...&customerId=...` tới đúng ShopERP.
3. ShopERP lazy-expire trước khi query trả về: nếu session open nhưng `ExpiresAt <= now`, đóng timeout trong cùng service path rồi trả `active=null` (hoặc 204) — không trả session đã hết hạn như còn active.
4. Response luôn 200 JSON khi token/tenant hợp lệ: có session → `{"active":{"sessionId":"...","tenantId":"...","status":"Active","checkedInAt":"...","expiresAt":"...","checkInMethod":"Qr"}}`; không có → `{"active":null}`. Không trả CustomerId/name/phone.
5. Endpoint này là contract bắt buộc cho PR2C. Nếu sau này experience API aggregate server-side, vẫn reuse read service này thay vì đọc `StoreVisitEvent`.

### 4.4. ShopERP internal API

`5_WebApps/ShopERP/Controllers/InternalPrioritySessionController.cs`:
- `[AllowAnonymous]` + `[InternalApiKey]` đúng precedent; không public anonymous thật.
- Route `/api/internal/priority`.
- Recheck: tenant tồn tại trong request scope, input `customerId` non-empty và khớp tokenized command từ Gateway. Không yêu cầu customer row local/tenant match vì session dùng canonical logical reference (A13).
- Endpoints tối thiểu: `POST /check-in`, `POST /check-out`, `GET /sessions/active` (customerId chỉ đi server-internal query/body, không public response).
- Không business logic trong controller — gọi service.
- Không nhận/tra cứu/sharing profile ở card này.

### 4.5. Booking check-in hook

Trong `2_Gateway/Controllers/TenantBookingController.cs` action CheckIn hiện có (`:192`):
1. Sau `BookingService.CheckInAsync` thành công, nếu booking có `CustomerId`.
2. **Không** gọi public endpoint vì request staff không có `X-Customer-Token` của khách. Gateway dùng cùng orchestration service nội bộ: validate tenant flag + priority mode + consent `Presence` theo `CustomerId` server-side, rồi gọi ShopERP internal endpoint method `Booking`, idempotency `booking-checkin:{bookingId}`.
3. Failure priority KHÔNG làm booking check-in fail (degraded mode); log warning + correlation.
4. Không gọi nếu feature flag/priority mode/consent fail — coi như no-op, không lỗi.
5. `CustomerId` không được thêm vào response/SignalR/client payload của booking check-in.

### 4.6. Timeout worker

`PrioritySessionTimeoutWorker` trong ShopERP:
- `BackgroundService`, poll 60s (config `Priority:TimeoutWorkerIntervalSeconds`, clamp 15–300).
- Honor `BackgroundServices:EnablePrioritySessionTimeoutWorker` default ON; thêm KnownServices entry.
- Mỗi batch tối đa 100 sessions `ExpiresAt <= now` còn open.
- Với từng session: `Expire(now)` + enqueue `PrioritySessionEnded` cùng transaction; không batch một transaction khổng lồ.
- Worker lỗi một session không kill vòng đời service; log + continue session khác.
- Test dùng fake time hoặc seed ExpiresAt quá khứ, không `Task.Delay` dài.

### 4.7. Events

Thêm constants nếu chưa có:
- `PriorityCheckInCompleted`
- `PrioritySessionEnded`

NATS subject kỳ vọng do `BuildSubject` camel-split:
- `vanan.shoperp.priority.check.in.completed`
- `vanan.shoperp.priority.session.ended`

Test literal subject nếu có harness; nếu convention đổi thì cập nhật test cùng commit. Payload server-internal, không PII ngoài identifiers cần xử lý.

### 4.8. QR entry / Consumers affected (T5 bắt buộc)

**Format mới:** door QR là URL absolute tới KhachLink:
`{khachlink-origin}/priority/checkin/{tenantId}?src=door`

Consumers bắt buộc cập nhật/test cùng commit:
1. `5_WebApps/KhachLink/Pages/Scan.razor` — thêm `/priority/checkin/` vào `LocalRoutePrefixes`; test không open-redirect domain lạ.
2. Page mới `5_WebApps/KhachLink/Pages/PriorityCheckIn.razor` — parse tenantId, yêu cầu đăng nhập, gọi Gateway check-in.
3. `KhachLinkLayout`/profile flags nếu route cần nav guard — verify không vượt `ProfileGuard` sai.
4. `GET /api/v1/priority/sessions/active` — consumer tương lai bắt buộc: PR2C Priority Hub/experience. Response shape additive, không consumer legacy.
5. E2E spec mới (§6) là consumer cuối.
6. Không thay đổi `/qr/claim`, product QR, referral QR, combo/live/store routes hiện có.

Nếu chưa implement PR2C Hub, `/priority/checkin` là page utility nhỏ độc lập; không phụ thuộc premium theme.

---

## 5. REGRESSION GUARDS (master plan §2 — bắt buộc)

1. `Priority_Enabled=false` → `POST /api/v1/priority/check-in` 403/404 theo contract, **không tạo session**, không đổi `POST /api/customer-context/me/check-in` hiện tại.
2. Customer chưa opt-in Priority hoặc thiếu consent → normal check-in vẫn hoạt động; không silent upgrade.
3. Response/public payload không chứa `CustomerId`, phone, name, email.
4. Additive-only migration; zero ALTER/DROP ngoài ADD COLUMN nullable.
5. Single-identity checklist: ctor sync `Id`, EF Ignore VO, không LINQ theo VO, không đọc VO sau load.
6. Tenant isolation release gate: tenant A không tạo/đọc/checkout session tenant B; internal endpoint không trust tenant từ body ngoài scope.
7. Consent fail-closed: DB/enforcement lỗi → không tạo session.
8. Không lệ flow hiện tại: `VisitRecorderTests`, `VisitClaimHandlerTests`, `VisitArrivalFeedTests` phải pass không xấu xí; thêm test mới không sửa expectation cũ trừ khi behavior additive có justification.
9. Outbox và session write cùng transaction — không có session committed mà event luôn missing trong test transaction.
10. Không business logic trong controller/hub; controller chỉ auth/orchestrate.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects đề xuất:
- Domain/service SQLite: `6_Tests/VanAn.ShopERP.Tests/Priority/PriorityVisitSessionTests.cs`
- Integration schema: `6_Tests/VanAn.Integration.Tests/SharedSchemaParityTests.cs` (không sửa logic, phải pass)
- Gateway controller/service boundary: test hiện có nếu harness Gateway sẵn; nếu không, controller thin + service integration ở ShopERP.Tests.
- bUnit page: `VanAn.ShopERP.Tests` không áp dụng; dùng test project KhachLink hiện có nếu có, otherwise E2E-only + component logic service unit tests.

| # | Test |
|---|---|
| T1 | Entity ctor reject tenant empty/customer empty/expiry<=checked-in/idempotency quá dài |
| T2 | Single-identity: `Id == PriorityVisitSessionId.Value`; EF model Ignore VO |
| T3 | Create Active session persist/roundtrip đúng UTC, status, timeout |
| T4 | Unique OpenSessionKey: hai insert cùng tenant+customer open race SQLite shared-cache → đúng 1 thành công |
| T5 | OpenSessionKey cho phép session mới sau khi session cũ close (null không unique conflict) |
| T6 | IdempotencyKey duplicate → trả cùng session, không insert row/event duplicate |
| T7 | Tenant khác nhau cùng customer vẫn có thể có 1 open session/tenant |
| T8 | Checkout open session → Completed, EndReason Checkout, EndedAt UTC, OpenSessionKey null |
| T9 | Checkout repeated/idempotent → không đổi EndedAt, không event duplicate |
| T10 | Expire open session quá hạn → Expired + Timeout |
| T11 | Expire chưa tới hạn → no-op |
| T12 | Closed session không thể acknowledge/assign/complete/expire lần nữa |
| T13 | TimeoutProvider default 240 khi không setting |
| T14 | TimeoutProvider parse override hợp lệ, invalid/<30/>720 fallback 240 + log |
| T15 | CheckIn service tạo session + gọi VisitRecorder đúng mapping QR Confirmed; case không có row `Customer` local vẫn tạo được session/visit vì chỉ logical canonical reference (A13) |
| T16 | CheckIn geofence mapping `Geofence/Inferred` |
| T17 | StoreVisitEvent có `PrioritySessionId` đúng khi recorder tạo mới |
| T18 | Dedupe hit: visit cũ chưa link được link session; visit đã link session khác không overwrite |
| T19 | CheckIn khi đã có open session → existing=true, không tạo StoreVisitEvent/session/event duplicate |
| T20 | CheckIn transaction: session + visit `PrioritySessionId` link + `PriorityCheckInCompleted` cùng commit/rollback; payload không chứa name/phone; không có link tới session chưa tồn tại |
| T21 | NATS subject convention literal đúng camel-split |
| T22 | Timeout worker batch đóng đúng session quá hạn + enqueue `PrioritySessionEnded`; không đóng session active chưa hạn |
| T23 | Worker idempotent khi chạy 2 lần: không duplicate event/session transition |
| T24 | Worker toggle OFF → không xử lý |
| T25 | Booking hook: booking check-in thành công nhưng priority downstream fail → booking vẫn CheckedIn, không exception ra ngoài |
| T26 | Booking hook gọi priority internal orchestration với method Booking + idempotency `booking-checkin:{bookingId}` khi customerId có, không yêu cầu customer token trên staff request |
| T27 | API contract: response check-in không có field `customerId` (JSON scan), có expiresAt đúng timeout |
| T28 | **Regression flag OFF:** existing `POST /api/customer-context/me/check-in` behavior/recorder result giữ nguyên baseline; priority endpoint không tạo side effect |
| T29 | `GET /sessions/active` trả đúng open session của customer+tenant với shape `{active:{...}}`; customer khác/tenant khác → `active:null` hoặc 403/404 theo tenant isolation contract |
| T30 | `GET /sessions/active` lazy-expire session quá hạn: status chuyển Expired + outbox Timeout đúng một lần, response `active:null` |
| T31 | `GET /sessions/active` JSON không chứa `customerId`, name, phone; repeated call idempotent không tạo event duplicate |
| T32 | Multi-VPS business routing: internal check-in/read forward tới `ShopInstance.BaseUrl` B của tenant — không nhầm named client mặc định A; fallback chỉ khi tenant không có ShopInstance. Test này KHÔNG claim cross-VPS customer-token portability; vấn đề đó thuộc OQ-5 |

E2E (Gate 4, sau implement): `6_Testing/e2e-tests/priority-checkin.spec.ts`
- đăng nhập customer test hợp lệ (dùng RV auth an toàn, không hardcode secret);
- mở `/priority/checkin/{tenant}` → success state và `expiresAt` hiển thị;
- quét URL cùng format qua Scan page → route nội bộ, không mở external domain;
- flag OFF/tenant thường → mass-market scan/store journey không đổi.

---

## 7. RV 5-LAYER (sau deploy — positive-data assert, rule T4)

1. **API layer:** dùng customer thật của tenant pilot có consent: `POST /api/v1/priority/check-in` → assert `sessionId` non-empty, `status=Active`, `expiresAt-checkedInAt=240m` hoặc đúng override. Sau đó query DB SQLite assert đúng row + outbox event cùng sessionId.
2. **Static assets:** KhachLink build có `/priority/checkin` route; không 404 JS/WASM.
3. **Playwright runtime:** mở URL checkin thật → không console error; success state xuất hiện.
4. **UI flow:** repeat check-in ngay → response/UX hiển thị session hiện tại, không duplicate row (assert count DB = 1).
5. **Manual/browser + ops:** chờ/đặt timeout ngắn ở test tenant → worker đóng đúng, DB `Status=Expired`, outbox `PrioritySessionEnded` tồn tại; sau đó remove override và ghi lại RV evidence.

STOP ở layer đầu tiên fail. Không dùng `200` hoặc `[]` làm pass.

---

## 8. ROLLBACK PLAN

### App rollback
1. Tắt `Priority_Enabled` tenant → public endpoint deny, không behavior mới.
2. Set `BackgroundServices:EnablePrioritySessionTimeoutWorker=false` nếu worker gây lỗi; session còn open nhưng không auto-close.
3. Revert deploy app Gateway/ShopERP về image trước nếu lỗi nghiêm trọng.

### DB rollback
- Không cần rollback ngay vì additive-only: bảng/column nullable không ảnh hưởng binary cũ.
- Nếu bắt buộc: migration down riêng sau khi xác nhận không còn production dependency; không chạy down vội trong incident.

### Data mitigation
- Nếu tạo session sai hàng loạt: close bằng operational script idempotent `Cancel` + event, không delete rows.
- Nếu timeout override sai: xóa/update `SystemSetting` key, invalidate cache tối đa 60s.

---

## 9. DEPENDENCIES & OPEN QUESTIONS

### Dependencies hard
- PR1A consent core đã merge.
- PR1B consent enforcement Gateway đã merge và expose service/internal contract kiểm `Presence`.
- PR1D priority opt-in flags đã merge hoặc owner xác nhận cách xử lý trước (xem OQ-1).
- Internal API key config Gateway↔ShopERP đã hoạt động trên môi trường target.

### Open questions cần owner xác nhận

| # | Câu hỏi | Đề xuất/card đang chọn | Block? |
|---|---|---|---|
| OQ-1 | Master wave chỉ ghi PR2A depends PR1B, nhưng check-in cần `Customer.PriorityEnabled/PriorityMode` + `Priority_Enabled` từ PR1D. | Coi PR1D là hard dependency hoặc owner cho phép PR2A merge sau khi flags có sẵn trên branch integration. | Có nếu PR1D chưa hoàn thành |
| OQ-2 | Timeout config owner UI nằm đâu? | PR2A chỉ SystemSetting per-tenant; owner UI để PR2D/PR2B sau. | Không block pilot |
| OQ-3 | Có cần opaque rotating QR cho door check-in thay tenantId static? | MVP dùng static tenant URL + rate-limit; token không chứa customer identity. Nâng cấp sau nếu abuse thật. | Không block MVP nhưng cần security sign-off |
| OQ-4 | `TenantPriorityConfig` ownership hiện PR2D đang viết như tạo entity mới. | PR2A không đụng entity đó; nếu sau này cần timeout/notification policy trong entity thì PR2D phải extend thống nhất. | Không block PR2A |
| OQ-5 | Customer token portability across multi-VPS chưa được chứng minh: token hiện là DataProtection payload validate tại một ShopERP instance/keyring. | Cần owner/architect chốt một trong: centralized PG identity-token validation, shared DataProtection keyring + token replication semantics, hoặc phạm vi pilot giới hạn same-instance. PR2A vẫn route business endpoint đúng tenant nhưng không âm thầm claim multi-VPS auth đã xong. | **Có cho multi-VPS pilot**; không block single-instance implementation nếu owner chấp nhận giới hạn |
