# I0 Deliverable 2 — Seam Decision: AI ↔ Human Conversation

> Audit date: 2026-11-28 · **RECOMMENDATION: Option B — Bridge (link, không mirror)**

## 1. Verified facts

| Fact | Evidence |
|---|---|
| AI chat = **service riêng, PG riêng** (vanan-ai) — `ConversationSession`{TenantId, **SessionId (client-supplied string)**, Channel, MetaJson} + `ConversationMessage`{role, intent, productRefs, confidence, refused, 90d `ExpiresAtUtc`} | `9_TenantAI/.../ConversationSession.cs` · `ConversationMessage.cs` |
| **AI session KHÔNG có identity người dùng** — không CustomerId/DeviceId/participant nào. SessionId là chuỗi client tự sinh (localStorage). | `ConversationSession.cs` L7-16 — fields không có identity |
| Human chat = `Conversation`/`ConversationParticipant`/`Message` trên Gateway PG — participant = CustomerId **hoặc guest DeviceId** (`EnsureParticipantAsync` nhận cả Device identity) | `RealtimeController.cs` L105-108 · `RealtimeMessagingService.cs` |
| Handoff hiện tại = **UI mode switch thuần**: `AiChatWidget` kiểm tra `HumanHandoffAvailable` → `_mode = WidgetMode.Human` → mount `HumanContent` fragment (RealtimeChatPanel) bên trong widget. **AI `sessionId` KHÔNG được truyền/link xuống human conversation ở bất kỳ đâu.** | `AiChatWidget.razor` L59,384-430 |
| Staff xem AI history được: vanan-ai có sẵn `GET /v1/chat/sessions/{sid}/messages` (public-chat scope, đã deploy P4) | project_state P4 · `ChatOrchestrator` |
| AI messages expire 90d; human `Message` không expire | `ConversationMessage.cs` L32 |

## 2. Option analysis

### Option A — Federation (query 2 nguồn, merge theo "customer")

Inbox = `ConversationParticipants WHERE ParticipantId=me` (Gateway) **+**
`ConversationSessions WHERE ?` (vanan-ai).

- ❌ **Blocker cơ bản:** vanan-ai không lưu identity — `SessionId` là string
  client tự sinh. Không có cột nào để `WHERE customer = me`. Muốn federation
  phải thêm `CustomerRef`/`DeviceRef` vào `ConversationSession` (domain vanan-ai)
  **và** sửa toàn bộ đường tạo session (client → Gateway → forwarder → orchestrator)
  để mang identity — chain dài, chạm 4 hệ.
- ❌ Merge 2 chuẩn data khác nhau: AI message không có `IsRead`/unread model
  (AI "đã trả lời" tức thì), expiry 90d vs vĩnh viễn, ordering theo 2 clock
  khác nhau.
- ❌ Cross-service query per page-load — inbox nặng + failure domain kép
  (vanan-ai down → inbox hỏng hoặc thiếu nửa).
- ✅ Ưu duy nhất: AI-only chats hiện trong inbox. Nhưng giá trị của việc hiển
  thị mọi anonymous AI chat trong "quan hệ" là thấp — quan hệ với AI không
  phải quan hệ kinh tế.

### Option B — Bridge (link, không mirror) — **RECOMMENDED**

Nguyên tắc: **AI là front-door triage; khi cuộc trò chuyện trở thành quan hệ
(handoff), nó mới xứng đáng có dấu vết trong hệ quan hệ.**

1. Handoff → đảm bảo `Conversation` subject `Shop` (tenant=shop) tồn tại
   (đường `RealtimeController` Shop-chat create đã có sẵn — L79-94).
2. Ghi link `ai-session:{sessionId}` vào conversation để staff truy xuất
   ngữ cảnh AI (xem §3 — nơi lưu).
3. Staff ShopInbox: conversation có link → nút "Xem lịch sử chat AI" → fetch
   on-demand `GET /v1/chat/sessions/{sid}/messages` (endpoint đã có) —
   **không mirror messages**, không data kép, AI PG vẫn là owner của AI data.
