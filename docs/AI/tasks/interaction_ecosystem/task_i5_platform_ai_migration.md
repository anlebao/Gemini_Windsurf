# TASK CARD: I5 — Concierge → Platform Tenant AI (merge + runtime kill-switch)

> Created: 2026-12-12 · Status: **DONE — prod RV 16/16 PASS (2026-12-13)** · Master plan §3 row I3 (unification)
>
> **Post-RV fix (commit 7a23103f):** "tìm quán trà sữa" bị refuse `ExternalKnowledge` → thêm find-keywords vào `MenuQuery` rules + platform-scoped `IntentRoutes` (Faq/BrandStory → ProductKnowledge; OrderHelp template cho directory surface). Ops: platform wallet 10k credits granted; `gateway-ingest` caller + `TenantAi__PlatformIngestCaller*` wired qua env + CD preserve-fallback; corpus sync 139 items live.
>
> **Progress 2026-12-12:** P0–P5 xong trong 1 session. Guard-check PASSED;
> Core.Tests 9/9 concierge+worker pass; vanan-ai 239/244 (5 fail = Testcontainers,
> Docker off local — env limit). Ops pending: platform wallet grant
> (`POST /v1/wallets/{platformTenantId}/grants`, caller sysadmin) +
> `TenantAi:BootstrapIngestScope` chứa GUID platform trước khi bật flag.
>
> **RV prod 2026-12-12 (commit `49b45807`, CD deployed):** sweep
> `6_Testing/rv-scripts/concierge-platform-rv-sweep.mjs` → **12/12 PASS**
> (widget-config, chat 200 + cards + dedupe + session resume, validation
> negatives, booking intent); Playwright L3: `.vanan-ai-widget` visible, 0
> console errors. **NHƯNG answer = QuotaGate refusal** ("tạm ngưng phục vụ",
> degraded:false) → pipeline live nhưng **BLOCKED chờ platform wallet grant**.
> L3 kill-switch check skip (thiếu admin JWT — manual verify).
> · Depends: I3 ✅ (`task_i3_concierge_handoff_bridge.md` — concierge shipped `1a143cdd`)
> · Supersedes scope của `task_i5_concierge_runtime_toggle` draft (gộp vào đây).
> Inputs bắt buộc đọc trước khi implement:
> `2_Gateway/Controllers/ConciergeController.cs` ·
> `2_Gateway/Controllers/PublicTenantAiController.cs` ·
> `2_Gateway/Services/TenantAiForwarder.cs` ·
> `9_TenantAI/vanan-ai/.../Services/ChatOrchestrator.cs` (9-step pipeline) ·
> `9_TenantAI/vanan-ai/.../Services/ConciergeService.cs` (đối tượng xóa) ·
> `3_CoreHub/Services/BackgroundServiceToggleService.cs` (toggle precedent REQ-1.2) ·
> `i0_threat_model.md` (T-I1/I6/I7/I8/I12) · `i0_kpi_mapping.md`.

## Bối cảnh — vì sao card này tồn tại

Audit so sánh (2026-12-12) xác nhận concierge thua tenant AI ở 3 trục:
1. **Tri thức** — concierge zero corpus (chỉ deterministic search live); tenant AI có
   RAG đầy đủ (`ProductKnowledge` + `KnowledgeDocument` chunks + pgvector).
2. **Linh hoạt** — concierge không ingest được gì; tenant AI có `DocumentIngestRequest`
   + `ProductsBatchRequest` + versioned `TenantAiConfig` + admin pages.
3. **Cost-safety** — concierge không QuotaGate (platform tenant không ví — T-I7);
   tenant AI có hard stop qua wallet + degrade 0-LLM.

Kiến trúc backbone ĐÃ đồng nhất (cùng `AiChatWidget`, `TenantAiForwarder`,
vanan-ai, `GeminiChatClient`, `ConversationSession/Message`, metering codes) —
phần song song chỉ là 2 pipeline. Card này **xóa pipeline concierge, nâng
`PlatformTenant` thành tenant hạng nhất trong vanan-ai**, unify hoàn toàn.

