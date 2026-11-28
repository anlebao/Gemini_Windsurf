# I0 Deliverable 4 — KPI Mapping lên Metering/DB hiện có

> Audit date: 2026-11-28 · Mục tiêu: mỗi KPI có "đo bằng gì / cần thêm gì".

## Infra đo đã có (verified)

- `MeteringUsageRecord.MetadataJson` — đã mang `{channel, sessionRef=sha256(sessionId)[:16]}` cho AI chat (W2a `8cefb48a`).
- `MeteringClient` service codes: `ai.chat.message` (Deny) · `ai.chat.degraded` · `ai.embedding.batch` (MeterOnly) — `9_TenantAI/.../MeteringClient.cs` L12-13.
- `AiChatChannels` allowlist: `ai_link, khachlink_storefront, website_widget, extension, android` — `PublicTenantAiController.cs` L291-294.
- `Message` {ConversationId, SenderId, SentAt, IsRead} + `Conversation` {SubjectType, SubjectId, TenantId, CustomerId} + `ConversationParticipant` {ParticipantId, RoleCode, JoinedAt, IsActive} — đủ để đo funnel hội thoại bằng SQL thuần.
- Notification hook 1 chiều: customer→shop → `TenantNotification` Chat category (`RealtimeMessagingService.cs` L161-190).

## KPI → mapping

| KPI | Định nghĩa đo | Đo được NGAY? | Cần thêm |
|---|---|---|---|
| **Conversation Initiation Rate** | % entry session có ≥1 `Conversation` mới (hoặc AI message đầu) | 🟡 gần — `Conversation.CreatedAt` có; "entry session" denominator cần định nghĩa (visit tracking chưa có chuẩn) | event `conversation.started` MeterOnly với `{channel, subjectType}` + visit/session id convention |
| **Human Connection Rate** | % conversation có ≥1 message từ participant role Shop/Staff/Shipper | ✅ — `Messages JOIN ConversationParticipants (RoleCode=Shop)` | không — query SQL |
| **Conversation Resolution Rate** | % nhu cầu được giải quyết | ❌ — không có "resolved" marker | proxy chọn ở I4: `action_taken` event (order/booking/task created từ conversation context) + optional resolve flag |
| **Conversation-to-Transaction Rate** | % conversation → Order/Booking/Task | 🟡 — link gián tiếp: Order cùng (CustomerId, TenantId) sau conversation | `Conversation.ExternalRef`/attribution hoặc action-link event khi action xảy ra từ thread (I4) |
| **Repeat Interaction Rate** | % participant có ≥2 conversation (hoặc ≥2 active days) trong N ngày | ✅ — `ConversationParticipant.JoinedAt` + messages per participant | không — query SQL |
| **Median First Response Time** | min(SentAt của tin khác-sender đầu tiên) − SentAt tin đầu | ✅ — `Messages` per conversation | không — query SQL (tách AI vs human: AI response ~instant từ vanan-ai nếu cần) |
| **Meaningful Interactions/User** | messages ≥2 chiều trong ≥1 conversation + không đếm spam | 🟡 — đếm được 2-chiều qua distinct SenderId/conversation | chống vanity: cap/thread, loại tin <3 ký tự? — rule trong query, không cần event mới |

## Service codes đề xuất thêm (MeterOnly — không Deny)

| Code | Phát khi | Metadata |
|---|---|---|
| `conversation.started` | ensure conversation mới (mọi subject) | `{channel, subjectType, surface}` |
| `conversation.handoff` | AI→human bridge (I3) | `{channel, sessionRef}` |
| `conversation.action` | action từ thread (I4 — order/booking/task) | `{actionType, subjectType}` |
| `concierge.chat` | concierge cross-tenant (I3) | `{channel: khachlink_home|directory_concierge}` |

Ghi chú: service codes mới cần seed rate-card `MeterOnly` (không enforce deny
cho events quan sát — chỉ `concierge.chat` cân nhắc quota riêng, xem T-I7).

## KPI baseline ngay được (SQL — không cần code mới)

- Human Connection Rate, Repeat Interaction Rate, First Response Time hiện tại
  trên prod: query `Messages`/`ConversationParticipants` trên Gateway PG —
  nên chạy baseline **trước I1** để có số so sánh sau deploy (ghi vào RV plan I1).

## Risk lớn nhất của KPI plan

Denominator của Initiation Rate: "user bắt đầu hội thoại" cần khái niệm visit/
session nhất quán giữa 4 KL instances + Directory. Đề xuất: dùng `deviceId`
(window thời gian) làm proxy đến khi có analytics riêng — ghi asumption vào
dashboard query, KHÔNG build tracking system mới trong plan này.
