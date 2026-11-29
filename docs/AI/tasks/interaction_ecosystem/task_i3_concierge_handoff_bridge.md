# TASK CARD: I3 — AI Concierge cross-tenant + AI↔human Handoff Bridge

> Created: 2026-11-29 · Status: **DRAFT — chờ review** · Master plan §3 row I3
> · Depends: I0 ✅ (seam doc + threat model), I1 ✅, I2 ✅
> KPI chủ: **Human Connection Rate** (baseline prod 7.1% — i1_baseline_kpi_report)
> + **Conversation Initiation Rate** cho surface concierge.
> Inputs bắt buộc đọc trước khi implement: `i0_ai_human_seam.md` (Bridge đã
> approve) · `i0_threat_model.md` (T-I1/I6/I7/I8/I12) · `i0_kpi_mapping.md`.

## Mục tiêu

1. **Handoff bridge** — khi khách chuyển từ AI sang "Nhắn shop", human
   `Conversation` được LINK tới AI session (`ai-session:{sid}`) — staff mở
   được ngữ cảnh AI on-demand. LINK, không copy transcript (T-I6: consent mơ hồ
   → không auto-paste).
2. **Concierge** — AI chat platform-scope trả lời "tìm X" bằng cách điều phối
   public search có sẵn (không phải search-bot thuần — mount được trên cả
   surface không bound tenant như Directory SSR, T-I12).

## Quyết định cần user chốt TRƯỚC khi implement

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q-I3-1 | `Conversation.ExternalRef` nullable (="ai-session:{sid}") — domain prop mới + PG migration — **Gate 5** | Duyệt (đề xuất chính của seam doc §3; alternative marker-message chỉ là fallback) |
| Q-I3-2 | Metering anonymous concierge gán về tenant nào? | **Platform pseudo-tenant** (well-known Guid `concierge:{fixed}` — KHÔNG gán về tenant được recommend, unfair + gaming incentive) |
| Q-I3-3 | Concierge cần `TenantAiConfig` row trên vanan-ai cho platform tenant (vanan-ai trả 503 khi thiếu config) — seed row SQL hay config fallback? | Seed row qua ops (không sửa domain vanan-ai); verify thực tế lúc implement |
| Q-I3-4 | Concierge scope v1: trả lời bằng public store/product search (deterministic pipeline), KHÔNG free-form LLM | Đúng — T-I1/T-I8 bắt buộc pipeline kiểm soát |

## Scope IN

### 1. Handoff bridge (seam doc Option B — đã approve)

- `Conversation.ExternalRef` nullable string (≤128) + EF config + migration
  `AddConversationExternalRef` (PG Gateway) — **Gate 5, chờ Q-I3-1**.
- `SendRealtimeMessageRequest` += `AiSessionId` optional (string, ≤64).
- `RealtimeController.SendMessage` nhánh Shop: khi `GetOrEnsureShopConversationAsync`
  TẠO MỚI conversation và `AiSessionId` non-empty → set
  `ExternalRef = "ai-session:{sid}"`. Chỉ trên created-branch — existing
  conversation giữ ExternalRef cũ (first-handoff wins; sau này có thể nâng
  lên `AiConversationLink` entity nếu 1 session → N conversation).
- Metering: event `conversation.handoff` MeterOnly (i0_kpi_mapping) với
  `{channel, sessionRef=sha256(sid)[:16]}` — cùng convention sessionRef của
  W2a, KHÔNG log raw sessionId vào metering.
- Client chain: `AiChatWidget._sessionId` (đã có, localStorage
  `vanan_ai_session`) → param mới `AiSessionId` trên `RealtimeChatPanel` (hoặc
  callback) → `RealtimeHttpAdapter`/`SendRealtimeMessageRequest` thêm field.
  Backward-compatible: field optional, clients cũ không gửi → ExternalRef null.
- **T-I6 link-not-copy:** KHÔNG có code nào paste AI transcript vào `Message`.
  Khách muốn shop xem context AI → staff fetch on-demand (§2). Nếu sau này cần
  share transcript → phải có explicit consent UI riêng, KHÔNG trong wave này.

### 2. Staff AI-context viewer (ShopERP ShopInbox)

- Gateway: `GET /api/realtime/shop/conversations/{id}/ai-context` — staff JWT,
  **verify conversation.TenantId == staff tenant claim** (bắt buộc — đây cũng
  là fix cho gap `MarkShopConversationRead` thiếu shop-ownership check ghi
  nhận ở I1; endpoint mới áp ngay pattern đúng). Conversation không có
  `ExternalRef` → 204/empty. Có → parse `ai-session:{sid}` →
  `TenantAiForwarder.GetSessionMessagesAsync(tenantId, sid)` (đã có sẵn,
  forward `/v1/chat/sessions/{sid}/messages` public-chat scope) → trả messages
  (role + text + createdAt; KHÔNG trả intent/confidence/productRefs nội bộ —
  map tối thiểu theo seam doc §4).
- ShopERP `ShopInboxApiClient` += `GetAiContextAsync(conversationId)` fail-open.
- `ShopInbox.razor`: conversation item có `ExternalRef` (response thêm field
  `hasAiContext`/`aiSessionRef` trên `shop/conversations` DTO — additive) →
  expandable "Xem lịch sử chat AI" panel lazy-fetch endpoint trên.
- Degrade: vanan-ai down/unreachable → panel hiện "Không tải được lịch sử AI"
  (fail-open, không ảnh hưởng inbox).

### 3. Concierge cross-tenant (deterministic pipeline — T-I1/T-I8)

