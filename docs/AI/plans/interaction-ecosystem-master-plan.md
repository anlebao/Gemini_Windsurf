# Master Plan — Interaction-Driven Ecosystem (Conversation-First)

> **Status:** APPROVED 2026-11-28 — user duyệt roadmap I0–I6 + rolling task cards
> **Nguồn:** user directive 2026-11-28 — "entry point không phải nơi user phải
> ĐỌC mà là nơi tương tác giao tiếp giữa các bên" + external review (ChatGPT)
> được phản biện/hợp nhất trong cùng session.
> **Nguyên tắc kim chỉ nam:** *Conversation → Connection → Relationship → Action
> → Transaction → Retention*. Don't make users navigate the ecosystem — let the
> ecosystem connect to users.
> **Phạm vi:** mọi entry point của hệ sinh thái — KhachLink (shopai/commienphi/
> vanan/hoptacxa), Directory (timlathay.com), storefront, Profile/MyStores,
> `/a/{slug}` assistant, notification surfaces.
> **KHÔNG chạm:** Domain (mọi entity mới cần Gate 5 + card riêng), AccountingEntry,
> voice-call stack (voice-media/sdk), metering internals.

## 1. Mục tiêu

Chuyển mô hình entry point từ **Search → Read → Click → Interact** sang
**Conversation → Interaction → Connection → Transaction**:

- Mọi entry point phải mở được một cuộc hội thoại (AI hoặc người thật), không
  chỉ render list để đọc.
- Kết quả tương tác phải dẫn tới hành động (đặt hàng, đặt lịch, nhắn shop,
  gọi, kết nối) — conversation-to-action.
- Quan hệ khách↔shop↔cộng đồng được duy trì như tài sản (Relationship Center),
  không tan biến sau mỗi phiên.
- AI không phải "search-bot" mà là lớp điều phối: hiểu nhu cầu → nối đúng
  người/dịch vụ → theo dõi tiến trình tương tác.

## 2. Hiện trạng đã verify qua code (2026-11-28)

**ĐÃ CÓ (production, tái dùng bắt buộc):**
- **Realtime Platform P2 — unified conversation layer (đã có từ 2026-09-17):**
  `Conversation` generalized `SubjectType`/`SubjectId` (Order/Delivery/Shop/
  Shipment/JobApplication/Ticket/Custom) + `ConversationParticipant` N-party +
  role codes (`1_Shared/Domain.cs` ~5178-5406) · `RealtimeMessagingService`
  (CoreHub, hook sẵn NotificationCenter + Metering) · `RealtimeController` +
  `MessagingHub`/`TrackingHub`/`ChatHub` (Gateway, per-(subject,initiator)
  threads, `IRealtimeParticipantAuthorizer` per-subject) — tập trung trên
  Gateway PG.
- **AI chat:** `AiChatWidget` + `IAiChatClient` + `PublicTenantAiController`
  (anonymous, rate-limit, session cap, handoff chip AI-P8) — chỉ trên
  storefront `Store.razor` + `Assistant.razor` `/a/{slug}` · channel
  attribution end-to-end (`AiChatChannels` → vanan-ai →
  `MeteringUsageRecord.MetadataJson`) · `IntentRouter` + policy + knowledge
  pipeline (ingest/extract/OCR/web-crawl) trong vanan-ai.
- **Human chat:** `RealtimeChatPanel` (Shop subject) trên storefront +
  `ShopInbox` phía ShopERP.
- **Voice:** `voice-input.js` (STT) đã hardening toàn surface · `vanan-voice`
  WebRTC call (2 chiều Connected E2E) · `tts-reader.js` production
  (card `task_w3d_voice_wiring` chưa làm).
- **Quan hệ:** `MyStoresService` + `MyStoresSection` ("Cửa hàng của tôi" —
  union Orders ∪ Loyalty ∪ AllianceWallet) · `LastInteractionService` /
  `BackToStoreChip` / `khachlink_last_store`.
- **Notification:** `NotificationHttpService` + `Notifications.razor` + unread
  badge (in-app; Web Push chưa có).
- **Community commerce:** `CommunityOrderService` (customer↔shipper chat),
  `NearbyOrders`, `Missions`, `CollaboratorVerification`, `CommunityFund`.

**THIẾU (gap thật):**
- G1 — Kết quả search = list tĩnh, không có conversation action trên card.
- G2 — Không có inbox aggregation phía khách (`ParticipantId = me` cross-
  shop/subject) — conversation data có nhưng không có mặt nhìn "quan hệ".
- G3 — Không có concierge **cross-tenant** — AI chỉ đính vào 1 tenant/storefront.
- G4 — Seam AI↔human: AI sessions ở vanan-ai PG vs human `Conversation` ở
  Gateway PG — chưa có cơ chế unify (handoff chip là bridge sơ khai 1 chiều).
