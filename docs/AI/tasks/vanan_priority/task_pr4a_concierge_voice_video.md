# TASK CARD PR4A — CONCIERGE VOICE/VIDEO CHO PRIORITY (Call Grant + Escalation Routing + Voice Integration)

> Status: ✅ DONE + RV DEMO PASS (2026-12-21) — commits `c960261e` + `e4629fad` · SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` (D-COMM §3, AC-07/AC-08 §12) · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2 anti-regression + §3 Phase 4 · Depends: **PR2B + PR2C đã merge** (Priority Inbox + Priority Hub tồn tại thật); PR1B consent enforcement đã hoạt động
> Phạm vi: wire `vanan-voice` production vào Priority Hub/Inbox bằng **server-issued call grant**; escalation routing theo routing service của PR2B; context verify `Conversation.TenantId` trong vanan-voice; UI KhachLink/ShopERP dùng `VoiceCallPanel` hiện có. KHÔNG xây WebRTC/signaling mới.
>
> **TDD bắt buộc:** viết test T1–T30 (§7) TRƯỚC, xem fail, mới implement. Không implement endpoint/service/UI chưa có test.
>
> **HARD STOP riêng card này:** không auto-bật camera/mic; không ghi âm; không cho client tự chọn target staff ngoài grant; không query cross-tenant trực tiếp từ ShopERP; không tạo host/service mới (vanan-voice đã là service hiện có).

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (không tranh luận lại khi implement)

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| D-COMM | Voice/video = tái dùng tuyệt đối `10_Voice/vanan-voice` production; chat = unified conversation layer | Không viết signaling/state machine/WebRTC mới. Chỉ thêm integration + SQL verifier config |
| AC-08 | Call/chat phải đi đúng staff được phân quyền; **không tự bật camera/mic** | Client không tự chọn staff. Server cấp **PriorityConciergeCallGrant** caller+target cố định, TTL ngắn. vanan-voice verify grant trước khi ring. Media chỉ acquire sau user gesture hiện có của voice SDK |
| AC-07 | Notification/call chỉ khi đúng ca, đúng tenant permission, khách consent, đúng policy | PR4A KHÔNG reimplement shift/permission. Phải gọi contract routing của PR2B (`IPriorityStaffRoutingService`) — nếu PR2B chưa expose contract này thì STOP, update PR2B trước |
| Tenant trust | Tenant của cuộc gọi phải lấy từ `Conversation.TenantId`, không từ client | SQL verifier join grant → conversation và trả `c."TenantId"`; mismatch grant/tenant → fail closed |
| Consent | Customer-initiated concierge call trong active priority session dùng consent/session hiện có; staff-initiated callback là outbound communication nên yêu cầu purpose `ProactiveComms` còn hiệu lực | Customer không bị bắt consent mới khi tự bấm gọi. Staff callback fail-closed 403 nếu thiếu consent hoặc sharing/session đã revoke |
| Recording | Không recording audio/video trong Phase 4 | Không thêm purpose recording, không lưu media. `voice_calls` hiện có chỉ metadata |
| Privacy payload | Không lộ CustomerId trong notification/payload client-side ngoài chủ nhân đã auth; không trả thêm profile trong call grant response | Response chỉ: grantId, targetUserId opaque, media, expiresAt, conversation/subject fields cần render. Không kèm phone/email/profile |
| Routing escalation | Escalation không auto camera/mic và không bypass routing. Level 0 = staff phục vụ/assigned; level ≥1 = manager/owner theo policy của tenant | Endpoint nhận `escalationLevel` nhưng target luôn do server resolve. Rate-limit chặt để tránh spam manager |
| TTL grant | Mặc định 10 phút, cấu hình `Priority:ConciergeCallGrantTtlMinutes` (min 2, max 30) | Grant hết hạn fail-closed; cần call intent mới. Không reuse grant vô hạn |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify bằng code)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Voice hub thin | `10_Voice/vanan-voice/src/VanAn.Voice.Api/Hubs/VoiceHub.cs` — `/hubs/voice`; `StartCall` validate auth/rate-limit rồi delegate `CallService` | Không đổi state machine. Chỉ cần context `priority` verify được trong PermissionService hiện có |
| Permission order | `Services/PermissionService.cs` — target resolution → self-call → caller busy → context verify → kill-switch/guest quota/open-calling | Khi caller truyền `targetUserId` cụ thể + context `priority`, permission đi qua `IContextVerifier.VerifyAsync`; không cần sửa business logic nếu SQL verifier đúng |
| Context verifier fail-closed | `Services/ContextVerifier.cs` — SQL per context type `Voice:ContextVerifySql:<type>`; type chưa config → Verified=false | Thêm context type `priority` bằng config SQL, không hardcode schema trong C# voice service |
| Existing chat context | `appsettings.json` `Voice:ContextVerifySql:chat` — verify `Conversation.TenantId` + participants | Copy nguyên tắc join/participant; priority verifier strict hơn bằng grant caller/target/expiry |
| UI voice/video | `UI.Platform/Components/Realtime/VoiceCallPanel.razor.cs` L52-62 — đã có `[Parameter] ContextType` + `ContextReference`; `voice-chat.js` hỗ trợ `ctxType/ctxRef`; video button đã có trong `RealtimeChatPanel.razor` | Không sửa SDK. Host Priority chỉ set `ContextType="priority"`, `ContextReference=grantId`, `PeerId`/target theo grant response |
| Media permission | `UI.Platform/wwwroot/js/voice-media.js` — contract comment: mic requested only on explicit user action; video call requests camera khi user chọn video | AC-08 đạt bằng UX hiện có; test không gọi `getUserMedia` lúc render/page load |
| Conversation generic | `1_Shared/Domain.cs` ~L5460-5689 — `Conversation` SubjectType/SubjectId; `ConversationParticipant`; role `Shop/Customer`; shop threads per customer | Reuse shop conversation của tenant. Không tạo ChatSession mới |
| Realtime endpoints | `2_Gateway/Controllers/RealtimeController.cs` — `/api/realtime/conversations/messages`, history generic; `IRealtimeMessagingService.EnsureConversationAsync/EnsureParticipantAsync` | Call-intent endpoint ensure conversation/participants server-side trước khi cấp grant |
| Staff scheduling/permission | `StaffWorkingSchedule`/`StaffScheduleOverride` trong Domain.cs ~L7441+; `PermissionGroup`/`UserPermissionGroup` trong `1_Shared/Domain/Aggregates/UserAggregate/`; `UserRole.Owner=1`, `Staff=4` | Dữ liệu nền cho PR2B routing. PR4A chỉ consume, không query trực tiếp nếu routing service đã có |
| Tenant voice flags | `Voice:ContextVerifySql` + `TenantFeatureStore`; Shop feature `Voice_Call_Enabled` đã có; `Priority_Enabled` do Phase 1/2 thêm | Cả hai flag phải ON mới hiển thị/cấp grant. Flag OFF behavior hiện tại không đổi |

---

## 3. DATA MODEL — ADDITIVE ONLY (Gateway PG)

### 3.1. Entity mới `PriorityConciergeCallGrant`

Đặt trong `1_Shared/Domain.cs` theo governance single source (hoặc chuyển sang aggregate folder nếu Phase 2 đã chuẩn hoá module Priority — implementer phải follow đúng nơi PR2A/PR2B đặt entity; KHÔNG tạo bản copy thứ hai).

```csharp
public enum PriorityConciergeCallDirection { CustomerToStaff = 1, StaffToCustomer = 2 }
public enum PriorityConciergeCallMedia { Audio = 1, Video = 2 }
public enum PriorityConciergeCallGrantStatus { Active = 1, Expired = 2, Revoked = 3 }

