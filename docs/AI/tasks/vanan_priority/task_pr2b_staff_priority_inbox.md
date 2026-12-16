# TASK CARD PR2B — STAFF PRIORITY INBOX + NOTIFICATION FAN-OUT + MINI PROFILE THEO GRANT

> Status: ✅ DONE — RV PROD PASS 2026-12-16 — commit 8f29c018 · 71/71 ShopERP + 176/176 Core + 42/42 Integration + parity · SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §5.3/§6/§7.2/§9/AC-03/AC-04/AC-06/AC-07 · Master plan `docs/AI/plans/vanan-priority-master-plan.md` Phase 2/PR2B + regression guards §2
> Phạm vi: ShopERP Priority Inbox, realtime SignalR/push fan-out sau check-in, acknowledge/assign/complete, Shift+role gating, customer mini-profile server-side theo consent+sharing grant. KHÔNG session creation/timeout (PR2A), KHÔNG voice/video concierge (PR4A), KHÔNG contextual AI guidance (PR4B).
>
> **CARD NHẠY CẢM — privacy/security trước tiên:**
> - Mini-profile chỉ trả đúng field được consent + sharing grant; filtering ở server, không filter UI.
> - Không lộ `CustomerId` trong response/SignalR/client payload. Staff thao tác bằng `sessionId`.
> - Mọi fan-out phải tenant-scoped; tuyệt đối không broadcast PII hoặc session data cross-tenant qua `/orderHub` hiện tại.
> - **TDD bắt buộc:** viết test T1–T30 (§6) TRƯỚC, xem fail, mới implement. SQLite thật `Mode=Memory;Cache=Shared`; bUnit cho UI; integration/API cho tenant isolation.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT

| # | Quyết định | Hệ quả |
|---|---|---|
| B1 | Staff surface = ShopERP PWA hiện có, không staff app mới | Đúng SRS §9. Page mới `/priority/inbox`; menu trong `5_WebApps/ShopERP/Services/ShopErpMenuService.cs`. |
| B2 | Canonical session/inbox data đọc từ ShopERP SQLite | PR2A đặt `PriorityVisitSession` tenant-scoped SQLite. Inbox query local, không query PG cho danh sách. |
| B3 | Notification realtime không dùng broadcast-all cho priority | `/orderHub` hiện `[AllowAnonymous]` và `CustomerArrived` broadcast all (`5_WebApps/ShopERP/Modules/CustomerContext/VisitNotifier.cs`) — chỉ reuse infrastructure, KHÔNG copy hành vi unsafe. Priority dùng group riêng `priority_tenant_{tenantId}` + realtime token ngắn hạn. |
| B4 | SignalR payload chỉ là ping tối thiểu | `{sessionId,tenantId,status,changedAtUtc}`. Inbox nhận ping → gọi protected API reload mini-profile. Không gửi name/preferences/phone/customerId qua hub. |
| B5 | Push staff cần subscription riêng | `PushSubscription` hiện là customer-owned (`Domain.cs:1777`). Tạo `StaffPushSubscription` additive thay vì nhồi staffUserId vào CustomerId. Đây là endpoint subscription, không phải `StaffDevice` identity bị SRS loại. |
| B6 | Eligible staff mặc định = role `Staff` hoặc `Owner`, active, có Shift đang mở trong tenant | Owner vẫn nhận nếu đang mở ca. Không auto-notify Guard/Masterchef/StoreKeeper trừ khi owner cấu hình sau. |
| B7 | Acknowledge/assign/complete là state trên `PriorityVisitSession` | PR2A đã tạo lifecycle columns. PR2B implement transitions + endpoints/UI. Không thêm bảng assignment riêng ở MVP. |
| B8 | Mini-profile là server-side projection có access decision từ Gateway/PR1B | ShopERP không tự suy diễn consent. Contract là `GET /api/internal/priority/shared-profile` + metadata `allowedCategories` của PR1B; nếu implementation PR1B chưa đúng contract này, STOP sửa PR1B trước theo execution rule. |
| B9 | Owner bell/notification center dùng category mới append-only `Priority = 11` | Không đổi numeric values hiện có (`NotificationCategory` hiện 1–10 tại `Domain.cs:1416`). Owner notification là bổ sung, không thay staff realtime. |
| B10 | Fail-open cho notification, fail-closed cho data access | Lỗi push/SignalR/notification center không làm hỏng check-in; lỗi consent/enforcement khi render mini-profile → hiển thị bản tối thiểu không PII hoặc deny field, không fail-open lộ data. |

