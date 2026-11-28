# I0 Deliverable 1 — Interaction Gap Matrix

> Audit date: 2026-11-28 · Method: code-verified (mọi claim gắn file:line).
> Legend capability: ✅ production · 🟡 có nhưng incomplete · ❌ missing.

## Capability inventory (verified trước khi xếp vào từng entry)

| Capability | Status | Evidence |
|---|---|---|
| `Conversation` generic subject (Order/Delivery/Shop/Shipment/JobApplication/Ticket/Custom) | ✅ | `1_Shared/Domain.cs` L5178-5200, L5269-5356 |
| `ConversationParticipant` N-party + role codes + **index `ParticipantId` "my conversations"** | ✅ | `Domain.cs` L5365-5406 · `3_CoreHub/.../ConversationParticipantConfiguration.cs` L23-24 |
| `Message` (IsRead/SentAt/Content + MarkAsRead) | ✅ | `Domain.cs` L5411-5436 |
| `RealtimeMessagingService` generic + NotificationCenter + Metering hooks | ✅ | `3_CoreHub/Services/RealtimeMessagingService.cs` L17-21 |
| `RealtimeController` send/history/**shop inbox**/mark-read/location | ✅ | `2_Gateway/Controllers/RealtimeController.cs` L58,178,263,344,388,430 |
| Customer-side "my conversations" endpoint | ❌ | RealtimeController chỉ có `shop/conversations` (staff-only, L270) |
| `AiChatWidget` + `IAiChatClient` + anonymous public chat + handoff chip | ✅ | `UI.Platform/Components/Ai/AiChatWidget.razor` · `2_Gateway/Controllers/PublicTenantAiController.cs` |
| Channel attribution end-to-end (`AiChatChannels` → MetadataJson) | ✅ | `PublicTenantAiController.cs` L84,291-294 — allowlist: ai_link, khachlink_storefront, website_widget, extension, android |
| `RealtimeChatPanel` (Shop human chat) | ✅ | `UI.Platform/Components/Realtime/RealtimeChatPanel.razor` — mount `Store.razor` + `ChatPanel.razor` |
| Voice call (WebRTC) + `VoiceCallCoordinator` + VoicePresence | ✅ | `UI.Platform/Components/Realtime/` — mount trong `RealtimeChatPanel` L222-340 (chat-first); staff-side `VoicePresenceHost.razor` |
| Voice search STT (`vananVoiceInput`) | ✅ mọi search surface | sweep prod 87/87 (task voice hardening) |
| TTS `tts-reader.js` | ✅ production, chưa wire AI answer | `UI.Platform/wwwroot/js/` · card `task_w3d_voice_wiring.md` |
| Web Push infra (VAPID + WebPush.dll + `PushNotificationDelivery` + `NotificationCategory.Chat=7`) | 🟡 | `.env.gateway.example` L45-49 · `Domain.cs` L1223+, L1303-1313 · in-app inbox ✅, push delivery path cần verify hoạt động |
| Handoff chip AI→human = **UI mode switch thuần** (không data link) | 🟡 | `AiChatWidget.razor` L59,384-430 — `_mode=Human` mount RealtimeChatPanel bên trong widget; AI `sessionId` không được truyền/link |
| Video call | ❌ (plan có sẵn) | `docs/AI/plans/voice-video-call-master-plan.md` + `task_v1_video_mvp.md` |
| AI concierge cross-tenant | ❌ | `PublicTenantAiController` resolve tenant từ host-bound KhachLinkInstance — 1 tenant/host |
| Community conversation/groups | ❌ | Không `Community*.razor` trong KhachLink; backend community commerce có (`CommunityOrderService`, NearbyOrders, Missions) nhưng không có conversation surface |
| Guest identity bền | 🟡 | `X-Customer-Device-Id` accepted (`RealtimeController` L63); durable = Identity L0→L1 plan |

## Gap matrix — 10 entry points

