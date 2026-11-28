# TASK CARD: I1 — Unified Inbox / Relationship Center (phía khách)

> Created: 2026-11-28 · Status: **READY** · Master plan §3 row I1 · Depends: I0 ✅
> Pre-req đã verify qua code (i0_gap_matrix.md): `ParticipantId` index sẵn ·
> `Message.IsRead`/`MarkAsRead` sẵn · `shop/conversations` pattern tái dùng ·
> per-(subject,initiator) threads sẵn.

## Mục tiêu

Biến "Cửa hàng của tôi" + chat rời rạc thành **1 inbox quan hệ**: khách thấy
mọi conversation của mình (mọi shop, mọi subject), last-message preview, unread
badge, và vào thẳng thread — không phải nav qua storefront để nói chuyện.

KPI đo: **Repeat Interaction Rate** + **Human Connection Rate** (SQL baseline
chạy trước deploy — i0_kpi_mapping §baseline).

## Scope IN

### 1. Backend — `GET /api/realtime/my/conversations` (RealtimeController)

Mirror `GetShopConversations` (L263-337) nhưng phía khách:

- Identity: `ResolveIdentityAsync` — token→CustomerId, device→DeviceId
  (đã có sẵn). Staff KHÔNG dùng endpoint này (họ có `shop/conversations`).
- Query: `ConversationParticipants WHERE ParticipantId == identity.UserId
  AND IsActive` → join `Conversations` → per conversation:
  `SubjectType`, `SubjectId` (shop → tenantId; order → orderId),
  counterpart display (Shop subject → tên tenant qua
  `ITenantSearchService.GetStoreInfoMapAsync` batch — anti-drift W3-2d;
  Order → order ref/shipper name nếu có), `LastMessage`, `LastMessageAt`,
  `UnreadCount` (tin của bên kia chưa đọc — mirror L303-315, role-aware:
  unread = messages NOT from my participant ids).
- Sort `LastMessageAt` desc, cap 50. `totalUnread` tổng.
- **T-I2 (🔴):** chỉ filter `ParticipantId == me` — không tham số khác.
  Test cross-customer leak bắt buộc.
- Perf: KHÔNG copy N+1 pattern mù — gom `GetHistoryAsync`+count thành
  grouped query (latest message per conversation + unread count per
  conversation trong ≤3 query tổng) — shop endpoint giữ nguyên (out of scope).

### 2. Backend — `POST /api/realtime/my/conversations/{id}/read`

Mirror `MarkShopConversationRead` (L344-373): mark read tin của bên kia
(sender != me, không phải role Shop tôi sở hữu — đơn giản: mọi message
`SenderId != identity.UserId`, cần verify participant=me trước).

### 3. KhachLink — inbox UI

- `Services/Http/MyConversationsHttpService` — GetMyConversationsAsync +
  MarkReadAsync (token + deviceId headers như MyStoresHttpService).
- `Components/MyConversationsSection.razor` — mount trên `Profile.razor`
  **ngay trên `MyStoresSection`**: rows = avatar shop (logo từ store-info
  map — response đã có) + tên shop + preview last message + unread badge +
  thời gian. Tap → mở thread.
- Thread view: subject Shop → nav `/store/{slug}?chat=open` hoặc dùng
  lại RealtimeChatPanel trong page riêng `/chat/{conversationId}` —
  **quyết định đề xuất: `/inbox/{conversationId}` page mới** mount
  `RealtimeChatPanel` với context đúng subject (Shop → peer = tenant),
  vì storefront nav bắt user rời inbox (mục tiêu: giữ trong không gian quan hệ).
- Badge unread trên nav item Profile (nếu có bottom-nav profile) —
  poll nhẹ khi mở page (không SignalR client mới trong wave này).
- **Shop→customer notification gap** (I0 finding): wave này chỉ fix UI-side
  (unread badge tính từ endpoint); hook notify→push thuộc I6.

### 4. MyStoresSection nâng nhẹ (không bắt buộc nếu scope tràn)

- Row store có conversation → chip "Nhắn tin" mở thread (reuse đường trên);
  không có → giữ "Vào cửa hàng".

## Scope OUT

- AI sessions trong inbox (Bridge: chỉ human conversations; AI link ở I3)
- Push/notification shop→customer (I6) · realtime SignalR client badge (I6)
- Community/Ticket subjects (I5) · ShopInbox phía staff (đã có)

## TDD tests (Core.Tests)

- `MyConversationsEndpointTests`: participant filter đúng (A không thấy conv B —
  T-I2) · unread chỉ đếm tin bên kia · sort LastMessageAt desc · cap 50 ·
  guest deviceId hoạt động · mark-read idempotent + participant check
- `RealtimeMessagingService` mở rộng (nếu thêm grouped query method) —
  test trên SQLite InMemory như ShopRealtimeP5Tests pattern
- Razor `MyConversationsSection`: render rows + badge + hidden-when-empty
  (bUnit pattern các section test hiện có)

## RV (sweep-first — script `6_Testing/rv-scripts/`)

- L1: `GET /api/realtime/my/conversations` guest deviceId → 200 rows đúng;
  deviceId người khác → không thấy (T-I2 prod probe)
- L4 Playwright: customer nhắn shop → staff reply → customer inbox badge +1 →
  mở thread → mark-read → badge 0 (2 chiều đầy đủ)
- KPI baseline query trước deploy + so sánh sau 1 tuần (ghi vào report)

## Risks / notes

- N+1 → grouped query: giữ `GetConversationsAsync` + 2 aggregate queries
  (latest-per-conv via join subquery; unread grouped count).
- Guest deviceId inbox = ephemeral (mất device → mất quan hệ) — UI copy nên
  nói rõ "đăng nhập để giữ lịch sử" (retention hook cho Identity L0→L1).
- Shop side = tenant: counterpart name resolve qua `GetStoreInfoMapAsync`
  batch (đã verify có sẵn, đang dùng cho MyStores).
