# TASK CARD: I0 — Interaction Ecosystem Assessment

> Created: 2026-11-28 · Updated: 2026-11-28 · Status: **✅ 4/4 DELIVERABLES DONE — chờ user review → viết card I1+I2**
> Master plan: `docs/AI/plans/interaction-ecosystem-master-plan.md` (APPROVED)
> Mode: **ANALYZE + viết deliverable docs** — KHÔNG sửa code production.

## Mục tiêu

Sinh 4 deliverable làm gate quyết định cho I1–I6. Mỗi claim PHẢI gắn evidence
file:line từ codebase; phân biệt rõ `verified` vs `assumed-needs-verify`.
KHÔNG viết task card I1+ trước khi deliverable 1–4 xong.

## Deliverable 1 — Interaction Gap Matrix

File: `docs/AI/tasks/interaction_ecosystem/i0_gap_matrix.md`

Audit 10 entry point, mỗi điểm điền các cột:

| Cột | Nội dung |
|---|---|
| Journey hiện tại | User vào → thấy gì → làm gì (theo code, không theo giả định) |
| Interaction capability có sẵn | chat AI? chat human? voice call? voice search? notification? (verified) |
| "Đọc bao lâu trước khi được tương tác" | đếm bước nav/scroll trước khi tới được conversation surface |
| Reusable component | component/service production có thể gắn ngay |
| Backend cần thêm | endpoint/service/query thiếu — phân loại: missing vs existing-but-incomplete |
| Risk | tenant-isolation, PII, rate-limit, guest-identity |

Entry points bắt buộc: ① KL Home `/` (4 instances — lưu ý shopai default store
mode mới) ② KL `/stores` ③ KL `/products` ④ storefront `/store/{slug}`
⑤ KL Profile + MyStores ⑥ KL `/a/{slug}` assistant ⑦ timlathay.com `/`
(Directory SSR) ⑧ timlathay.com `/stores` ⑨ Notifications ⑩ hoptacxa portal.

Checklist verify (không tin tưởng, đi đọc code):
- [ ] `AiChatWidget` mount ở những page nào NGOÀI Store.razor/Assistant.razor
- [ ] `RealtimeChatPanel`/ChatPanel mount surface nào — có entry từ list không
- [ ] `ChatMessage`/`Conversation` có unread/last-message fields cho inbox preview chưa
- [ ] Query `ConversationParticipants WHERE ParticipantId` có index/index cần thiết
- [ ] `RealtimeController` endpoint nào trả "my conversations" (chưa có → note)
- [ ] Voice call entry point nào ngoài storefront chat
- [ ] NotificationCenter: event nào đã emit, delivery channel nào
- [ ] `?chat=ai` deep-link hoạt động trên storefront — verify param plumbing
- [ ] Directory SSR có mount được `AiChatWidget` không (UI.Platform RCL — check)
- [ ] Booking/order entry nào từ conversation surface hiện có

## Deliverable 2 — Seam decision AI↔human

File: `docs/AI/tasks/interaction_ecosystem/i0_ai_human_seam.md`

Câu hỏi trung tâm: **unified inbox có gộp AI sessions không và bằng cách nào?**

| Option | Cơ chế | Ưu | Nhược | Chi phí |
|---|---|---|---|---|
| A — Federation | Inbox query cả Gateway PG (`Conversation`) + vanan-ai (`ConversationSession`) merge theo customer | Không di chuyển data; AI thread giữ nguyên schema | 2 query + merge logic; unread/preview 2 chuẩn; vanan-ai không có customer-participant model | ? |
| B — Bridge | Handoff/chat-AI tạo `Conversation` subject `Custom`/`Shop` trên Gateway, link `sessionRef` → human thread tiếp nối AI thread | 1 inbox duy nhất; participant model chuẩn P2; notification/metering tái dùng | AI-only chats cần mirror sang Gateway? data kép? | ? |

Phải trả lời trong doc:
- [ ] Handoff chip AI-P8 hiện làm gì chính xác (đọc code — create gì? link gì?)
- [ ] `ConversationSession`/`ConversationMessage` (vanan-ai) có fields nào map
      được sang `Conversation`/`ChatMessage` không (sender, timestamp, channel)
- [ ] AI-only session cần hiện trong inbox không? (cost: mirror mọi AI chat →
      Gateway = rất đắt; chỉ mirror từ lúc handoff = rẻ hơn)
- [ ] Ai "own" thread sau handoff — staff thấy AI history không (ShopInbox)?
- [ ] Đề xuất option + lý do + rollback path

## Deliverable 3 — Threat model cross-tenant

File: `docs/AI/tasks/interaction_ecosystem/i0_threat_model.md`

Phạm vi: concierge cross-tenant + inbox aggregation + conversation starters.

Mượn khung T1–T13 (`9_TenantAI/vanan-ai` ThreatSuite) — mỗi threat ghi:
asset · attack · control hiện có (evidence) · gap · severity · wave xử lý.

Bắt buộc cover:
- [ ] Cross-tenant knowledge leak — concierge chỉ public+approved chunks
      (`GetPublicChunksAsync` predicate) + public search APIs; KHÔNG tenant-internal
- [ ] Inbox aggregation privacy — customer A không thấy conversation của B
      (`ParticipantId` filter + authorizer — verify `IRealtimeParticipantAuthorizer`
      có subject inbox không, nếu chưa → thêm subject/scope mới)
- [ ] DeviceId spoof — guest identity dễ giả → inbox chỉ trả conversation của
      chính device/token; rate-limit per-device
- [ ] Shop-side PII — staff thấy gì của guest (sđt? chỉ khi L1+)
- [ ] Spam/abuse qua conversation starters — mở Shop chat từ result card = 1
      click → rate-limit create-conversation per device
- [ ] AI→human handoff leak — AI session chứa gì không được đưa vào human thread

## Deliverable 4 — KPI mapping lên metering

File: `docs/AI/tasks/interaction_ecosystem/i0_kpi_mapping.md`

Map 7 KPI (master plan §6) → cách đo bằng infra hiện có:

- [ ] `MeteringUsageRecord.MetadataJson` đã chứa `{channel, sessionRef}` — liệt
      kê event nào cần thêm để đo đủ 7 KPI (vd: `conversation.started`,
      `conversation.human_joined`, `conversation.action_taken`)
- [ ] Service code mới cần đăng ký trong `MeteringServiceCodes` — liệt kê tên đề xuất
- [ ] KPI nào đo được NGAY bằng query DB hiện tại (không cần event mới) —
      vd First Response Time từ `ChatMessage.SentAt`
- [ ] KPI nào KHÔNG đo được chưa — ghi rõ cần gì

## Definition of Done

- [ ] 4 file deliverable viết xong trong `docs/AI/tasks/interaction_ecosystem/`
- [ ] Mọi claim gắn file:line; mục "assumed-needs-verify" liệt kê riêng
- [ ] Seam decision có recommendation rõ ràng (A/B + lý do)
- [ ] Threat model có bảng severity + wave mapping
- [ ] KPI mapping: mỗi KPI có "đo bằng gì / cần thêm gì"
- [ ] User review + approve trước khi viết card I1/I2
- [ ] Commit docs (không code) — message `docs(interaction-eco): I0 assessment`

## Out of scope

- Viết code production (kể cả "chuẩn bị" — đợi card I1)
- Task card I1–I6 (rolling — sau review)
- Community scope decision (I5) — chỉ liệt kê options trong gap matrix