---

## 2. AUDIT HIỆN TRẠNG / CODE REUSE

| Nhu cầu | Hiện có | Cách reuse |
|---|---|---|
| OrderHub/SignalR | `3_CoreHub/Hubs/OrderHub.cs` | thêm method join group có token; không broadcast payload PII |
| Existing Blazor hub connection | `5_WebApps/ShopERP/Components/Pages/Counter/CustomerContextPage.razor:722-747`, Kitchen/Orders pages | clone pattern `.WithAutomaticReconnect()` nhưng join priority group sau connect |
| Generic arrival notifier | `5_WebApps/ShopERP/Modules/CustomerContext/VisitNotifier.cs` | không dùng cho priority vì Clients.All + CustomerId trong DTO; viết notifier riêng tối thiểu |
| Shift | `Shift` `Domain.cs:2143+`, `EndTime=null` khi đang mở | query active staff/tenant |
| Role model | `DemoUser.Role` `1_Shared/Domain/Aggregates/UserAggregate/DemoUser.cs`, enum `1_Shared/Domain/Aggregates/UserAggregate/UserRole.cs` (`Owner=1`, `Staff=4`) | permission gate; KHÔNG dùng duplicate obsolete `DemoUser`/`UserRole` trong `Domain.cs` |
| Owner notification center | `INotificationCenterService.CreateForOwnerAsync` | Gateway subscriber tạo owner notification idempotent theo ReferenceType/ReferenceId |
| Gateway internal API client pattern | `5_WebApps/ShopERP/Services/TokenVersionApiClient.cs`, `LoyaltyPointLedgerServiceHttpProxy.cs` | reuse pattern `Gateway:BaseUrl` + `X-Internal-Api-Key` cho enforcement call; `NotificationApiClient` chỉ là pattern owner JWT, không dùng cho internal endpoint |
| Menu SSOT | `ShopErpMenuService.BuildAsync` `5_WebApps/ShopERP/Services/ShopErpMenuService.cs:35+` | thêm item `/priority/inbox` cho Staff/Owner sau feature flag |
| Preferences local | `5_WebApps/ShopERP/Modules/CustomerContext/PreferenceLabelService.cs`, `CustomerPreferenceLabel` | mini-profile chỉ lấy Confirmed/non-rejected theo grant Preferences |
| Greeting fields | `Customer.PreferredName/Salutation/NameSource`, guard `CanDisplayPreferredName` `Domain.cs:1070-1139` | service-moment chào đúng tên; không fallback lộ full name nếu chỉ có preferred restricted? xem §4.5 |
| Push infra | `PushNotificationService` + WebPush | extract/reuse serializer/low-level sender; không copy-paste crypto/VAPID config |
| Idempotent event ingest | `ProcessedSyncEvent` central PG + DataSyncSubscriber patterns | Gateway priority notification subscriber phải idempotent |

---

## 3. DATA MODEL / SCHEMA — ADDITIVE ONLY

### 3.1. Không tạo lại session

Dùng fields đã chốt ở PR2A:
`AcknowledgedAt`, `AcknowledgedBy`, `AssignedToStaffUserId`, `AssignedAt`, `CompletedAt`, `CompletedBy`.

Nếu PR2A chưa thêm đúng columns khi integrate, PR2B được phép thêm **ADD COLUMN nullable** nhưng phải cập nhật PR2A trước theo rule deviation.

### 3.2. `StaffPushSubscription` mới — SQLite tenant-scoped

VO `StaffPushSubscriptionId`; enum không cần.

| Field | Type | Rule |
|---|---|---|
| `StaffUserId` | Guid | logical FK DemoUser.Id; không navigation cứng |
| `EndpointHash` | string(64) | SHA256 endpoint plaintext; unique `(TenantId, StaffUserId, EndpointHash)` |
| `SubscriptionJson` | encrypted string | WebPush subscription JSON; không query equality; Encrypt at rest vì endpoint keys là secret nhạy cảm |
| `UserAgent` | encrypted string? max 500 plaintext | tối thiểu cần debug |
| `IsActive` | bool | default true |
| `LastUsedAt` / `ExpiresAt` | DateTime? | renewal/expiration theo pattern customer push |