## Quyết định — ĐỀ XUẤT (chờ duyệt từng dòng)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q-I5-1 | Platform tenant xử lý QuotaGate? | ✅ **(a) Tạo platform wallet + daily budget** — QuotaGate hoạt động bình thường → giải luôn cost-safety gap. Chi phí: wallet provisioning + rate-card platform. Alt (b) bypass QuotaGate cho PlatformTenant → giữ nguyên gap, KHÔNG recommend. |
| Q-I5-2 | Corpus platform nạp từ đâu? | ✅ **Sync job Gateway → vanan-ai**: `FeaturedProducts` + tenant store profile (name/address/desc) → `ProductsBatchRequest`/`DocumentIngestRequest` của PlatformTenant, ctx qua `TenantAiForwarder` mới (ingest scope). Mirror đúng dữ liệu public search → anti-drift. |
| Q-I5-3 | Cards (store/offering/product) từ đâu? | ✅ **Giữ deterministic search hiện tại** — Gateway vẫn chạy `ITenantSearchService`+`IFeaturedProductSearchService`+offerings cho structured cards. LLM answer từ `/v1/chat` (RAG corpus). Hai nguồn mirror nhau → nhất quán; cards giữ T-I8 guarantee. |
| Q-I5-4 | Admin pages "Platform AI"? | ✅ Reuse 6 component `/admin/tenant-ai/*` — thêm route variant `/admin/platform-ai/*` (SystemAdmin, context cố định `PlatformTenant`, KHÔNG RequireTenantAccess). KHÔNG fork component — parameterize tenantId. |
| Q-I5-5 | Runtime kill-switch? | ✅ Entry `"AiConcierge"` trong `BackgroundServiceToggleService.KnownServices` (SystemSettings key `BackgroundServices:EnableAiConcierge`, missing-row=ON — giữ hành vi hiện tại, zero seed). Gate cả `Chat` lẫn `widget-config`. |
| Q-I5-6 | Handoff chip trên platform? | ✅ Force `OfferHandoff=false` cho PlatformTenant — không có human staff platform-level (tenant AI có, concierge không). |
| Q-I5-7 | Migrate hay cut-over? | ✅ **Song song rồi xóa**: P1–P4 dựng path mới, flag `Concierge:UsePlatformPipeline` (config) switch upstream `/v1/concierge/chat` → `/v1/chat`; parity xong mới xóa legacy. KHÔNG delete trước khi RV. |

## Phases

### P0 — Runtime kill-switch (độc lập, ship trước)

- `BackgroundServiceToggleService.KnownServices` += `("AiConcierge", "AI Concierge (Directory)", "Platform concierge chatbot trên timlathay.com — kill-switch, default ON", "Gateway")`.
- `ConciergeController`: inject `IBackgroundServiceToggleService`; `Chat` +
  `GetWidgetConfig` check `config Concierge:Enabled && toggle.IsEnabledAsync("AiConcierge")`
  → OFF trả `{ aiEnabled:false, "Trợ lý đang tạm nghỉ." }` / `aiEnabled:false`
  (widget tự ẩn ≤30s, zero migration/seed — missing row = ON).
- Tests: toggle OFF → không chạm search/forwarder; config OFF → off kể cả toggle ON.

### P1 — Platform tenant = tenant hạng nhất (vanan-ai + ops)

- Seed `TenantAiConfig` + `AiPolicy` (defaults, refused-topics platform phù hợp)
  + `IntentRoutes` cho `PlatformTenant` — per Q-I3-3 seed qua ops; verify rows
  tồn tại trên prod trước khi P2.
- **Q-I5-1**: nếu (a) — provision platform wallet + rate-card (metering subsystem,
  đọc `.devin/rules/metering.md` trước khi code); nếu (b) — short-circuit
  `QuotaGate.EvaluateAsync` khi `tenantId == PlatformTenant` → Allow.
- `OfferHandoff=false` cho PlatformTenant (Q-I5-6) — override trong orchestrator
  hoặc response mapping.

### P2 — Platform corpus ingest

- Gateway worker/job mới: batch `FeaturedProducts` (name/price/owner) +
  tenant store profile → vanan-ai ingest API dưới ctx `PlatformTenant`.
- Cần `TenantAiForwarder` += ingest-scope methods (HMAC ctx signer đã có —
  check scope `knowledge-ingest` trong vanan-ai auth; nếu thiếu → thêm scope
  metadata, mirror P0b pattern).
- Schedule: mỗi N phút + on-write (FeaturedProducts change → enqueue);
  `SyncedAtUtc` hợp lệ để `StaleData` flag hoạt động đúng.
- Platform FAQ/docs: ingest qua admin page P3 (không cần code riêng —
  `DocumentIngestRequest` dùng chung).

### P3 — Admin "Platform AI" surface

- Routes `/admin/platform-ai/*` (SystemAdmin) render cùng component
  `/admin/tenant-ai/*` với tenantId context = `PlatformTenant` (parameterize —
  sửa component nhận context, KHÔNG copy page).