4. AI-only sessions: ở lại vanan-ai, KHÔNG hiện trong customer inbox
   (v1). Lộ trình sau: client có thể list "AI chats gần đây" từ sessionIds
   lưu localStorage mà không cần backend.

| Tiêu chí | Federation | Bridge |
|---|---|---|
| Backend changes | Lớn — schema vanan-ai + identity propagation 4 hệ | Nhỏ — 1 ref field + link khi handoff |
| Failure domain | Inbox phụ thuộc 2 service | Inbox độc lập; AI-history staff fetch là nice-to-have degrade |
| Data semantics | Trộn 2 chuẩn (unread, expiry, role) | Mỗi hệ giữ semantic của mình |
| Cost | Mọi anonymous AI chat đếm vào inbox | Chỉ conversation thành quan hệ |
| Privacy | AI session anonymous lộ qua identity link mới | AI history chỉ lộ cho shop **sau khi khách chọn handoff** (consent implicit) |

## 3. Nơi lưu link — quyết định cần chốt ở card I3

| Cách | Đánh giá |
|---|---|
| `Conversation.ExternalRef` nullable (="ai-session:{sid}") — domain prop mới | Clean, query được; **Gate 5** — cần user approve domain change + migration. Đề xuất chính. |
| `RealtimeSubjectType.Custom` + SubjectId=session guid | Sai semantics — shop chat cần SubjectType=Shop/SubjectId=tenantId để ShopInbox query hoạt động; không thể đổi subject. |
| Tin nhắn đầu tiên mang marker `[ai-session:xyz]` | Hack — link không query được, fragile. Chỉ fallback nếu Gate 5 không duyệt. |
| Entity link riêng `AiConversationLink` | Đúng mô hình nhất nếu sau này 1 AI session handoff tới N conversation; overkill v1 — có thể migrate từ ExternalRef sau. |

## 4. Câu hỏi đã trả lời (checklist card)

- [x] Handoff chip làm gì: **UI switch only** — mount Human panel trong widget,
      không tạo/link data gì. Shop conversation được tạo lazy khi user gửi
      tin human đầu tiên (ensure path đã có).
- [x] Map fields vanan-ai → Gateway: `SessionId` ↔ `ExternalRef`; role
      User/Assistant ↔ SenderId; `CreatedAtUtc` ↔ `SentAt`; còn lại
      (intent/confidence/productRefs) là metadata AI — không map, staff xem
      raw qua endpoint session-messages.
- [x] AI-only session có trong inbox không: **Không (v1)** — chỉ mirror từ
      lúc handoff. Rẻ + đúng semantics "quan hệ".
- [x] Ai own thread sau handoff: human `Conversation` own (staff thấy trong
      ShopInbox như shop-chat thường); AI session vẫn tồn tại độc lập —
      **context AI hiển thị cho staff on-demand, KHÔNG copy vào thread**
      (privacy: khách phải chủ động share nội dung AI chat, xem threat model T-H2).
- [x] Rollback: nếu sau này cần AI-only trong inbox → thêm `CustomerRef` vào
      ConversationSession (đường Federation) vẫn mở — Bridge không đóng đường đó.

## 5. Implication cho I3 card

- Handoff payload: `AiChatWidget` HumanChat fragment cần truyền `sessionId`
  xuống RealtimeChatPanel/send path → server ghi `ExternalRef` lúc ensure
  conversation. Client đã có sessionId (SessionStorageKey per-slug).
- Staff UX: ShopInbox conversation có `ExternalRef` → expandable "AI context"
  panel fetch session-messages (cross-service call từ ShopERP → Gateway →
  vanan-ai — forwarder đã có `TenantAiForwarder` pattern).
- Metering: handoff event = KPI `Human Connection Rate` — gắn vào
  `MetadataJson` channel hiện có (deliverable 4).