| # | Entry | Journey hiện tại | Đọc/navigate trước khi tương tác | Interaction có sẵn | Thiếu / cần thêm |
|---|---|---|---|---|---|
| 1 | **KL Home `/`** (4 instances) | Search bar (voice ✓) → nav `/stores` hoặc `/products` | 1 nav + 1 page load | voice search · `?q=` nav | ❌ AI concierge · ❌ action trên kết quả · ❌ my-conversations entry |
| 2 | **KL `/stores`** | search → store cards → click "Tìm hiểu"/"Vào cửa hàng" → storefront | 1 click → storefront mới được chat | voice search · fuzzy/DYM | ❌ card actions (chat AI/nhắn shop/gọi) — deep-link `?chat=ai` đã sẵn phía đích |
| 3 | **KL `/products`** | search → product cards → storefront của tenant | ≥2 click | voice search | ❌ card actions (chat AI tới đúng tenant · nhắn shop) |
| 4 | **Storefront `/store/{slug}`** | đọc info/menu/products → AI bubble (`?chat=ai` deep-link ✓) · nhắn shop · gọi | 0 — đây là entry tương tác duy nhất đầy đủ | ✅ AI chat · ✅ human chat · ✅ voice call · ✅ voice search | entry từ list pages (I2) |
| 5 | **Profile + MyStores** | đọc stats/orders/loyalty · MyStores list → "Vào cửa hàng" | full read; quan hệ = nút nav | ❌ không có thread view | ❌ inbox rows (last msg + unread + quick actions) — data đã có (`ParticipantId` index + `Message.IsRead`) |
| 6 | **`/a/{slug}` assistant** | mở link/QR → AI chat ngay | 0 | ✅ AI chat · embed mode | handoff→human chưa link session (I3) |
| 7 | **timlathay.com `/`** (Dir SSR) | search (voice ✓) → featured list → store detail/portal | 1 click | voice search · DYM | ❌ AI concierge (SSR mount được — Directory ref UI.Platform `csproj` L12) · ❌ card actions |
| 8 | **timlathay.com `/stores`** | giống trên | 1 click | voice search | giống #7 |
| 9 | **Notifications** | list thông báo in-app (order/loyalty/chat=7…) → click action | — | ✅ in-app inbox + IsRead | 🟡 push delivery cần verify · ❌ deep-link vào conversation thread (ActionUrl generic) |
| 10 | **hoptacxa portal** | member cards → cross-domain storefront | 1 click (cross-origin — `khachlink_last_store` bug đã fix bằng same-origin) | browse-only profile | ❌ voice init (đúng spec — portal không voice) · defer |

## Phân loại gap theo loại việc

| Loại | Items |
|---|---|
| **Query + UI trên infra có sẵn** (không backend mới) | customer inbox (`ParticipantId` index sẵn · `shop/conversations` pattern tái dùng gần như nguyên trạng) · thread view · unread badge khách |
| **Wiring/deep-link trên UI** | card actions `?chat=ai`/nhắn shop/gọi từ `/stores` `/products` Dir Home/StoreFinder · concierge mount trên KL Home + Dir (component sẵn) |
| **Backend mới nhẹ** | `GET /api/realtime/my/conversations` (mirror `shop/conversations`) · mark-read phía khách · concierge channel `khachlink_home`/`directory_concierge` trong `AiChatChannels` + intent `store_routing` vanan-ai |
| **Quyết định kiến trúc (I0#2)** | AI↔human seam — handoff hiện chỉ UI switch, không link data |
| **Hệ thống mới thật** | video (plan có sẵn) · community conversation (subject `Custom`/`Ticket` reserve sẵn) · push consent/frequency model |
| **Dependency ngoài plan** | durable identity (L0→L1) cho relationship + proactive |

## Notes

- N+1 pattern trong `shop/conversations` (GetHistoryAsync per conversation +
  count per conversation — `RealtimeController.cs` L301-315) — tái dùng cho
  customer inbox được nhưng nên nâng cấp thành grouped query khi làm I1.
- `Conversation.TenantId` = tenant của subject (shop) — inbox khách là
  cross-tenant aggregation trên cùng 1 PG (Gateway) → không có vấn đề
  cross-instance data, chỉ cần filter đúng `ParticipantId`.
- Voice call chỉ entry từ trong chat — "gọi thẳng từ store card" cần
  voice context `chat:{SubjectType}:{SubjectId}` có sẵn trong voice service
  (appsettings SQL đã hỗ trợ Shop subject).
- Dir SSR mount `AiChatWidget`: Directory đã ref `UI.Platform` — widget là
  Blazor component + JS → SSR render được; SignalR connection của widget là
  WASM-safe? (AiChatWidget chat qua HTTP `IAiChatClient`, không SignalR → OK).
- **Notification chỉ 1 chiều**: customer→shop tin mới → `TenantNotification`
  Chat category cho owner (`RealtimeMessagingService.cs` L161-190) — chiều
  shop→customer reply KHÔNG có hook → khách không được báo khi shop trả lời
  (gap cho I1 inbox badge + I6 proactive).