- Gating: ẩn/đổi label mục không áp dụng (vd quota per-tenant nếu chọn Q-I5-1b).
- Backend admin endpoints (`/v1/admin/knowledge/*` v.v.): thêm ctx scope
  platform-admin hoặc chấp nhận ctx tenant=PlatformTenant từ forwarder —
  ANALYZE trước khi chọn, ghi quyết định vào card.

### P4 — Gateway switch + parity

- `ConciergeController.Chat`: sau khi build cards (deterministic — giữ nguyên),
  upstream call chuyển `ConciergeChatAsync` → `forwarder.ChatAsync(PlatformTenantId, ...)`
  qua flag `Concierge:UsePlatformPipeline` (default OFF → deploy an toàn,
  bật khi sẵn sàng).
- Map response `AiChatResult` → response concierge hiện tại (answer + degraded
  + stores/offerings cards từ deterministic search — cards KHÔNG lấy từ LLM
  productRefs; RAG chỉ viết câu trả lời).
- Intent classifier + metering `concierge.chat`/`concierge.intent` giữ nguyên.
- Session resume endpoint: đổi sang forwarder `/v1/chat/sessions` (cùng
  PlatformTenant) — format giữ nguyên cho widget.

### P5 — Xóa legacy + RV

- Xóa: `ConciergeService` (vanan-ai), route `/v1/concierge/chat`,
  `TenantAiForwarder.ConciergeChatAsync`, `ConciergeUpstreamResponse` +
  `ConciergeContextWireItem` (sau khi switch đã ON ≥1 deploy + RV pass).
- Update `AiChatWidget` channel `directory_concierge` vẫn giữ (attribution).
- RV 5 layers trên prod: widget-config → chat flow → cards → toggle off/on →
  session resume.

## Scope OUT

- KHÔNG đổi tenant AI pipeline cho tenant thật (ChatOrchestrator refactor tối
  thiểu — chỉ thêm branch PlatformTenant nơi bắt buộc: OfferHandoff, quota nếu 1b).
- KHÔNG rate-limit partition hardening (spoof device-id) — tách card riêng
  `task_i6_ratelimit_partition` nếu cần.
- KHÔNG tách `PlatformFeatureToggleService` — reuse `BackgroundServices` infra
  (đã phân tích: over-engineering cho 1 flag).
- KHÔNG đổi `AiChatWidget` UI ngoài gate ẩn/hiện sẵn có.
- KHÔNG migration Domain/DB schema ngoài seed rows PlatformTenant (ops).

## Đường đi dữ liệu (sau khi xong)

```
Widget (timlathay.com) → ConciergeController (Gateway)
  ① toggle gate (≤30s runtime off) + rate-limit + session cap
  ② deterministic search → store/offering cards (giữ T-I8)
  ③ forwarder.ChatAsync(PlatformTenant) → /v1/chat
       → ChatOrchestrator: config → intent → policy → RAG (platform corpus)
         → quota gate (platform wallet) → LLM → validator → persist
  ④ response = LLM answer + deterministic cards
```

## Verify

- [x] Build 0 errors; `guard-check.ps1` pass; tests mới + regression pass.
- [ ] P0: PUT `/api/admin/background-services/AiConcierge` off → widget-config
      `aiEnabled:false` ≤30s; on → lại hoạt động. Có mặt trên `/admin/background-services`.
- [ ] P1: `TenantAiConfig`/`AiPolicy` rows tồn tại cho PlatformTenant; quota
      path theo Q-I5-1 hoạt động (wallet refuse khi hết budget HOẶC bypass đúng).
- [ ] P2: corpus ingest chạy — sản phẩm FeaturedProducts xuất hiện trong
      `ProductKnowledge` của PlatformTenant; stale flag đúng sau `StaleHours`.
- [ ] P4: flag ON → `POST /api/public/concierge/chat` trả answer từ `/v1/chat`
      + cards deterministic; response shape không đổi cho widget.
- [ ] P5: prod RV — chat flow, cards click, toggle, session resume; legacy
      `/v1/concierge/chat` 404 sau cleanup.

## Rủi ro

- **Corpus rỗng/stale** → answer degrade — mitigate: ingest job + `StaleData`
  flag sẵn có; parity check trước khi bật flag P4.
- **PlatformTenant không phải Tenant row thật** — code path nào check tenant
  Active sẽ fail → audit các chỗ join/validate trong ChatOrchestrator + admin
  endpoints (thêm vào ANALYZE checklist).
- **Regression I3 vừa ship** — mitigate: flag-off default, song song, xóa sau RV.
- **Wallet provisioning** phụ thuộc metering subsystem — đọc
  `.devin/rules/metering.md` + confirm rate-card trước P1.
- **Multi-replica Gateway** — toggle cache ≤30s/instance (precedent chấp nhận).