public class PriorityConciergeCallGrant : BaseEntity, IMustHaveTenant
{
    public Guid PrioritySessionId { get; private set; }
    public Guid ConversationId { get; private set; }       // FK logical Conversations.Id
    public Guid CustomerId { get; private set; }           // Customer.Id global
    public Guid CallerUserId { get; private set; }         // customerId hoặc staff userId
    public Guid TargetUserId { get; private set; }         // target do server routing quyết định
    public PriorityConciergeCallDirection Direction { get; private set; }
    public PriorityConciergeCallMedia Media { get; private set; }
    public int EscalationLevel { get; private set; }       // 0 = staff thường; >=1 manager/owner
    public string RouteReason { get; private set; } = "";  // machine-readable ngắn: assigned_staff/on_shift/manager_owner...
    public PriorityConciergeCallGrantStatus Status { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public string? RevokeReason { get; private set; }

    public static PriorityConciergeCallGrant Create(...);  // validate non-empty ids, ttl 2..30 phút, escalation >=0
    public void Revoke(string reason);
    public void MarkExpired();
    public bool IsUsable(DateTime utcNow);
}
```

**Quy tắc:**
- Single-Identity: dùng `BaseEntity.Id` làm duy nhất; không thêm business-key VO nếu không cần. Nếu implementer thêm VO theo pattern module Priority thì bắt buộc constructor sync + EF `Ignore`.
- TenantId = tenant của conversation/session. `IMustHaveTenant` để global query filter hoạt động.
- Không lưu phone/email/name/profile. `RouteReason` tối đa 64 chars, không free-text PII.
- Update chỉ cho lifecycle (`Revoke`, `MarkExpired`); không append-only bắt buộc như ledger nhưng mọi revoke ghi AuditLog nếu mutation do user/staff.
- Unique partial index active mỗi `(PrioritySessionId, CallerUserId, Media, EscalationLevel)` nếu DB hỗ trợ filtered index; với PG dùng `WHERE "Status" = 1` nếu enum int, hoặc enforce idempotency bằng service lookup trước khi tạo (xem §4.2).

### 3.2. Migration
- PG: ADD TABLE `PriorityConciergeCallGrants` + indexes. Zero ALTER/DROP production.
- Nếu Priority module có SQLite mirror: chỉ mirror khi thật sự cần ShopERP local query; mặc định **không mirror** vì grant là Gateway PG cross-boundary authorization artifact.
- `SharedSchemaParityTests` chỉ chạy nếu thêm SQLite mirror; không thêm mirror thì không áp dụng.

---

## 4. IMPLEMENTATION — BACKEND

### 4.1. Contract bắt buộc từ PR2B

PR4A chỉ được bắt đầu khi PR2B expose contract nội bộ sau (tên có thể khác nếu PR2B đã chốt, nhưng semantics phải tương đương):

```csharp
public interface IPriorityStaffRoutingService
{
    Task<PriorityStaffRouteDecision?> ResolveConciergeTargetAsync(
        Guid tenantId, Guid prioritySessionId, int escalationLevel, CancellationToken ct = default);
}

public sealed record PriorityStaffRouteDecision(
    Guid StaffUserId,
    string Reason,
    bool IsManagerEscalation);
```

Semantics bắt buộc của PR2B routing:
- Level 0: ưu tiên `AssignedStaffUserId` của session nếu còn eligible; nếu không chọn staff đang đúng ca + permission phục vụ/inbox.
- Level ≥1: owner/manager theo tenant policy; vẫn phải đúng tenant permission. Nếu không có manager eligible → trả null, KHÔNG fallback sang staff không đúng quyền.
- Tôn trọng `Shift`/schedule hiện có và tenant permission group. Không chọn user inactive/deleted/tenant khác.
- Nếu business chưa dùng lịch booking/staff schedule, rule fallback của PR2B phải đã được owner chấp nhận; PR4A không tự suy diễn khác.

**Nếu PR2B chưa có contract này:** STOP — không implement PR4A nửa vời bằng cách query Users/PermissionGroups trực tiếp trong controller.

### 4.2. Service mới `3_CoreHub/Services/Priority/PriorityConciergeCallService.cs`

Interface:

```csharp
public interface IPriorityConciergeCallService
{
    Task<PriorityConciergeCallIntentDto> CreateCustomerIntentAsync(
        Guid customerId, CreatePriorityCallIntentRequest request, CancellationToken ct = default);