Methods: `Create`, `UpdateSubscription`, `Renew`, `MarkAsInactive`. Single-identity checklist đầy đủ.

### 3.3. Enum append-only

`NotificationCategory.Priority = 11` — thêm cuối enum, không reorder/đổi values hiện có.

### 3.4. EF/migration

- SQLite migration: create `StaffPushSubscriptions` + indexes. Không alter bảng cũ.
- PG: nếu cần outbox/notification ingest chỉ dùng entities hiện có; không tạo staff push PG.
- `VanAnDbContext` Ignore `StaffPushSubscription` nếu contract scan yêu cầu.
- Shared schema parity phải pass.

---

## 4. IMPLEMENTATION

### 4.1. Priority realtime token + hub group

Thêm service `IPriorityRealtimeTokenService` (ShopERP/CoreHub shared host):
- `CreateToken(tenantId, staffUserId, expires <= 10 phút)` bằng IDataProtection purpose `PriorityRealtimeToken.v1` hoặc HMAC server secret hiện có. Không dùng JWT staff dài hạn trong query string.
- `Validate(token, tenantId)` → staffUserId hoặc null; expired/invalid → false.

Endpoint authenticated `GET /api/v1/priority/staff/realtime-token`:
- `[Authorize(Roles="Owner,Staff")]`
- tenant claim phải khớp tenant scope hiện tại
- response `{token, expiresAt}`.

`OrderHub` (hoặc method mở rộng trong cùng hub hiện có — không hub mới nếu không cần):
```csharp
JoinPriorityTenantGroup(Guid tenantId, string realtimeToken)
```
- Hub chỉ orchestrate validate qua service; không business logic.
- success → group `priority_tenant_{tenantId}`.
- fail → không join, log debug, không throw sensitive error.

`PriorityRealtimeNotifier` gửi `PrioritySessionChanged` đến group đó với payload tối thiểu. Best-effort, không ném.

### 4.2. Staff push subscription APIs

`POST /api/v1/priority/staff/push/subscribe` `[Authorize(Roles="Owner,Staff")]`
- input subscription JSON từ browser pushManager.
- parse/validate endpoint+keys trước khi lưu.
- idempotent theo endpoint hash; update/renew nếu đã có.
`DELETE /api/v1/priority/staff/push/subscribe` — soft-deactivate current user's endpoint(s). Idempotent.

ShopERP inbox UI có toggle/xin quyền notification rõ ràng; không auto prompt xâm phạm. Service worker cần handler click mở `/priority/inbox`.

### 4.3. Eligibility + fan-out service

`IPriorityStaffNotificationService.NotifySessionCreatedAsync(session, ct)`:
1. Query active shifts tenant: `EndTime == null`, not deleted; join `DemoUser` by `StaffUserId`.
2. Filter `IsActive && Role in {Staff, Owner}`.
3. Nếu không có ai đang ca: owner fallback? **Chốt:** không gửi push owner ngoài ca vì AC-07 yêu cầu đúng ca; vẫn ghi owner notification center qua NATS subscriber để xem lại.
4. SignalR ping cho group tenant (không cần per-user vì membership group đã auth).
5. Web push tới từng active `StaffPushSubscription` của eligible users. Payload không PII: title "Khách ưu tiên vừa check-in", body "Mở Priority Inbox để xem thông tin được chia sẻ", url `/priority/inbox`, sessionId trong `data` nội bộ client.
6. Delivery failure 410/404 → deactivate subscription; lỗi khác log, không throw.
7. Notification fanout chạy after-commit/hangfire-like fire-and-forget nhưng test được inject. Không nằm trong transaction DB.

### 4.4. Gateway subscriber owner notification (optional nhưng chốt implement)

Mục tiêu: owner mở `/notifications` vẫn có vết in-app lâu dài ngay cả khi không mở inbox realtime.

