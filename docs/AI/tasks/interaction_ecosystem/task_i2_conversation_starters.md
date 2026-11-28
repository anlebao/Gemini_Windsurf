# TASK CARD: I2 — Conversation Starters trên result surfaces

> Created: 2026-11-28 · Status: **READY** · Master plan §3 row I2 · Depends: I0 ✅
> KPI chủ: **Conversation Initiation Rate** (event `conversation.started` mới —
> i0_kpi_mapping). Song song với I1 được (khác surface); I2 KHÔNG phụ thuộc I1.

## Mục tiêu

Kết quả search không còn là "card để đọc" — mỗi store/product card mở được
cuộc trò chuyện ngay (AI hoặc người thật), 1 click, đúng tenant.

**Nguyên tắc UI (chống R6):** 1 primary action + 1 overflow menu — KHÔNG nhồi
3 nút đồng hạng trên mọi card. Primary = "Chat AI" (rẻ nhất, luôn available);
overflow = "Nhắn shop" + "Gọi" (nếu tenant bật voice).

## Scope IN

### 1. Rate-limit bắt buộc trước (T-I5 🔴 — VERIFIED `RealtimeController` không
   có rate-limit nào)

- `Program.cs` AddPolicy `"realtime-public"`: fixed-window per-IP (pattern
  y hệt `"tenant-ai-public"` L345) — đề xuất 60 req/min send, 10 conv-create/
  giờ (đo thực tế trước khi chốt số).
- `RealtimeController`: `[EnableRateLimiting("realtime-public")]` trên
  `SendMessage` + đường tạo conversation (`GetOrEnsure*` phục vụ send).
- Test: burst request → 429 sau ngưỡng.

### 2. Store card actions — KL `/stores` + Dir `/stores` + Dir `/` featured

- Mỗi `TenantStoreDto` card thêm action area:
  - **Chat AI** → `/store/{slug}?chat=ai` (deep-link đã production — verify
    param open-widget còn hoạt động, fix nếu hỏng).
  - **Nhắn shop** → `/store/{slug}?chat=open` (tab human — param mới; mount
    `ChatPanel` expanded).
  - **Gọi** → chỉ khi tenant `VoiceFeatureEnabled` + có voice context —
    deep-link `/store/{slug}?chat=open&call=1` hoặc direct call flow.
  - Dir SSR (server-side): cùng actions nhưng link thẳng storefront domain
    (cross-domain `KhachLinkDomain` đã có trong dto? — verify; nếu không,
    same-origin `/store/{slug}` không tồn tại trên Dir → phải build URL
    `https://{khachlinkDomain}/store/{slug}?chat=ai`).
- **T-I9:** action PHẢI resolve đúng tenant của card (slug → tenant server-
  side, không tin client param).

### 3. Product card actions — KL `/products`

- Product card → tenant owner: "Chat AI"/"Hỏi shop" tới đúng tenant chủ
  product (dto đã có TenantId? — verify `FeaturedProductSearchService`/
  catalog response; nếu thiếu → thêm tenant slug vào response — Gate check
  trước khi sửa DTO).

### 4. Follow-up chips sau kết quả (mỏng)

- Sau search render trên `/stores` `/products`: 2-3 contextual chips
  ("Còn mở cửa không?" · "Có giao hàng không?" · "Đặt câu hỏi cho shop") —
  tap chip → mở AI chat của top-1 store kết quả với prompt prefill.
  Prefill cần widget support `?chat=ai&q={prompt}` — thêm param nhỏ
  (AiChatWidget `SupplyParameterFromQuery` đã có pattern `embed`/`chat`).

### 5. KPI instrumentation

- MeterOnly event `conversation.started` + `conversation.channel_open`
  với `{channel: khachlink_stores|khachlink_products|directory, action:
  ai|human|voice}` — đo Initiation Rate per surface.
- `AiChatChannels` allowlist += channel mới nếu cần (`khachlink_stores`
  hoặc reuse `khachlink_storefront`? — chốt: thêm `khachlink_stores` +
  `directory_concierge`? Gọn: giữ `khachlink_storefront` cho `?chat=ai`
  vì user land vào storefront — action source đo qua `conversation.started`).

### 6. Shop-side salience badge (bổ sung 2026-11-29 — user approved sau
   baseline KPI: Connection Rate 7.1%, notification path verified nhưng
   staff để 59 unread → tin chat chìm trong noise)

- ShopERP: badge "tin nhắn chưa trả lời" riêng cho chat — lấy `totalUnread`
  từ `GET /api/realtime/shop/conversations` (đã trả sẵn, không cần endpoint
  mới). Mount trên UserHeader/nav tới `/community/messages` — poll cùng
  chu kỳ bell (hoặc chung request nếu gom được), badge danger khi >0.
- Mục tiêu: khách nhắn → staff thấy cue trực quan riêng biệt khỏi notification
  noise → Connection Rate tăng → I2 starters có người trả lời.

## Scope OUT

- Concierge cross-tenant (I3 — chips ở §4 vẫn mở chat của 1 tenant)
- Inbox (I1) · AI↔human bridge (I3) · video (I6)

## TDD tests

- Rate-limit policy: 429 sau burst (pattern rate-limit tests hiện có nếu có)
- Card actions render đúng link (`/store/{slug}?chat=ai`) + tenant đúng
- `?chat=open` param → human tab mở (Store.razor param handling)
- `?q=` prefill vào AI input (AiChatWidget param)
- Shop salience: badge render khi totalUnread>0 (ShopERP component test
  hoặc service mock — pattern test hiện có)

## RV

- Sweep extend `voice-input-rv-sweep.mjs` hoặc script mới: mỗi store card
  trên `/stores` có `?chat=ai` link đúng slug · tap "Nhắn shop" → human
  panel mở · gửi 1 tin → `POST /api/realtime/conversations/messages` 200
  (và 429 khi burst — verify rate-limit sống trên prod)
- Initiation event: xác nhận `conversation.started` xuất hiện trong
  metering records (query MeteringUsageRecord.MetadataJson)

## Risks / notes

- UX clutter (R6): A/B sau deploy — nếu Initiation Rate không đổi, gỡ
  overflow actions, giữ 1 primary. Ghi metric target vào RV.
- Dir SSR không có PWA context — "Gọi" trên Dir phức tạp (voice call cần
  KhachLink WASM?) → Dir chỉ show Chat AI + Nhắn shop, skip Gọi (ghi rõ).
- `?chat=open` cần Store.razor auto-expand ChatPanel — nhỏ nhưng phải
  test SSR/prerender path (WASM lazy mount).