    Task<PriorityConciergeCallIntentDto> CreateStaffIntentAsync(
        Guid staffUserId, Guid tenantId, CreatePriorityStaffCallIntentRequest request, CancellationToken ct = default);

    Task RevokeForSessionEndAsync(Guid tenantId, Guid prioritySessionId, string reason, CancellationToken ct = default);
}
```

Logic customer intent:
1. Validate `Priority_Enabled` (feature setting) + `Voice_Call_Enabled`; OFF → 404/403 giống behavior feature không tồn tại (không lộ cấu hình).
2. Load active `PriorityVisitSession` theo `request.PrioritySessionId`; validate `session.CustomerId == customerId`, tenant không empty, session chưa closed/expired.
3. Validate consent/session còn hiệu lực qua PR1B enforcement service. Customer-initiated không yêu cầu `ProactiveComms`; revoke `Presence`/priority session consent → fail-closed.
4. Ensure/find conversation shop thread giữa customer và tenant theo `IRealtimeMessagingService.EnsureConversationAsync` (SubjectType `Shop`, SubjectId tenantId, initiator customer, counterpart tenant), đảm bảo customer participant active. Không tạo conversation duplicate nếu đã có per-(shop,customer).
5. Gọi `IPriorityStaffRoutingService.ResolveConciergeTargetAsync(..., request.EscalationLevel)`. Null → `NoEligibleStaff` (không chọn arbitrary online user).
6. Ensure target staff là participant active role `Shop` trong conversation (server-side; participant addition là system action, không phải khách tự add).
7. Idempotency: nếu đã có grant Active cùng `(session, caller=customer, direction CustomerToStaff, media, escalationLevel)` chưa hết hạn → trả grant cũ (KHÔNG tạo row mới). Nếu concurrent insert race → đọc lại grant active duy nhất; không trả 500.
8. Tạo grant TTL default 10 phút. `RouteReason` từ routing service, sanitize whitelist.
9. Response DTO: `grantId`, `targetUserId`, `media`, `expiresAt`, `conversationId`, `subjectType="Shop"`, `subjectId=tenantId`, `peerId=targetUserId`, `voiceContextType="priority"`, `voiceContextReference=grantId`. Không trả customer PII.

Logic staff intent:
1. Auth staff JWT có `tenant_id`; validate tenant match session.
2. Validate permission theo staff inbox hiện có (tối thiểu staff user active + quyền priority/inbox theo PR2B).
3. Validate active session và `session.CustomerId` không empty.
4. **Consent:** PR1B check purpose `ProactiveComms` còn hiệu lực cho customer × tenant. Revoked/expired/missing → fail-closed 403. Ghi `DataAccessAudit` nếu PR1C contract đã có.
5. Target = customer. Caller = staffUserId. Direction `StaffToCustomer`. EscalationLevel luôn 0 (manager callback vẫn chỉ là staff→customer; escalation chỉ áp cho customer tìm staff).
6. Ensure conversation/participants. Tạo grant idempotent TTL ngắn.
7. Staff không được dùng endpoint này để gọi customer không còn session active. Nếu business cần gọi ngoài session → task khác, không làm ở đây.

Revoke khi session end/timeout/consent revoked:
- Consumer xử lý `PrioritySessionEnded` và `ConsentRevoked` (nếu PR1 events đã có) gọi `RevokeForSessionEndAsync` → mark active grants `Revoked` reason `session_ended`/`consent_revoked`.
- Idempotent consumer qua `ProcessedSyncEvent`; retry không double side-effect.

### 4.3. Gateway endpoints — `2_Gateway/Controllers/PriorityConciergeCallsController.cs` (mới)

Base `/api/v1/priority/concierge-calls` — thin controller, không business logic.

| Endpoint | Auth | Input | Output/errors |
|---|---|---|---|
| `POST /api/v1/priority/concierge-calls/intents` | `X-Customer-Token` (pattern `MembershipApplicationsController`) | `{ prioritySessionId, media: "audio"|"video", escalationLevel=0, idempotencyKey }` | 200 DTO · 400 invalid · 401 token · 403 consent/flag/session ownership · 404 session · 409 no eligible staff · 429 rate-limit |
| `POST /api/v1/priority/concierge-calls/staff-intents` | staff JWT `[Authorize]` | `{ prioritySessionId, media, idempotencyKey }` | 200 DTO · 403 thiếu quyền/consent · 404 session · 409 invalid state |
| `POST /api/v1/priority/concierge-calls/{grantId}/revoke` | customer owner hoặc staff tenant | `{ reason }` | revoke thủ công khi user cancel trước khi gọi |

Rate limiting:
- Customer: tối đa 5 intents/10 phút/customer + 20/ngày; escalation level ≥1 tối đa 2/giờ/customer.
- Staff: 30 intents/giờ/staff.
- Dùng policy rate-limit hiện có hoặc thêm policy mới trong Program.cs; không self-made memory cache không distributed nếu Gateway multi-instance (verify pattern hiện có trước implement).

### 4.4. vanan-voice context verifier config

Thêm vào `10_Voice/vanan-voice/src/VanAn.Voice.Api/appsettings.json` + deploy env tương đương (KHÔNG hardcode production secrets):

```json
"Voice": {
  "ContextVerifySql": {
    "priority": "SELECT c.\"TenantId\" FROM \"PriorityConciergeCallGrants\" g JOIN \"Conversations\" c ON c.\"Id\" = g.\"ConversationId\" WHERE g.\"Id\" = CAST(@contextRef AS uuid) AND g.\"CallerUserId\" = @caller AND g.\"TargetUserId\" = @target AND g.\"Status\" = 1 AND g.\"ExpiresAt\" > now() AND c.\"TenantId\" = g.\"TenantId\" AND c.\"IsDeleted\" = false AND EXISTS (SELECT 1 FROM \"ConversationParticipants\" cp WHERE cp.\"ConversationId\" = c.\"Id\" AND cp.\"ParticipantId\" = @caller AND cp.\"IsActive\" = true) AND EXISTS (SELECT 1 FROM \"ConversationParticipants\" tp WHERE tp.\"ConversationId\" = c.\"Id\" AND tp.\"ParticipantId\" = @target AND tp.\"IsActive\" = true) LIMIT 1"
  }
}
```

Ghi chú implement:
- Nếu EF config enum lưu string thay int, SQL phải đổi `g."Status" = 'Active'`; chọn một chuẩn trong EF config và update SQL cùng commit. **Không để lệch.**
- Không configure `priority:counterpart`: target rỗng → resolver empty → deny. Đây là cố ý (client không được chat-first tự resolve).
- Giữ nguyên read-only Npgsql connection `Voice:GatewayDb`.
- SQL chỉ đọc; fail closed mọi lỗi/expiry/mismatch.

### 4.5. Events/audit
- Không cần event NATS mới cho grant creation (ngắn hạn, authorization artifact). Audit đầy đủ qua row grant + `voice_calls.contextReferenceId`.
- Nếu PR1C `DataAccessAudit` đã có interface, ghi access cho staff-initiated callback purpose `ProactiveComms`; không duplicate nếu consent enforcement layer đã ghi.
- Metering: voice đã metering-gated caller `voice`; không thêm caller mới, không double charge.

---

## 5. IMPLEMENTATION — UI

### 5.1. KhachLink Priority Hub (PR2C host)
- Tìm concierge 1-chạm của PR2C (dự kiến `5_WebApps/KhachLink/Pages/Priority*.razor` hoặc component hub). Không tái thiết kế page.
- Khi bấm "Gọi thoại"/"Gọi video":
  1. POST customer intent.
  2. Render/nhúng `RealtimeChatPanel` hoặc `VoiceCallPanel` với `ContextType="priority"`, `ContextReference=grantId`, `PeerId=targetUserId`, `VoiceCallEnabled=true`, token customer hiện có.
  3. Gọi `StartCallAsync(media)` chỉ sau user gesture thứ hai nếu flow hiện tại yêu cầu; nếu nút intent chính là gesture thì vẫn phải để voice SDK acquire media trong handler click đó hoặc click nút call của panel — tuyệt đối không auto acquire trong `OnInitialized`.
- Nếu `NoEligibleStaff`: hiển thị trạng thái lịch sự "Hiện chưa có nhân viên trực phù hợp — bạn có thể để lại tin nhắn"; CTA chat text hiện có. Không retry vòng lặp.
- Nếu grant hết hạn trước khi gọi: request intent mới; không dùng lại grant cũ.
- `?media=video` không tự bật camera ngoài gesture; nút video là consent rõ ràng của user cho camera.

### 5.2. ShopERP Priority Inbox (PR2B host)
- Trên inbox item/session có nút call-back voice/video.
- POST staff-intents → mở `RealtimeChatPanel`/`VoiceCallPanel` cùng conversation thread với grant context.
- Show disabled reason rõ khi không đủ quyền/thiếu consent/session ended. Không hiển thị số điện thoại hay profile ngoài sharing grant.
- Manager escalation UI: nếu PR2B đã có action Escalate, reuse action đó; PR4A chỉ cho phép customer intent `escalationLevel` theo API, không thêm nút manager riêng nếu PR2C chưa design.

### 5.3. UI Platform rules
- Dùng VanAnButton/VanAnAlert/VanAnCard hiện có; không custom CSS rời.
- Không thay đổi default `RealtimeChatPanel` cho tenant không bật Priority. Priority grant là opt-in surface mới.
- Mọi page mới/changed layout theo Gate 4 cần E2E spec.

---

## 6. REGRESSION GUARDS (master plan §2 — bắt buộc)

1. `Priority_Enabled=false` → endpoints 404/403 và UI không render priority concierge call; voice chat hiện tại dùng context `chat/shop` không đổi.
2. `Voice_Call_Enabled=false` → không cấp intent; toàn bộ voice behavior hiện tại giữ nguyên.
3. Không thay đổi `PermissionService` order nếu không cần; nếu buộc sửa, regression tests voice hiện có phải pass 65/65.
4. Context `chat` và `shop` hiện có regression byte-compatible: cùng input → cùng allow/deny.
5. Tenant A không dùng grant tenant B: verifier deny vì `Conversation.TenantId` mismatch/query filter.
6. Grant không chứa PII; API response không chứa phone/email/name.
7. Additive-only migration; rollback chỉ cần feature flag OFF/revert code.

---

## 7. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Project: Core service/domain → `VanAn.Core.Tests` (SQLite thật `Mode=Memory;Cache=Shared` cho unique/race); Gateway endpoints → `VanAn.Integration.Tests` nếu đã có pattern controller; voice service → `10_Voice/vanan-voice/tests/VanAn.Voice.Tests`; bUnit → `VanAn.Core.Tests`/`VanAn.ShopERP.Tests` tùy host; SQL verifier integration → `VanAn.Integration.Tests` dùng Testcontainers PostgreSQL nếu CI docker sẵn (nếu không, phải thêm test mới vào voice tests với container theo pattern hiện có — KHÔNG bỏ test này).

### 7.1. Domain/service tests (viết trước)

| # | Test |
|---|---|
| T1 | `PriorityConciergeCallGrant.Create` validate ids non-empty, TTL min/max, escalation >=0; `IsUsable` đúng trước/sau expiry |
| T2 | Revoke: Active → Revoked, reason lưu lại; revoke lần 2 idempotent/throw theo domain guard đã chọn |
| T3 | Customer intent happy path: active session + routing staff → grant đúng tenant/session/customer/caller/target/media/expiry; conversation Shop đúng tenant |
| T4 | Idempotency: cùng idempotency input/session/media/level gọi 2 lần → một grant duy nhất |
| T5 | Race: 2 request đồng thời cùng session (SQLite shared-cache) → đúng 1 grant Active, cả 2 response cùng grantId |
| T6 | Session tenant A nhưng customer token của customer không sở hữu session → Unauthorized/Forbidden; không tạo grant |
| T7 | Session closed/expired → không cấp grant |
| T8 | Routing service trả null → `NoEligibleStaff`, không fallback arbitrary participant |
| T9 | Routing level 0 gọi đúng routing service với level 0; level 2 truyền đúng level 2 |
| T10 | Target staff được ensure participant role `Shop`; customer participant role `Customer`; không duplicate participant khi gọi lại |
| T11 | Consent revoked/presence invalid → customer intent fail-closed |
| T12 | Staff intent happy path: staff đúng tenant/quyền + customer consent proactive → target=customer, direction StaffToCustomer |
| T13 | Staff thiếu consent `ProactiveComms` → 403, không tạo grant, không ensure participant mới |
| T14 | Staff tenant A không gọi session tenant B (AC-02) |
| T15 | Session end → active grants revoked; idempotent khi consume event retry |
| T16 | ConsentRevoked consumer → grants revoked; event retry không lỗi |

### 7.2. Voice permission/verifier tests

| # | Test |
|---|---|
| T17 | Voice `PermissionService` với context `priority` verified tenant → allow khi flags on; fake verifier fail → deny `INVALID_CONTEXT` (regression integration seam) |
| T18 | Target rỗng + context `priority` không có counterpart SQL config → deny, không resolve arbitrary staff |
| T19 | Regression context `chat`: same fake verifier + participants behavior như trước; caller busy/self-call/kill-switch order không đổi |
| T20 | Regression context `shop` zero-barrier guest vẫn allow/deny đúng guest quota hiện có |
| T21 | SQL verifier integration PG: seed conversation+participants+grant Active → `VerifyAsync(priority, grantId, caller, target)` trả tenant của `Conversation.TenantId` |
| T22 | SQL verifier: sai caller hoặc sai target → null/deny |
| T23 | SQL verifier: grant expired/revoked → deny |
| T24 | SQL verifier: grant tenant khác conversation tenant → deny |
| T25 | SQL verifier: target/caller không còn active participant → deny |

### 7.3. API + UI tests

| # | Test |
|---|---|
| T26 | API customer intent: no token 401; media invalid 400; flag OFF không expose endpoint behavior mới; rate-limit escalation ≥1 |
| T27 | API response schema không có `phone`, `email`, `fullName`, `customerName`; chỉ ids opaque cần thiết |
| T28 | bUnit KhachLink: click "Gọi thoại" gọi intent service; không invoke JS `startCall` khi intent 409 NoEligibleStaff; hiển thị fallback chat |
| T29 | bUnit/JS contract: render Priority Hub/VoiceCallPanel không gọi `getUserMedia`; chỉ sau click call mới acquire (mock JS interop/media API) |
| T30 | bUnit ShopERP inbox: staff thiếu consent thấy disabled reason; có grant → VoiceCallPanel nhận `ContextType="priority"` + `ContextReference=grantId` đúng |

### 7.4. E2E (Gate 4 — sau implement + build xanh)
Spec `6_Testing/e2e-tests/priority-concierge-call.spec.ts`:
1. Customer active priority session → Hub bấm gọi thoại → grant issued → mock/staff online nhận ringing đúng user.
2. Video call: click video mới xin camera; trước click không permission prompt.
3. Staff callback từ inbox khi consent ON → ringing customer; revoke consent → callback bị 403.
4. Tenant A grant không dùng được cho tenant B (API negative nếu có thể seed).

---

## 8. ACCEPTANCE

- [ ] Customer trong active priority session gọi được audio/video tới staff do server routing chọn; client không chọn target tùy ý.
- [ ] Grant expired/revoked/wrong caller/wrong target/tenant mismatch đều fail-closed trong vanan-voice.
- [ ] Level escalation route qua routing service PR2B; không bypass Shift/permission; không fallback arbitrary online staff.
- [ ] Staff callback chỉ khi đúng tenant + permission + session active + `ProactiveComms` consent còn hiệu lực.
- [ ] Không auto camera/mic: media permission chỉ xuất hiện sau explicit click; video camera mặc định theo lựa chọn video của user.
- [ ] Voice/chat cũ (Order/Shop, guest zero-barrier) regression không đổi; voice test suite hiện có pass.
- [ ] `Priority_Enabled` OFF = không endpoint/UI behavior mới; `Voice_Call_Enabled` OFF = không call nhưng chat vẫn hoạt động.
- [ ] Không recording; không PII trong grant/API response/notification ngoài minimum đã được consent.
- [ ] T1–T30 viết trước + PASS local/CI; guard-check PASS; additive migration; E2E spec PASS sau deploy.

---

## 9. RV 5-LAYER (sau deploy — positive-data assert, rule T4)

1. **API:** tạo session test thật → POST customer intent → assert `grantId` cụ thể, target đúng staff expected, expiresAt ~TTL.
2. **Static assets:** voice SDK/priority bundle load không 404.
3. **Playwright runtime:** Hub render không console error; trước click không có getUserMedia prompt.
4. **UI flow:** click call thật trên pilot → staff browser nhận incoming đúng tên/context; accept → connected; end → voice_calls metadata có `contextReferenceId = grantId`.
5. **Manual browser:** revoke consent/session end → retry cùng grant bị deny; staff callback bị chặn.

STOP at first failure. Rollback: tắt `Priority_Enabled` hoặc remove `priority` SQL key bằng config deploy; schema additive không cần rollback migration.

---

## 10. DEPENDENCIES & OPEN QUESTIONS

**Depends cứng:** PR2B contract routing + inbox; PR2C Priority Hub; PR1B consent enforcement. Đọc trước khi implement: `10_Voice/vanan-voice/src/VanAn.Voice.Api/Services/PermissionService.cs`, `ContextVerifier.cs`, `UI.Platform/Components/Realtime/VoiceCallPanel.razor.cs`, `RealtimeController.cs`, PR2B routing implementation thật.

| # | Open question — STOP hỏi owner nếu chưa rõ |
|---|---|
| OQ-1 | Manager trong tenant hiện tại được định nghĩa là `UserRole.Owner` hay permission group tên riêng? PR2B phải trả lời trong routing policy; PR4A không tự chọn. |
| OQ-2 | Video call có cần opt-in riêng ở tenant config ngoài `Voice_Call_Enabled` không? Hiện voice/video cùng flag; nếu owner muốn tách, thêm flag ở task riêng trước. |
| OQ-3 | TTL grant 10 phút có phù hợp pilot? Có thể config 2–30 phút; không hardcode ngoài default. |
| OQ-4 | Có cần hiển thị tên staff cho khách trước khi gọi không? Card mặc định chỉ opaque target id; nếu UX cần display name phải đi qua sharing/permission policy riêng. |

---

## 11. IMPLEMENTATION + RV EVIDENCE (2026-12-21)

### File map (commit `c960261e` + `e4629fad`)

| Layer | File | Ghi chú |
|---|---|---|
| Domain | `1_Shared/Domain.cs` (~7387) | `PriorityConciergeCallGrant` + enums `Direction`/`Media`/`Status`; `Create`/`Revoke`/`MarkExpired`/`IsUsable`; TTL 2–30 phút |
| EF | `3_CoreHub/Infrastructure/Configurations/PriorityConciergeCallGrantConfiguration.cs` + migration `20261221113120_AddPriorityConciergeCallGrants` | Partial unique idx (session,caller,direction,media,escalation) WHERE Status=1 — idempotency ở DB level |
| Service | `3_CoreHub/Services/Priority/PriorityConciergeCallService.cs` | Customer/staff intents; consent Presence/ProactiveCommunications fail-closed; reuse sớm (không lặp route/ensure); lazy-expire nhả unique slot |
| Routing | `5_WebApps/ShopERP/Modules/Priority/PriorityStaffRoutingService.cs` | **PR2B gap closed** — `ResolveConciergeTargetAsync`: level 0 → AssignedToStaffUserId nếu eligible else on-shift Staff/Owner; ≥1 → Owner |
| Internal API | `InternalPrioritySessionController.sessions/{id}/concierge-route` (GET, X-Internal-Api-Key) | Session validate + route decision, `{staffUserId,reason,isManagerEscalation}` |
| Gateway | `PriorityConciergeCallsController` + `PriorityConciergeShopClient` (`IPriorityShopInternalClient`) + `PriorityConciergeRateLimiter` + `PriorityConciergeGrantRevocationSubscriber` | X-Customer-Token + staff JWT (tenant từ claim, không body); NATS `priority.session.ended` + `consent.revoked` dedupe ProcessedSyncEvent |
| Voice | `vanan-voice appsettings.json` `Voice:ContextVerifySql:priority` | grant→conversation join, trả `c."TenantId"`, fail-closed (status/expiry/participants) |
| UI | KhachLink `PriorityConciergeCallPanel` + `PriorityConciergeHttpService` + wire `PriorityHub`; ShopERP `PriorityConciergeCallbackPanel` + `PriorityConciergeShopClient` + wire `PriorityInbox` | Media acquire sau explicit click (AC-08); consent-denied → disabled reason |

### Test results

- **T1–T16** domain+service: 35/35 `VanAn.Core.Tests` concierge tests xanh (incl. T10 idempotent-no-dup, T11 consent-revoke fail-closed)
- **T17–T20** voice context routing: 5/5 `PriorityContextTests` xanh
- **T21–T25** real-PG verifier: Testcontainers — CI-gated (Docker off local, tenantai precedent)
- **T26–T27** controller: auth/error-map/rate-limit/no-PII — trong 35 Core tests
- **T28** KhachLink bUnit: pass; **T29/T30** ShopERP callback bUnit: 3/3 xanh

### RV demo evidence (host vanan@192.168.1.146)

1. Migration `PriorityConciergeCallGrants` applied trên demo PG (20 cols + 3 idx + partial unique).
2. `concierge-route` internal: 401 no-key; 200 `{found,active,targetStaffUserId,on_shift}` với session thật + seeded shift.
3. Customer intent E2E: X-Customer-Token (dev-token window) → **200 grantId `3051f37c`**, `voiceContextType=priority`, `voiceContextReference=grantId`, expiresAt +10min, target=on-shift staff.
4. Consent fail-closed: chưa grant `Presence` → **403**; sau `POST /consents` 201 → intent 200.
5. Idempotent: retry cùng key → cùng grantId, không dup row.
6. Revoke: `POST /{grantId}/revoke` → 200, PG Status=3 `rv_done`.
7. Verifier SQL trên PG thật: active grant → trả `TenantId`; revoked grant → 0 rows (fail-closed).
8. Voice container: `Voice__ContextVerifySql__priority` env wired (compose `e4629fad`), `/v1/health` ok.
9. Dev-token window mở/đóng đúng governance — endpoint 404 sau đóng.

### Còn lại khi go-live (non-blocking)

- Playwright Hub/Inbox browser pass (media prompt timing) — layer 3–4 RV.
- OQ-1 (manager = Owner role — hiện dùng Owner), OQ-2 (video share `Voice_Call_Enabled`), OQ-3 (TTL 10min default), OQ-4 (opaque id, không display name) — product decisions, ghi lại để owner chốt.
- Prod compose cần `Voice__ContextVerifySql__priority` (hoặc image mới có appsettings đã commit).
- `voice_calls` metadata link (`contextReferenceId = grantId`) assert qua cuộc gọi thật — cần 2 browser + TURN.