- Subscriber Gateway consume `vanan.shoperp.priority.check.in.completed` từ NATS.
- Dedup bằng eventId header/outbox id qua `ProcessedSyncEvent` (theo infrastructure hiện có).
- Gọi `INotificationCenterService.CreateForOwnerAsync` category `Priority`, ReferenceType `PriorityVisitSession`, ReferenceId sessionId, actionUrl `/priority/inbox`.
- Body không PII: "Có khách Priority check-in lúc {giờ}. Mở inbox để xem thông tin được chia sẻ." Không chèn tên/phone.
- Failure notification center log + không crash subscriber sau retry policy hiện có.

### 4.5. Mini-profile composer server-side

`IPriorityMiniProfileService.BuildAsync(tenantId, sessionId, staffUserId, ct)`:
1. Load session trong tenant; nếu closed quá TTL hiển thị có thể trả status nhưng không thêm PII mới.
2. Gọi PR1B enforcement contract server-side qua Gateway internal client có `X-Internal-Api-Key` (pattern `TokenVersionApiClient`/`LoyaltyPointLedgerServiceHttpProxy`, không dùng owner JWT):

```http
GET /api/internal/priority/shared-profile?customerId={guid}&accessorTenantId={tenantGuid}&categories=BasicProfile,ContactInfo,Preferences,VisitHistory,LoyaltySummary&visitHistoryPurpose=Presence
X-Internal-Api-Key: ...
```

Response 200 có `allowedCategories` + `redactedCategories` + các payload canonical được phép (`basicProfile`, `loyaltySummary`, `contactInfo`). `allowedCategories` là access decision duy nhất cho cả payload canonical lẫn dữ liệu local tenant; không suy diễn từ việc section có mặt hay không. Response 404/`not_shared` hoặc 503 ⇒ xem như không có quyền cho mini-profile chi tiết (fail-closed display). `accessorTenantId` bắt buộc là tenant hiện tại từ staff auth/context, không nhận từ browser.

3. Build projection theo matrix:

| Field UI | Yêu cầu tối thiểu |
|---|---|
| `displayName` | `BasicProfile` nằm trong `allowedCategories`. Ưu tiên local `PreferredName` nếu `CanDisplayPreferredName`; fallback `basicProfile.preferredName` từ PR1B, rồi `FullName` local/canonical nếu được share. Nếu không đủ quyền → "Khách Priority" |
| `salutation` | cùng BasicProfile; chỉ hiển thị nếu `CanDisplayPreferredName` và salutation hợp lệ |
| `tier/points summary` | `LoyaltySummary` grant + purpose mapping PR1B; không trả ledger chi tiết |
| `preferences[]` | `Preferences` grant + PreferenceSharing; chỉ label Confirmed/non-rejected, tối đa 5, Constraint trước |
| `visitCount/lastVisit` | `VisitHistory` grant + explicit `visitHistoryPurpose=Presence` theo PR1B; chỉ aggregate count/time trong tenant hiện tại, không cross-tenant history |
| `phone/contact` | mặc định KHÔNG trả trong MVP trừ khi `ContactInfo` grant và owner bật hiển thị; nếu trả phải masked hoặc full theo consent — OQ-2 |
| `bookingSummary` | nếu method Booking, chỉ service/time, không ghi chú riêng tư trừ khi có consent phù hợp |

4. Nếu enforcement call fail/timeout: chỉ trả display generic + trạng thái session; không trả preferences/name/phone.
5. Ghi access audit hook: nếu PR1C `DataAccessAudit` API đã có thì gọi; nếu chưa, enqueue outbox internal `PriorityProfileViewed` chứa `sessionId/staffUserId/tenantId/customerId/categoriesReturned/occurredAtUtc` để consumer privacy xử lý sau. Không fake audit đã hoàn thành — ghi rõ trong docs/OQ.

### 4.6. Staff inbox API