- Gateway `ConciergeController` — `[AllowAnonymous]` +
  `[EnableRateLimiting("concierge-public")]` (policy mới — riêng
  `realtime-public`, vd 20 req/min/device+IP; cân nhắc chặt hơn vì mỗi call =
  1 LLM call, T-I7):
  - `POST /api/public/concierge/chat` `{sessionId, messageId, text, channel}`
    — pipeline:
    1. `ITenantSearchService`/`IFeaturedProductSearchService` lấy top-N
       candidates (reuse — governance anti-drift, T-I8).
    2. **Sanitize** tenant-controlled text (name/description/address) trước khi
       đưa vào prompt — strip markup/control chars, cap độ dài (prompt-injection
       qua nội dung tenant tự quản, T-I8).
    3. Forward `TenantAiForwarder.ChatAsync` với ctx **platform pseudo-tenant**
       (well-known Guid const — Q-I3-2) + prompt-template concierge (system
       prompt khác tenant-AI: "điều phối kết quả search, suggest store, đề
       xuất hỏi shop/AI của shop đó").
    4. Response `{answer, stores:[{slug,name,...}], suggestedActions}` —
       stores block render card có nút I2 (`?chat=ai`/`?chat=open`).
  - Tenant resolution: **không dùng `ResolveStoreTenantAsync`** (host→tenant
    sẽ fail trên Directory, T-I12) — concierge là platform-scope, không gắn
    tenant; validation text length + session-slot cap giống pattern hiện có.
  - Degrade bắt buộc (T-I7): vanan-ai off/quota-deny → trả kết quả search
    thuần (stores list + text template không LLM) — KHÔNG 503 dead-end.
- Metering: `concierge.chat` MeterOnly `{channel: khachlink_home|directory_concierge}`
  + `ai.chat.message` gán platform tenant (Q-I3-2 — seed rate-card MeterOnly,
  xem i0_kpi_mapping ghi chú).
- Mount v1 (mỏng): `AiChatWidget` mode platform trên KL Home + Directory
  Home — `Channel="concierge"`, widget-config endpoint platform-scope trả
  `{aiEnabled, name:"Trợ lý Vạn An"}`. Kiểm tra `AiChatChannels` allowlist +=
  `concierge` (Gateway L291-294 + mirror `9_TenantAI/.../Program.cs` L166).
- Session per-surface: localStorage `vanan_concierge_session` (KHÔNG share
  `vanan_ai_session` — concierge và tenant-AI là 2 persona khác nhau).

## Scope OUT

- Federation/AI-sessions trong customer inbox (seam doc: không làm v1)
- Copy AI transcript vào human thread (T-I6 — chỉ link)
- Concierge actions (đặt hàng/đặt lịch trực tiếp) → I4
- Consent UI share transcript → deferred (nếu cần, wave sau)
- `AiConversationLink` entity N-N (v1 dùng ExternalRef đơn giản — seam doc §3)

## Threat model áp dụng (từ i0_threat_model)

| Threat | Control trong card này |
|---|---|
| T-I1 🔴 knowledge cross-tenant | Concierge CHỈ qua public search APIs + public chunks — pipeline §3, KHÔNG cho LLM truy vấn tự do |
| T-I6 🟠 handoff leak | ExternalRef link only; staff fetch on-demand qua endpoint scope tenant; không auto-paste |
| T-I7 🟠 cost/abuse | `concierge-public` rate-limit + MeterOnly `concierge.chat` + degrade non-LLM + platform pseudo-tenant (Q-I3-2) |
| T-I8 🟠 injection | Sanitize tenant text trước prompt; search qua ITenantSearchService single-source |
| T-I12 🟠 SSR no-tenant | Concierge endpoint platform-scope — không ResolveStoreTenantAsync |
| T-I2 🔴 (liên quan) | `shop/conversations/{id}/ai-context` verify tenant ownership — fix luôn gap của `MarkShopConversationRead` |

## TDD tests

- `EnsureConversation` + `AiSessionId` → ExternalRef="ai-session:{sid}" chỉ trên created-branch (re-ensure giữ ref cũ)
- `conversation.handoff` event MeterOnly phát đúng (pattern MeteringP4Tests)
- `ai-context` endpoint: no ExternalRef → 204 · cross-tenant staff → 403/404 · vanan-ai error → fail-open
- Concierge pipeline: sanitize text (markup/control chars) · degrade non-LLM khi forwarder null · session-slot cap · rate-limit config present
- `AiChatChannels.Normalize("concierge")` → "concierge" (allowlist regression)

## RV

- Extend `conversation-starters-i2-rv.mjs` hoặc script `concierge-i3-rv.mjs`:
  - Guest device → POST `/api/public/concierge/chat` → 200 + stores[]
    (deterministic) · burst → 429 theo `concierge-public`
  - Handoff: gửi message kèm AiSessionId → conversation.ExternalRef đúng
    (verify qua staff `shop/conversations` DTO) → `ai-context` 200 có messages
  - Staff tenant khác → `ai-context` 403/404 (T-I2 probe)
  - Directory `timlathay.com` mount widget config platform → 200 (T-I12)

## Note

- Platform pseudo-tenant: đề xuất well-known Guid, vd
  `00000000-0000-0000-0000-00000000C1E1` — KHÔNG reuse Guid đặc biệt khác
  (`000…001` đã là "global feature-settings" sentinel ở ShopFeatureSettings —
  check conflict lúc implement).
- Nếu Gate 5 không duyệt ExternalRef → fallback: `Conversation` giữ nguyên,
  link ghi dạng marker message `[ai-session:{sid}]` làm tin đầu tiên (seam
  doc §3 fallback) — staff viewer parse marker. Trade-off: link không query
  được, nhưng v1 viewer chỉ cần read-per-conversation.