- G5 — Conversation-to-Action: chưa có orchestration intent → booking/order/
  task (cards→cart chỉ có trên storefront AI chat).
- G6 — Community conversation layer (hỏi-đáp gắn nhu cầu kinh tế/HTX).
- G7 — Proactive: có in-app notification, thiếu push channel + consent/frequency
  model + guest reachability.
- G8 — Identity: phần lớn user là guest `deviceId` → relationship graph không
  bền nếu không có L0→L1 upgrade (dependency vào Identity tiered-trust plan).

## 3. Roadmap I0–I6 (đã duyệt)

| Wave | Nội dung | Phụ thuộc | Trạng thái |
|---|---|---|---|
| **I0** | **Assessment 4 deliverable** (§4) — gate quyết định, không phải doc cho đẹp | — | ✅ DONE (Bridge approved) |
| **I1** | **Unified Inbox / Relationship Center** — `ParticipantId=me` query + thread UI trên MyStores | I0 | ✅ SHIPPED — RV 12/12 prod |
| **I2** | **Conversation starters** — `?chat=ai` + nhắn shop + gọi trên result cards; đo Initiation Rate; **kèm T-I5 rate-limit `realtime-public` (🔴 bắt buộc)** | I0 (∥ I1 được) | ✅ SHIPPED — RV 10/10 prod |
| **I3** | **AI Concierge cross-tenant + handoff→human bridge** (theo seam decision I0#2 + threat model I0#3) | I0#2#3 | ✅ SHIPPED — RV 19/19 prod |
| **I4** | **Conversation-to-Action** — intent → booking/order/task qua subject Ticket/JobApplication/Custom (P2 đã reserve). **Spine thực tế: Booking-only** (Ticket/JobApplication chỉ là enum reserve); `ConversationActionLink` + verify-exists + system message | I3 | ✅ SHIPPED — RV 12/12 prod |
| **I4.5** | **Intent routing** — capability flags (`HasBooking`/`HasOfferings`) + keyword classifier + `GET /api/public/search/offerings` + dual-flow chips + `concierge.intent` metering | I4 | ✅ SHIPPED — RV 15/15 prod |
| **UX-C** | **UX Consolidation decision point** — sau khi có Initiation/Repeat data từ I1+I2: quyết định IA conversation-first redesign (đổi home/entry layout listing-first → interaction-first) hay giữ IA hiện tại. Đây là vị trí "đợt nâng cấp UI triệt để" NẾU data ủng hộ — không redesign mù trước khi có KPI input. | data từ I1+I2 | ✅ **KEEP IA** (2026-11-29) — `docs/AI/tasks/interaction_ecosystem/ux_c_decision.md`; re-check ~12-13 |
| **I5** | **Community conversation** trên nền community commerce có sẵn — scope chặt nhu cầu kinh tế/HTX, KHÔNG social feed | I4 + scope decision user | ⬜ |
| **I6** | **Proactive (push + consent/frequency) + Voice/Video** | Identity L0→L1 + push infra | ⬜ |

**Rolling cards:** chỉ viết card chi tiết cho wave kế tiếp khi wave trước xong
hoặc đủ data — card viết quá sớm sẽ stale (I4 phụ thuộc quyết định seam I3,
I6 phụ thuộc tiến độ Identity + push). I0 xong → viết I1+I2 ngay.

**Gate rule mỗi wave:** tests xanh + guard-check + deploy + RV sweep-first
(Playwright/production probe theo `.devin/rules/runtime-verification.md`) +
KPI instrumented trước khi gọi DONE.

## 4. I0 — Assessment (4 deliverable)

| # | Deliverable | Trả lời câu hỏi | Đầu ra dùng cho |
|---|---|---|---|
| 1 | **Interaction Gap Matrix** | 10 entry point × (journey hiện tại · capability có sẵn · phải đọc/navigate bao nhiêu trước khi được tương tác · reusable component · backend cần thêm · risk tenant-isolation) — mỗi ô gắn evidence file:line, phân biệt verified vs assumed | I1+I2 card |
| 2 | **Seam decision AI↔human** | Unified inbox gộp AI sessions không? Federation (query 2 nguồn merge theo customer) vs Bridge (handoff tạo human `Conversation` + link `sessionRef` — nâng cấp handoff chip AI-P8). Kèm quyết định cấu trúc data + ai own thread | I3 card |
| 3 | **Threat model cross-tenant** | Concierge + inbox aggregation: knowledge scoping (public+approved only), PII guest, rate limit, identity spoof deviceId — mượn pattern T1/T5/T6 tenant-ai | I3 card |
| 4 | **Roadmap + KPI mapping** | Map 7 KPI (Initiation/Connection/Resolution/C2T/Repeat/First-Response/Meaningful-Interactions) lên metering `MetadataJson` channel attribution đã có — xác định event nào cần thêm | mọi wave |

## 5. Quyết định thiết kế khung (đề xuất ở I0, chốt khi viết card)

0. **Seam AI↔human = Bridge — USER APPROVED 2026-11-28.** Link không mirror:
   handoff → ensure shop `Conversation` + `ExternalRef`/`AiConversationLink`
   trỏ `ai-session:{sid}`; staff xem AI history on-demand qua session-messages
   endpoint; AI-only sessions KHÔNG vào customer inbox v1. Federation từ chối:
   AI session không lưu identity (SessionId client-supplied) → không join được
   theo customer mà không sửa 4 hệ. Detail: `i0_ai_human_seam.md`.
1. **Tái dùng bắt buộc:** mọi conversation PHẢI đi qua `Conversation`/`ChatMessage`
   + `RealtimeMessagingService` + `RealtimeController` — CẤM hệ tin nhắn mới.
   Mọi tenant/member search PHẢI qua `ITenantSearchService` (anti-drift W3-2d).
   Mọi AI surface PHẢI qua `IAiChatClient`/`AiChatWidget` + channel attribution.
2. **Inbox aggregation = query + UI trên infra có sẵn**, không phải hệ thống
   mới: `ConversationParticipants WHERE ParticipantId = me` trên Gateway PG
   (PG trung tâm, không vấn đề cross-instance data).
3. **Concierge cross-tenant** chỉ đọc public+approved knowledge (pattern
   `GetPublicChunksAsync`) + search APIs đã có — tuyệt đối không lộ knowledge
   nội bộ tenant A cho guest của tenant B.
4. **Conversation-to-Action** dùng subject P2 đã reserve (Ticket/JobApplication/
   Custom) — mỗi action-type = 1 mini-audit trước khi viết card con (booking
   vs job vs supplier khác nhau).
5. **I5 scope chặt:** "hỏi-đáp gắn nhu cầu kinh tế" (job, nhà cung cấp, HTX) —
   KHÔNG social feed/Facebook-lite. Cần user approve scope trước card.
6. **I6 dependencies ghi tường minh:** proactive outreach cần durable identity
   (guest deviceId unreachable) + Web Push infra — phụ thuộc Identity
   tiered-trust plan đang chạy, không block trước đó.

## 6. KPI (đo qua metering MetadataJson — infra đã có)

- Conversation Initiation Rate — % session mở được ít nhất 1 conversation
- Human Connection Rate — % conversation tới được người thật (handoff/shop reply)
- Conversation Resolution Rate — % nhu cầu được giải quyết (proxy: action taken)
- Conversation-to-Transaction Rate — % conversation → order/booking/task
- Repeat Interaction Rate — % user quay lại tương tác trong N ngày
- Median First Response Time — AI + human
- Meaningful Interactions/User — KHÔNG tối ưu số tin nhắn thô (anti-vanity)

## 7. Risk & ràng buộc

- **R1 Phạm vi lớn:** plan này chạm ~10 surface — mỗi wave phải nhỏ, RV được,
  không big-bang. Reject mọi PR "conversation-first redesign" một lần.
  **UI overhaul triệt để cũng thuộc R1:** UI work được phân phối per-wave
  (I1 inbox UI · I2 card actions + concierge mount · I3 handoff UX); quyết
  định IA redesign hoành tráng gom vào gate **UX-C** sau khi có data I1+I2 —
  redesign trước KPI = redesign mù + confound measurement (không biết KPI đổi
  do interaction-model hay do giao diện). Nếu UX-C kết luận redesign: cần
  card riêng + design input (IA, design system, per-instance theming
  TenantSettings đã có) + RV sweep từng surface.
- **R2 Identity guest:** nếu Relationship Center đẩy trước L0→L1, quan hệ sẽ
  reset khi user mất device — accept tạm cho guest, nói rõ trong UI/copy.
- **R3 AI↔human seam:** quyết định sai ở I0#2 sẽ đắt nhất để sửa — ưu tiên
  bridge (nhẹ hơn federation) trừ khi audit chứng minh ngược lại.
- **R4 Community scope creep:** I5 không được biến thành mạng xã hội — mọi
  community surface phải neo vào nhu cầu kinh tế (order/job/supplier/HTX).
- **R5 Metering cost:** concierge cross-tenant = nhiều LLM call hơn — cần
  rate-card + degrade path trước I3 (G7 pattern đã có).
- **R6 UX clutter:** "conversation-first" ≠ nhồi nút/chat icon mọi card — 1
  primary action + context menu, A/B đo Initiation Rate.