`5_WebApps/ShopERP/Controllers/PriorityStaffController.cs`, route `/api/v1/priority/staff`, `[Authorize]`:
- `[Authorize(Roles="Owner,Staff")]` cho inbox/actions.
- Tenant từ `tenant_id` claim/`ITenantProvider`; reject nếu empty hoặc khác session tenant.
- `GET /inbox?includeCompleted=false&take=50` → open sessions sắp xếp oldest wait first, sau đó recently completed nếu include. Response không customerId.
- `POST /sessions/{sessionId}/acknowledge`:
  - only open session.
  - nếu chưa ack → set actor.
  - nếu actor cùng người → idempotent success.
  - nếu người khác đã ack → 409 `{errorCode:"ALREADY_ACKNOWLEDGED"}`.
- `POST /sessions/{sessionId}/assign` `{staffUserId}`:
  - Owner assign bất kỳ eligible staff active shift; Staff chỉ được self-assign.
  - không assign user inactive/role không hợp lệ/không ca.
- `POST /sessions/{sessionId}/complete`:
  - actor là Owner, acknowledged staff, hoặc assigned staff.
  - domain `MarkStaffCompleted`/close session + enqueue `PrioritySessionEnded` nếu chưa ended.
  - idempotent repeated same actor.
- Mỗi mutation ghi audit log hệ thống theo pattern hiện có nếu có hook; tối thiểu structured log có correlation, không log PII.

### 4.7. UI page `/priority/inbox`

File đề xuất `5_WebApps/ShopERP/Components/Pages/Priority/PriorityInbox.razor`.

Vì ShopERP là Blazor Server, page được phép inject cùng query/application service server-side thay vì self-HTTP tới controller (tránh lỗi cookie/JWT propagation). Controller vẫn bắt buộc như API boundary cho integration test/tenant isolation và consumer tương lai; cả hai phải đi qua cùng service, không duplicate filtering logic. SignalR ping chỉ là trigger reload — page gọi service/API bảo vệ để lấy data thật.

Bắt buộc UI Platform components có thật: `UI.Platform/Components/Atomic/VanAnCard.razor`, `VanAnButton.razor`, `VanAnAlert.razor`; nếu cần grid dùng `UI.Platform/Components/Data/VanAnDataGrid.razor` + `VanAnColumn`. Không invent `VanADataGrid`/`VanATable`; không custom CSS rời. Nếu cần layout token thì thêm vào UI Platform.

Layout MVP mobile-first:
1. Header: title "Priority Inbox", badge số đang chờ, toggle push.
2. Danh sách cards theo thời gian chờ:
   - greeting line: `{salutation} {displayName}` nếu đủ quyền, else "Khách Priority".
   - method icon QR/định vị/lịch hẹn, elapsed waiting.
   - tier badge nếu được share.
   - preference chips tối đa 5, Constraint hiển thị đầu.
   - trạng thái Acknowledged/Assigned.
3. Actions theo state: Acknowledge, Assign, Complete. Confirm modal cho Complete.
4. Empty state positive: "Chưa có khách Priority đang chờ" — không fake data.
5. SignalR: sau connect lấy realtime token, join group, on ping reload API. Reconnect phải join lại group. Best-effort chime reuse kitchen sound; không TTS PII nếu chưa đủ quyền.
6. Feature flag OFF hoặc user không quyền → không render menu/page content; direct URL trả 403/404 phù hợp.

### 4.8. Menu + sitemap + E2E

- `5_WebApps/ShopERP/Services/ShopErpMenuService.cs`: thêm item trong nhóm Vận hành: "Priority Inbox" `/priority/inbox`, chỉ Owner/Staff và tenant flag Priority ON. Nếu service hiện không expose flag sync, dùng `IShopFeatureSettingsService` injected — T2 rule: thêm mock vào ComponentTestBase cùng commit nếu bUnit `[Inject]`.
- Sitemap thêm entry.
- E2E spec `6_Testing/e2e-tests/priority-inbox.spec.ts` (Gate 4).

### 4.9. Consumers affected / format mới (T5)

Format/event mới:
1. SignalR event `PrioritySessionChanged` — consumers: PriorityInbox page, test hub contract; không consumer legacy nào được phép phụ thuộc payload PII.
2. Web push payload URL `/priority/inbox` — consumer service worker ShopERP; click handler phải mở đúng route.
3. `NotificationCategory.Priority=11` — consumers: Gateway `/notifications` enum serialization, ShopERP `/notifications` filter/display, any string enum converter tests. Scan usage của `BizReg=10`/category mapping.
4. Outbox `PriorityProfileViewed` nếu implement — consumer privacy/PR1C tương lai; document payload trong card.
5. Không thay đổi event `CustomerArrived` hiện có; legacy pages tiếp tục nhận đúng shape cũ.

