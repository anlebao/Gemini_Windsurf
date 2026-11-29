# TASK CARD: I4 — Conversation-to-Action (action attribution từ thread)

> Created: 2026-11-29 · Status: **DONE 2026-11-29 — RV 12/12 PASS prod** (`4123c9ca`) (6/6 Q duyệt; intent routing tách card riêng I4.5 theo phương án B) · Master plan §3 row I4
> · Depends: I1 ✅ (inbox + thread UI), I3 ✅ (handoff + participant patterns)
> KPI chủ: **Conversation-to-Transaction Rate** + **Resolution Rate proxy**
> (`conversation.action` event — spec đã có ở `i0_kpi_mapping.md` §service-codes).
> Inputs bắt buộc đọc trước khi implement: `i0_kpi_mapping.md` ·
> `i0_threat_model.md` (T-I2 participant check, T-I5 rate-limit đã có).

## Mục tiêu

Một conversation ngày nay "chết" ở text — không có gì ghi nhận nó đã SINH RA
hành động kinh tế (đặt lịch, đơn hàng). I4 thêm **attribution link** có thể
query được + **entry point trong thread** để biến chat thành action, và KPI
event để đo được conversion.

Master plan ghi "qua subject Ticket/JobApplication/Custom (P2 đã reserve)" —
nhưng **thực tế chưa có Ticket/JobApplication entity nào trong Domain**
(`RealtimeSubjectType` chỉ reserve enum values 4/5/6). Vậy v1 lấy spine rẻ
nhất: action = **Booking** (flow `/api/public/booking/*` + KL `/booking/*`
đã live đầy đủ) được tạo TỪ một Shop conversation, ghi link ngược lại.

## Quyết định — ĐÃ CHỐT 6/6 (user duyệt 2026-11-29)

| # | Câu hỏi | Quyết định |
|---|---|---|
| Q-I4-1 | `ConversationActionLink` entity mới (Gate 5) — `(TenantId, ConversationId, ActionType, ActionRef, CreatedByParticipantId, CreatedAtUtc)` + PG migration | ✅ DUYỆT — link entity riêng (ExternalRef đã bị `ai-session:` chiếm first-wins) |
| Q-I4-2 | v1 action type = **Booking only** | ✅ — `ActionType` string-const allowlist (`booking`, `order`, `ticket`, `job_application`, `custom`) để mở rộng sau |
| Q-I4-3 | System message auto-post vào thread | ✅ — content **server-format**, KHÔNG cho client tự format (chặn spoof) |
| Q-I4-4 | Verify `actionRef` trước khi link | ✅ verify-exists: `booking` → `Booking.PublicBookingCode` thuộc conv tenant → 404 |
| Q-I4-5 | Subject-scoped threads (Ticket/JobApplication/Custom) | ✅ DEFER — entities chưa tồn tại |
| Q-I4-6 | Staff-side action creation | ✅ DEFER v1 |

**Quyết định bổ sung:** intent routing (capability flags + offering search + heuristic classify + chips 2-flow) tách **card I4.5 riêng** — phương án B user chọn 2026-11-29.

## Scope IN

### ① Link entity + migration (Gate 5)

```
ConversationActionLink : BaseEntity
  ConversationId          Guid      — conv nguồn
  ActionType              string    — "booking" (v1 allowlist duy nhất)
  ActionRef               string    — ≤128, booking PublicBookingCode
  ActionLabel             string?   — ≤200, display phụ (VD offering name)
  CreatedByParticipantId  Guid      — deviceId/customerId của người tạo
  CreatedAtUtc            DateTime
```

- Unique `(ConversationId, ActionType, ActionRef)` → dedupe idempotent
  (retry/double-submit trả về link cũ, không dup).
- Index `ConversationId` cho thread fetch nếu sau này cần.
- EF config + PG migration (ShopERP SQLite ignore — không cần SQLite mig).

### ② Endpoint (RealtimeController, kế thừa `realtime-public` rate-limit)

