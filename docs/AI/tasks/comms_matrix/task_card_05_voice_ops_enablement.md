# Task Card #5: Voice call ops enablement — runbook bật call shipper↔buyer/shop↔khách

> **Status:** ✅ MERGED 2026-12-29 (PR #234 → `d6b8b039`) — runbook at `docs/ops/voice-call-enablement.md`; TURN provisioning + live `ContextVerifySql` pins vẫn là ops TODO
> **Priority:** P1
> **Created:** 2026-12-29
> **Master plan:** `docs/AI/tasks/comms_matrix/master_plan.md`
> **Effort:** 0.5 ngày (docs + config verify; TURN provisioning có thể là ops riêng)
> **Gap ref:** G6 (comms audit 2026-12-29)

## Problem

Voice call code-hoàn-chỉnh nhưng có 4 dependency ops chưa được runbook:

1. **Per-tenant flag** `Voice_Call_Enabled` (ShopFeatureSettings) — bật theo tenant, chưa có checklist khi nào/cho ai.
2. **TURN server**: `deploy/demo/docker-compose.demo.yml` để trống TURN secrets ("demo LAN/tunnel không qua NAT relay") → call qua NAT thật (4G ↔ wifi khác mạng) sẽ fail WebRTC. Prod cần coturn/managed TURN + credential.
3. **`ContextVerifySql` pins per env**: demo compose chỉ pin `priority`; `chat` context lấy default `appsettings.json` (baked image) — hoạt động nhưng cần xác nhận **prod** env có pin đúng cả `chat` + `chat:counterpart` (+ `priority` cho concierge) và không bị override rỗng.
4. **Metering**: voice tính phí call qua `Metering__CallerKey` — kiểm tra rate-card `voice.*` tồn tại cho tenant trước khi bật (call fail `MeteringDenied` nếu thiếu).

## Runbook (deliverable của card này — viết vào `docs/ops/voice-call-enablement.md`)

### Bật call cho 1 tenant

1. Verify voice container chạy + healthy (`/hubs/voice` negotiate 200).
2. Verify `Voice:ContextVerifySql` có ít nhất `chat` + `chat:counterpart` trong env config của tenant's env (không chỉ appsettings default — kiểm tra env var override).
3. Verify metering: rate-card `voice.call` (hoặc tên thực tế trong MeteringService) tồn tại + caller key `METERING_KEY_VOICE` đúng + quota.
4. TURN: provision coturn (hoặc managed) → set `Turn__*` secrets → RV call xuyên NAT (máy 4G ↔ wifi).
5. Bật `Voice_Call_Enabled=true` cho tenant (ShopERP `/settings/shop-features` hoặc API).
6. RV: buyer gọi shipper từ `/order-tracking` chat panel; staff gọi khách từ ShopInbox → verify permission, counterpart resolution, metering event, missed-call record.

### Checklist các context đang có

| Context | Ai gọi ai | SQL pin | Trạng thái |
|---|---|---|---|
| `chat` (Order/Shop conversations) | shipper↔buyer, staff↔customer | appsettings default — **verify env không override rỗng** | cần test xuyên NAT |
| `priority` (concierge grants) | concierge staff↔VIP | pinned demo + prod? | đã RV demo 12-21 |

### Không làm

- Không bật flag mặc định — rollout per-tenant có ý thức (phí metering + abuse surface).
- Không đổi code — card này pure ops/docs (nếu phát hiện SQL default thiếu `chat` trên prod → tách fix nhỏ).

## Evidence cần thu thập khi làm

- [ ] `docker inspect`/env dump voice container trên prod + demo — list `Voice__ContextVerifySql__*` thực tế
- [ ] Metering rate-cards liên quan voice
- [ ] Test call xuyên NAT 2 mạng thật (ghi lại pass/fail + TURN config đã dùng)