---

## 5. REGRESSION GUARDS

1. Flag OFF: menu không hiện, API deny, không push/realtime fan-out; existing `/counter/customer-context` và `CustomerArrived` không đổi.
2. Không lộ cross-tenant: tenant A staff không nhận ping/inbox/data tenant B kể cả khi đoán sessionId.
3. Không lộ customer data khi chưa consent: response không chứa preferred/full name/preferences/phone.
4. Consent revoke: sau revoke, enforcement deny → mini-profile rút field; không notification mới chứa data đã thu hồi; open session được close theo consumer PR1B/PR2A integration.
5. `/orderHub` legacy events `OrderCreated/OrderStatusChanged/CustomerArrived` không đổi shape.
6. Notification failure không block check-in/complete.
7. Additive migration only; enum append only.
8. Không hardcode staff/tenant/test user trong production code.
9. UI Platform only; không custom CSS ngoài token/component scoped cần thiết.
10. T2: mọi `[Inject]` mới trong component phải có mock/stub trong ComponentTestBase cùng commit.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

| # | Test |
|---|---|
| T1 | StaffPushSubscription ctor validate staffUserId/endpoint/subscription; hash đúng SHA256 stable |
| T2 | SubscriptionJson encrypted at rest — raw SQLite value không chứa endpoint plaintext; materialization roundtrip được |
| T3 | Unique `(TenantId,StaffUserId,EndpointHash)` race 2 subscribe → 1 row, row update/renew idempotent |
| T4 | Realtime token create/validate đúng tenant+staff; expired/wrong tenant/altered token fail |
| T5 | Hub join priority group only khi token hợp lệ (integration hoặc service-level hub test) |
| T6 | Realtime payload JSON không chứa `customerId`, `fullName`, `phone`, `preferences` |
| T7 | Eligibility: active shift Staff/Owner được chọn; shift đã EndTime loại; inactive user loại; Guard/Masterchef loại |
| T8 | Eligibility tenant isolation: shift/user tenant B không được chọn cho session tenant A |
| T9 | Fanout push 410/404 → deactivate subscription; lỗi network khác không throw |
| T10 | Fanout không có eligible staff → không push nhưng không lỗi; owner notification vẫn được event/subscriber xử lý |
| T11 | Gateway subscriber duplicate eventId → chỉ tạo 1 TenantNotification nhờ ProcessedSyncEvent + Reference idempotency |
| T12 | Owner notification category serialize `Priority` không phá vỡ category cũ 1–10 |
| T13 | Mini-profile không có BasicProfile grant → displayName generic, không full/preferred name |
| T14 | Có BasicProfile + PreferredName hợp lệ → hiển thị đúng salutation+preferred theo `CanDisplayPreferredName` |
| T15 | PreferredName tồn tại nhưng NameSource invalid → không hiển thị preferred; fallback đúng matrix |
| T16 | Preferences không consent → array rỗng; enforcement failure → array rỗng + generic profile |
| T17 | Preferences consent (`Preferences` có trong `allowedCategories` nhưng không có canonical payload) → vẫn đọc local labels đúng quyền; chỉ Confirmed/non-rejected, Constraint xếp trước, tối đa 5 |
| T18 | ContactInfo không grant → không phone field/key trong JSON |
| T19 | VisitHistory không grant → không visitCount/lastVisit keys; request enforcement phải gửi explicit `visitHistoryPurpose=Presence` khi category này được request |
| T20 | API inbox tenant A không đọc session tenant B bằng sessionId đoán được → 404/403 |
| T21 | Inbox ordering: open oldest wait first; completed không lẫn khi includeCompleted=false |
| T22 | Acknowledge lần đầu success, lặp cùng actor idempotent, actor khác → 409 |
| T23 | Assign Owner cho eligible staff success; assign user không ca/inactive/wrong role → 409/400 |
| T24 | Staff thường assign người khác → 403; self-assign hợp lệ nếu eligible |
| T25 | Complete bởi acknowledged/assigned/owner success + session close + outbox end event; actor không liên quan → 403 |
| T26 | Complete repeated same actor idempotent, không duplicate event |
| T27 | Complete sau timeout → 409/410 theo contract, không resurrect session |
| T28 | bUnit inbox render positive-data: seed session + allowed profile → thấy đúng preferred name/tier/constraint chip; không phải chỉ render không lỗi |
| T29 | bUnit enforcement denied → không xuất hiện name/preferences, vẫn có generic card + actions |
| T30 | Regression legacy: `CustomerArrived` handler test hiện có vẫn pass; payload/type không thay đổi |

