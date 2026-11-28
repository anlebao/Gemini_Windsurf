# I0 Deliverable 3 — Threat Model: Cross-Tenant Interaction Layer

> Audit date: 2026-11-28 · Scope: concierge cross-tenant · customer inbox
> aggregation · conversation starters · AI↔human bridge.
> Method: reuse khung T1–T13 của tenant-ai ThreatSuite; mỗi threat gắn
> evidence control hiện có + gap + wave xử lý.

## Threat table

| ID | Asset | Attack / Failure mode | Control hiện có (verified) | Gap | Sev | Wave |
|---|---|---|---|---|---|---|
| T-I1 | Tenant knowledge | Concierge cross-tenant lộ knowledge nội bộ tenant A cho guest tenant B | `GetPublicChunksAsync` = canonical predicate (tenant+approved+Public+active) — P2 dev note bắt buộc retriever reuse | Concierge intent `store_routing` phải hard-code chỉ public search APIs + public chunks — KHÔNG cho LLM tự do truy vấn tenant knowledge | 🔴 | I3 |
| T-I2 | Inbox privacy | Customer A đọc conversation của B | `ParticipantId` filter + `IRealtimeParticipantAuthorizer` per-subject (shop/order) — `RealtimeController` L84,108 | Endpoint `my/conversations` mới phải filter STRICT theo resolved identity (token→CustomerId, device→DeviceId) — không có subject để authorizer check → cần authorization inline (identity match only) + test cross-customer leak | 🔴 | I1 |
| T-I3 | Guest identity | `X-Customer-Device-Id` là header client-supplied → spoof = đọc inbox nạn nhân nếu đoán được deviceId | DeviceId = GUID random (không enumerable); same trust model hiện tại cho order tracking/chat | Không thêm kiểm soát được ở tầng này — ghi nhận residual risk; L0→L1 (token) giảm dần. **Không cho phép đổi/merge deviceId qua inbox API.** | 🟡 | I1 (note) |
| T-I4 | Shop-side PII | Staff thấy PII của guest/customer qua inbox/thread | `GetShopConversations` chỉ scalar-project `FullName` — tránh decrypt phone/email (comment L285-288 ghi rõ lý do); guest → `CustomerName=null` | Customer-side inbox không expose shop staff identity ngoài tên hiển thị cần thiết; voice/chat PII rules giữ nguyên | 🟢 | I1 |
| T-I5 | Spam/abuse | Conversation starter trên result card = 1 click mở Shop chat → spam flood các tenant | **VERIFIED: `RealtimeController` KHÔNG có `RequireRateLimiting`/`EnableRateLimiting` nào** (PublicTenantAiController có `tenant-ai-public` — realtime thì không) | Cần: AddPolicy `"realtime-public"` fixed-window per-IP/device (pattern đã có sẵn Program.cs) — conversation-create + message-send; metering `MeterOnly` event | 🔴 | I2 |
| T-I6 | Handoff leak | AI session (private khách↔AI) lộ nguyên văn vào human thread | Handoff = UI switch, không copy gì hiện nay | Bridge (I3) phải **link-không-copy**: staff fetch AI history on-demand; KHÔNG auto-paste AI transcript vào human `Message` (khách consent mơ hồ → explicit "Chia sẻ cuộc trò chuyện AI cho shop?" hoặc chỉ link) | 🟠 | I3 |
| T-I7 | Concierge abuse/cost | Anonymous cross-tenant LLM calls → bill chạy | `ai.chat.message` Deny gate + `ai.chat.degraded` MeterOnly đã có (`MeteringClient.cs` L12-13) · rate-limit `tenant-ai-public` 60/min trên PublicTenantAiController | Concierge host-level (không gắn tenant cụ thể) → metering gán tenant nào? → platform tenant/system rate-card cần định nghĩa; degrade path non-LLM fallback bắt buộc | 🟠 | I3 |
| T-I8 | Cross-tenant result integrity | Concierge recommend shop sai/lệch (favoritism, injected content) | Search qua `ITenantSearchService` single-source (anti-drift W3-2d) | Prompt injection qua tenant-controlled content (store name/description public) → sanitizer pattern T3 đã có cho knowledge — concierge phải sanitize store text trước khi đưa vào prompt | 🟠 | I3 |
| T-I9 | Starter → wrong tenant | "Nhắn shop" từ card mở nhầm conversation (slug/tenantId lệch) | `EnsureConversation` keyed (tenantId, subjectType=Shop, subjectId=tenantId, initiator) — L48-53 | Card PHẢI truyền đúng tenantId của tenant sở hữu card — validate server-side subjectId == tenantId claim | 🟡 | I2 |
| T-I10 | Notification spam | Proactive loop (I6) spam guest | `NotificationCategory` + in-app inbox có sẵn; `MarkAsRead` | Consent/frequency model CHƯA có — I6 card phải design: opt-in per category, max N/day, quiet hours | 🟡 | I6 |
| T-I11 | Participant leak qua voice context | Voice call verify qua ConversationParticipants — starter mở chat → caller "là participant" → gọi được | Voice SQL verify đúng (participant check trong `chat:` query) | Caller device mới tạo conversation rỗng vẫn pass participant check → gọi được shop chưa từng trả lời — chấp nhận được (đó là mục đích) nhưng ghi nhận: shop không thể refuse incoming call từ stranger hiện tại | 🟢 | note |
| T-I12 | SSR concierge on Directory | Directory SSR mount AiChatWidget — host timlathay.com không bound KhachLinkInstance tenant | Widget chat qua `IAiChatClient` HTTP → Gateway public endpoint | PublicTenantAiController resolve tenant từ host — timlathay.com không phải KhachLinkInstance domain → concierge endpoint mới cần resolve khác (platform-scope, không tenant) — liên quan T-I7 | 🟠 | I3 |

## Đã upgrade từ assumed → verified trong audit

- T-I5: `RealtimeController` không có rate-limit nào (VERIFIED — 🔴 I2).
- Notification hook: customer→shop → `TenantNotification` Chat category cho
  owner (L161-190) — **chiều shop→customer KHÔNG có hook nào** → khách không
  được báo khi shop trả lời (gap mới cho I1/I6, thêm vào gap matrix).

## Assumed-needs-verify (còn lại — chưa đọc code)

- [ ] Web Push delivery path có hoạt động không (VAPID configured trên prod?)
      — `PushNotificationDelivery` records là "vết" nhưng sender service cần verify
- [ ] Metering cho anonymous concierge: có concept "platform/system tenant"
      trong `MeteringServiceCodes`/quota không — hoặc phải gán cost về
      tenant được recommend (unfair?) — quyết định ở I3

## Severity legend

🔴 = block wave (phải có control trước ship) · 🟠 = design trong wave card ·
🟡 = accepted risk / defer · 🟢 = noted, no action.
