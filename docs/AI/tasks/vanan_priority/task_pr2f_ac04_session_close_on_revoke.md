# TASK CARD PR2F — AC-04 SESSION CLOSE ON REVOKE / MODE-OFF

> Status: ✅ DONE — tests xanh (8/8 subscriber + 3/3 service), **RV demo host 2026-12-20 **: opt-in+check-in→Active → mode off→~13s Cancelled/PriorityModeOff → mode on+check-in→ Active → opt-out→~9s Cancelled/ConsentRevoked → gateway check-in→403 `priority_checkin_denied` → 3× PrioritySessionEnded outbox published+processed (code  `686867df`， `cca69e84` artifact ) · SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` **AC-04** ("revoke → API deny + cache invalidate + **session đóng** + không notification mới" — release gate bắt buộc) + §7.3 ("tắt Priority Mode → session đóng ngay") · Master plan Phase 2 · Depends: PR1A (ConsentRevoked event), PR2A (`PriorityVisitSession` + `PrioritySessionEndReason.ConsentRevoked=4`/`PriorityModeOff=3` đã có sẵn trong enum — thiết kế đã dự kiến, chỉ thiếu wiring)

## 1. GAP — evidence đã verify

`PriorityVisitSession` (ShopERP SQLite) hiện KHÔNG bị đóng khi:
1. Customer **opt-out** (`OptOutAsync` revokes consents+grants nhưng không đụng session) — session Active sống tới 240min timeout.
2. Customer **tắt Priority Mode** (`SetModeAsync(false)` — không enqueue event nào).
3. Customer **revoke consent `Presence`** (`ConsentRevoked` event phát trên `vanan.cloud.consent.revoked` nhưng ShopERP không subscribe).

Domain đã sẵn sàng: `PrioritySessionEndReason.ConsentRevoked=4`, `PriorityModeOff=3`, `session.Cancel(utcNow, reason)` → status `Cancelled` + clear `OpenSessionKey`. Chỉ thiếu trigger wiring.

## 2. DESIGN (additive only)

### 2.1. Event mới — Gateway PG outbox
- `EventTypes.PriorityModeOff = "PriorityModeOff"` (additive constant, không rename/reorder).
- `PriorityOnboardingService.SetModeAsync(enabled=false)` → enqueue outbox event `{customerId, tenantId, occurredAtUtc}` — subject `vanan.cloud.priority.mode.off`. Mode ON không enqueue.
- Opt-out: KHÔNG cần event mới — `OptOutAsync` đã revoke `Presence` → `ConsentRevoked` event sẵn có cover. (Edge: customer opt-out chưa từng grant Presence → không có event → nhưng cũng không thể có session vì check-in yêu cầu Presence.)

### 2.2. ShopERP subscriber mới — `PrioritySessionEndSubscriber` (BackgroundService)
Pattern: copy `LoyaltySyncSubscriber` (NATS connection config keys, degraded-mode log, `IBackgroundServiceToggleService`).

Subscriptions:
| Subject | Điều kiện | Action |
|---|---|---|
| `vanan.cloud.consent.revoked` | `purpose == "Presence"` | End sessions của customer. `scopeTenantId != null` → chỉ tenant đó; `null` (global) → mọi tenant trên shop instance |
| `vanan.cloud.priority.mode.off` | luôn | End mọi active session của customer (mode là global flag) |

Action chi tiết: load `PriorityVisitSessions` open (`IsOpen()`) của customer → `session.Cancel(now, ConsentRevoked|PriorityModeOff)` → save → enqueue `PrioritySessionEnded` outbox event (reuse pattern PR2A) → SignalR inbox refresh nếu có hook sẵn (optional, kiểm tra PriorityNotificationHub có method phù hợp).

### 2.3. Idempotent / fail-safe
- Không có session open → no-op, ACK event.
- Session đã closed → skip.
- Duplicate event delivery → no-op.
- Payload malformed → log + ACK (không retry loop), cùng semantics invalidation subscriber hiện có.
- NATS down → degraded log; TTL timeout worker vẫn là fallback cuối (không mất safety net).

## 3. TESTS (TDD — viết trước)

| # | Test |
|---|---|
| T1 | `consent.revoked` Presence + session open → Cancelled/ConsentRevoked + OpenSessionKey cleared + `PrioritySessionEnded` enqueued |
| T2 | `consent.revoked` purpose khác (ProfileSharing) → session KHÔNG bị đóng |
| T3 | `consent.revoked` scopeTenantId=X → chỉ session tenant X đóng; (nếu có session tenant khác — giữ) |
| T4 | `priority.mode.off` → session Cancelled/PriorityModeOff |
| T5 | Không session open → no-op ACK, không exception |
| T6 | Duplicate event → xử lý 1 lần, lần 2 no-op |
| T7 | Malformed payload → ACK + log, không retry |
| T8 | `SetModeAsync(false)` → outbox `PriorityModeOff` row enqueue đúng payload (unit test service) |
| T9 | `SetModeAsync(true)` → KHÔNG enqueue event |
| T10 | `OptOutAsync` → ConsentRevoked(Presence) đã enqueue (regression — event sẵn có) |
| T11 | Session closed → `GetActiveAsync` trả null sau event (end-to-end service level) |

## 4. RV plan (prod, tenant pilot a5b6c7d8)

1. Customer RV (`a515ecf2` hoặc mint mới) opt-in + check-in → session Active.
2. `POST /api/v1/priority/mode {enabled:false}` → trong ~60s session → `Cancelled/PriorityModeOff` (query SQLite + `GET /sessions/active` → null).
3. Check-in lại (mode ON lại + consent còn) → session mới Active.
4. `POST /api/v1/priority/opt-out` → session → `Cancelled/ConsentRevoked`; `GET /sessions/active` → null; check-in tiếp → 403 (eligibility deny — regression AC-04 đầy đủ).
5. Outbox `PrioritySessionEnded` processed ×2.
6. Cleanup: re-opt-in hoặc để customer opted-out; gỡ dev-token secret theo rule.

## 5. GUARDS

- Additive only: 1 enum constant + 1 subscriber + enqueue call; KHÔNG đổi signature public API.
- Sessions đang Acknowledged/Assigned cũng phải đóng (`IsOpen()` covers các trạng thái mở).
- Không đụng Domain.cs ngoài `EventTypes` constant (đã có sẵn file OutboxMessage.cs pattern).
- Privacy: subscriber log KHÔNG ghi PII — chỉ customerId/sessionId.