E2E `priority-inbox.spec.ts`:
- seed/RV customer priority check-in thật → staff login mở `/priority/inbox` thấy card positive-data đúng consent;
- acknowledge → status đổi realtime/poll;
- complete → card ra khỏi open list;
- tenant khác login không thấy session;
- non-priority customer journey không đổi.

---

## 7. RV 5-LAYER (positive-data assert, rule T4)

1. **API:** tạo priority check-in thật trên tenant pilot → `GET /api/v1/priority/staff/inbox` bằng staff đang ca trả đúng 1 session với `displayName` được consent (assert text cụ thể, không chỉ 200).
2. **Static assets:** `/priority/inbox` load không 404; service worker update không stale.
3. **Playwright runtime:** mở inbox, xác nhận không console error; SignalR connected/joined (có thể assert badge refresh sau check-in thứ hai).
4. **UI flow:** acknowledge → assign/complete bằng browser thật; DB assert `AcknowledgedBy` đúng staff test, `EndReason=StaffCompleted`.
5. **Manual/browser:** bật push trên một browser profile thật → check-in mới tạo notification click mở `/priority/inbox`; owner `/notifications` có entry Priority không PII.

STOP ở layer fail đầu tiên.

---

## 8. ROLLBACK PLAN

1. Tắt `Priority_Enabled` → inbox/menu/fanout dừng; session cũ không còn staff action mới.
2. Nếu realtime token/hub lỗi: inbox fallback refresh thủ công; không ảnh hưởng check-in.
3. Nếu push lỗi: set runtime kill-switch (nếu implement config) hoặc deploy rollback; deactivate subscriptions không cần xóa table.
4. DB additive nên rollback app không cần drop table. Chỉ down migration sau khi owner xác nhận.
5. Nếu mini-profile filter sai: khóa API inbox ngay bằng feature flag; không sửa bằng cách che UI vì filtering phải server-side.

---

## 9. DEPENDENCIES & OPEN QUESTIONS

### Hard dependencies
- PR2A session/check-in/events merged.
- PR1B enforcement merged với internal `shared-profile` contract đúng §4.5 (`allowedCategories` + explicit `visitHistoryPurpose`).
- PR1D flags merged.
- VAPID config production sẵn nếu bật push.

### Open questions

| # | Câu hỏi | Đề xuất/card đang chọn | Block? |
|---|---|---|---|
| OQ-1 | Internal access-decision API thuộc PR1B hay PR2B? | **RESOLVED trong verification pass:** thuộc PR1B; PR2B consume `GET /api/internal/priority/shared-profile` với `allowedCategories` + `visitHistoryPurpose=Presence`, không tạo endpoint song song. | Không còn block nếu PR1B implement đúng contract đã cập nhật |
| OQ-2 | ContactInfo có được hiển thị full phone trong mini-profile? | MVP không trả phone trừ khi owner/security chốt; ưu tiên masked hoặc không hiển thị. | Không block |
| OQ-3 | `PriorityProfileViewed` có đủ thay `DataAccessAudit` không? | Không. Nó chỉ là durable hook; PR1C/privacy phải ingest vào audit chuẩn. Cần owner xác nhận release gate. | Có thể block production release, không block coding MVP |
| OQ-4 | Staff push subscription encryption làm debug khó hơn; có chấp nhận không? | Có — endpoint keys là secret; encrypt đúng guard PII/security. | Không |
| OQ-5 | Owner ngoài ca có nên nhận push khẩn? | MVP không — AC-07 nói đúng ca. Owner vẫn có notification center audit trail. | Cần product confirm trước pilot |