- **`POST /api/realtime/conversations/{id}/actions`**
  - Identity resolve như `SendMessage` (customer-token/device-id/staff).
  - **Participant check** (T-I2): caller phải là party của conv —
    customer-pair match hoặc active `ConversationParticipant` row (guest).
    Non-party → 404 (không lộ existence).
  - Validate `actionType` ∈ allowlist v1 (`booking`), `actionRef` ≤128
    charset `[a-zA-Z0-9\-_]` (pattern `IsValidAiSessionId`).
  - Verify-exists (Q-I4-4): booking lookup theo `PublicBookingCode` +
    `conv.TenantId` → 404 nếu không thuộc tenant.
  - Create link (unique-violation → đọc link cũ trả 200 idempotent).
  - Fire `conversation.action` MeterOnly `{actionType, subjectType}` —
    metering theo pattern `conversation.started` (fire-and-forget, không
    chặn response).
  - Auto-post system message (Q-I4-3) sender = creator identity → thread
    cập nhật cho cả hai phía qua SignalR path sẵn có.
  - Response `{linkId, actionType, actionRef, created (bool)}`.
- **GET actions list: KHÔNG làm v1** — system message đã là record hữu
  hình; thêm khi có consumer thật.

### ③ Client — KhachLink

- `/inbox/{id}` thread (conv `SubjectType=Shop` + shop booking-enabled):
  nút "📅 Đặt lịch hẹn" → booking flow hiện có với `?conv={conversationId}`
  · `BookingFlowState.SourceConversationId` (field mới, session-scoped).
- `BookingConfirm` sau `CreateBookingAsync` success →
  `POST .../conversations/{SourceConversationId}/actions`
  `{actionType:"booking", actionRef:PublicBookingCode}` — fail-open (booking
  vẫn thành công dù link lỗi; log warn).
- Booking-enabled check: thread page query `api/public/booking/entry?tenantId=`
  (endpoint có sẵn) → ẩn nút nếu `Enabled=false` — không hardcode.

### ④ Staff side (ShopERP ShopInbox)

- System message render tự động trong thread hiện có — **zero UI work**.
- KHÔNG staff action-creation v1 (Q-I4-6 defer).

## Scope OUT (ghi rõ để chống creep)

- Ticket/JobApplication/Custom **subject resolvers + entities** — wave riêng.
- AI/concierge intent → booking chip (concierge trả store card đã có —
  booking entry chip trên card = v1.1 rẻ, làm sau).
- Action-card rich UI trong thread (system message đủ v1).
- Order action link (order-subject thread đã là action surface sẵn).
- GET actions endpoint + thread action-list UI.

## Implementation steps

- **I4a** — Domain `ConversationActionLink` + EF config + PG migration (Q-I4-1).
- **I4b** — `POST /conversations/{id}/actions`: participant check + validate
  + booking verify-exists + dedupe + `conversation.action` MeterOnly +
  system message. Request DTO `{actionType, actionRef, label?}`.
- **I4c** — KL: `RealtimeChatHttpClient`/`ChatClient` + thread action button
  (booking-enabled check) + `BookingFlowState.SourceConversationId` +
  post-link sau create success (fail-open).
- **I4d** — ShopInbox verify system message render OK (không sửa UI).
- **I4e** — TDD tests (`ConversationActionI4Tests`): domain rules ·
  participant 404 · verify-exists 404 · dedupe idempotent · metering event ·
  system message posted.
- **I4f** — build + guard + commit + CD + RV script
  (`conversation-action-i4-rv.mjs`): real booking → link → system message
  thấy ở cả my-inbox preview + staff inbox; non-party → 404; fake ref → 404;
  repeat → idempotent.

## Acceptance

- Guest đặt lịch từ thread → link + system message + `conversation.action`
  event — đo được "conv này sinh booking" bằng 1 SQL join.
- Non-participant không link được (T-I2). Fake booking ref bị từ chối (KPI
  sạch). Retry idempotent (không dup link/message? — message dup chấp nhận
  nếu link đã tồn tại: trả `created=false`, KHÔNG post message lần 2).
- Resolution/Transaction KPI queryable: `ConversationActionLink` join
  `Conversations` group by actionType.

## Risks

- **R-I4-1 anonymous attribution gap**: booking public-token anonymous →
  "belongs to creator" không verify được chặt; verify-exists+tenant là mức
  v1 (ghi backlog L0→L1 identity).
- **R-I4-2 message spam qua link**: participant spam tạo link → dedupe theo
  (conv,type,ref) + `realtime-public` 60rpm đã cap; system message chỉ post
  trên `created=true`.
- **R-I4-3 UI drift**: nút "Đặt lịch" trong thread phải ẩn khi shop không
  bật booking — check `entry` endpoint, không hardcode tenant list.
