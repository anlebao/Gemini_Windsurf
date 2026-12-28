# Runbook: Bật Voice Call cho tenant (`Voice_Call_Enabled`)

> **Nguồn:** comms-matrix `task_card_05_voice_ops_enablement.md` (gap G6, audit 2026-12-29)
> **Phạm vi:** bật call 1-1 shipper↔buyer, staff↔customer trong chat — rollout **per-tenant**, KHÔNG bật mặc định (phí metering + abuse surface).
> **Nguyên tắc:** runbook này viết từ code/config trong repo. Mọi mục cần kiểm tra trên môi trường chạy thật được đánh dấu **TODO (ops)** — agent không inspect được env đang chạy.

---

## 0. Kiến trúc tóm tắt (để hiểu dependency)

- Voice service: `10_Voice/vanan-voice` (image `ghcr.io/anlebao/vanan-voice`), listen **5070**, health `GET /v1/health`, SignalR hub **`/hubs/voice`**.
- Voice service **đọc trực tiếp PG** của Gateway (`Voice__GatewayDb`) để chạy `ContextVerifySql` (fail-closed: SQL không trả row → deny call) + `Voice__DisplayNameSql`.
- Client (KhachLink /order-tracking, ShopERP ShopInbox) connect `/hubs/voice` qua public URL cấu hình ở ShopERP/Gateway: `Voice__ServiceUrl`, `Voice__HubUrl`.
- WebRTC P2P: cần TURN khi 2 đầu khác NAT (4G ↔ wifi). Media trực tiếp P2P — voice service chỉ signaling + state machine + metering.

## 1. Checklist bật call cho 1 tenant (theo thứ tự)

### Bước 1 — Voice container chạy + healthy

- [ ] `docker ps` thấy service `voice` Up; healthcheck pass. **TODO (ops)**
- [ ] `curl -fsS http://<voice-host>:5070/v1/health` → 200. **TODO (ops)**
- [ ] SignalR negotiate: `POST https://<voice-domain>/hubs/voice/negotiate` → 200/401 (không phải 404/502 = route tồn tại). **TODO (ops)**
- [ ] Biến bắt buộc đã set trong env voice container — TODO (ops) verify bằng `docker inspect <voice> --format '{{json .Config.Env}}'`:
  - `Jwt__Secret` / `Jwt__Issuer=VanAnShopERP` / `Jwt__Audience=VanAnApi` — **phải khớp** JWT của Gateway/ShopERP (call signal đi qua JWT chung).
  - `Voice__GatewayDb` — connection string tới PG `VanAnCoreHub` (bắt buộc cho ContextVerifySql).
  - `Voice__ShopErpBaseUrl` — nội bộ tới shoperp (vd `http://shoperp:80`).
  - `Voice__CorsOrigins` — đủ origin client (KhachLink PWA + ShopERP app).
  - `Voice__DbPath=/app/data/voice.db` + volume `voice_data` mounted.

### Bước 2 — `Voice__ContextVerifySql__*` pins đúng env

appsettings default (`10_Voice/vanan-voice/src/VanAn.Voice.Api/appsettings.json`) đã có sẵn SQL cho `chat`, `chat:counterpart`, `chat:guestcounterpart`, `shop`, `shop:counterpart`, `priority` — nhưng env var override **rỗng** sẽ nuốt default.

- [ ] Dump env voice container (prod + demo) → list `Voice__ContextVerifySql__*` thực tế. **TODO (ops)**
- [ ] Bắt buộc có hiệu lực (từ env HOẶC appsettings default, không được override rỗng):
  - `Voice__ContextVerifySql__chat` — shipper↔buyer (Order), staff↔customer (Shop threads).
  - `Voice__ContextVerifySql__chat:counterpart` — resolve đầu kia khi callee không rõ.
  - `Voice__ContextVerifySql__priority` — concierge grant (demo compose đã pin tường minh, `deploy/demo/docker-compose.demo.yml` line ~482).
  - `Voice__ContextVerifySql__chat:guestcounterpart` — guest caller path.
- [ ] Verify không có key nào set thành `""` hoặc whitespace trong env (override rỗng = context đó deny mọi call). **TODO (ops)**

| Context | Ai gọi ai | Nguồn SQL hiện tại | Trạng thái |
|---|---|---|---|
| `chat` | shipper↔buyer (Order subject), staff↔customer (Shop subject) | appsettings default — **verify env không override rỗng** | TODO (ops): test xuyên NAT |
| `chat:counterpart` | resolve callee trong cùng conversation | appsettings default | TODO (ops) |
| `chat:guestcounterpart` | guest → counterpart | appsettings default | TODO (ops) |
| `priority` | concierge staff↔VIP (call grant) | pinned tường minh trong demo compose; **prod: verify** | đã RV demo 2026-12-21 |
| `shop` / `shop:counterpart` | shop-scoped contexts | appsettings default | TODO (ops) |

### Bước 3 — Metering

Voice ghi usage + check deny-gate qua metering (`8_Metering`). Codes thực tế trong `CallService.cs` (line ~557-580):

- Service codes: **`voice.call`** (per call) + **`voice.minute`** (per phút, ceil) — audio; `video.call` / `video.minute` cho video call.
- Caller identity: `Metering__CallerId=voice`, `Metering__CallerKey=${METERING_KEY_VOICE}`.
- `Metering__BaseUrl=http://metering:5050/` (compose nội bộ).

Checklist:

- [ ] `METERING_KEY_VOICE` có trong secrets của env (demo/prod) — voice container env có `Metering__CallerKey` non-empty. **TODO (ops)**
- [ ] Rate-card `voice.call` + `voice.minute` tồn tại trong metering DB cho tenant's pricing. Lưu ý: service code không biết → `MeterOnly` (deny=false, usage vẫn ghi) nên thiếu rate-card **không chặn call nhưng mất pricing**. **TODO (ops)**
- [ ] Ví tenant đủ số dư / quota — `CheckAsync` trả `Deny=true` → caller nhận `CallFailed` (`MeteringDenied`). Confirm deny-gate hoạt động đúng kì vọng (ví cạn = chặn call). **TODO (ops)**
- [ ] Fail-open hiểu đúng: metering chết/timeout → call vẫn đi (by design G9, cached check 30s). Không cần action, chỉ ghi nhận cho incident triage.

### Bước 4 — TURN (bắt buộc cho call xuyên NAT)

Demo compose cố tình để trống (`docker-compose.demo.yml` line ~467: "TURN secrets để trống: demo LAN/tunnel không qua NAT relay"). Prod cần coturn tự host hoặc managed TURN.

Config keys (`appsettings.json` section `TURN`, env prefix `Turn__`):

- [ ] `Turn__PublicHost` — host public của TURN server (vd `turn.timlathay.com`). **TODO (ops)**
- [ ] `Turn__UdpPort` (default 3478), `Turn__TcpPort` (3478), `Turn__TlsPort` (5349).
- [ ] `Turn__Secret` — shared secret cho TURN REST credential (time-limited). **TODO (ops)**
- [ ] `Turn__Realm` — realm coturn (vd `timlathay.com`).
- [ ] `Turn__CredentialTtlSeconds` (default 1800).
- [ ] Mở port UDP/TCP 3478 (+ TLS 5349 nếu dùng) trên firewall của TURN host; relay port range coturn (`min-port`/`max-port`) cũng phải mở. **TODO (ops)**
- [ ] Verify ICE trả về có candidate `relay` — trong log voice hoặc `about:webrtc`/`chrome://webrtc-internals` phía client. **TODO (ops)**

### Bước 5 — Bật flag per-tenant

- [ ] ShopERP → `/settings/shop-features` → bật **Voice_Call_Enabled** cho tenant (default `false`, `ShopFeatureSettingsEntity`, migration `AddVoiceCallToggle`).
- [ ] Hoặc API settings tương đương nếu ops automation. Flag này điều khiển nút call trong chat panel (KhachLink `ChatPanel.razor`, ShopERP `ShopInbox.razor`).

### Bước 6 — Runtime Verification (RV)

- [ ] **Buyer → Shipper**: KhachLink `/order-tracking` → chat panel → nút call → shipper app nhận ring → answer → audio 2 chiều. **TODO (ops)**
- [ ] **Staff → Customer**: ShopERP `ShopInbox` → thread khách → call → khách (KhachLink) nhận ring. **TODO (ops)**
- [ ] **Cross-NAT thật**: 1 máy 4G ↔ 1 máy wifi mạng khác → call connect (không rơi vào failed sau ICE timeout ~15s `Voice__IceTimeoutSeconds`). **TODO (ops)**
- [ ] Permission negative: user không phải participant của conversation → call bị deny (ContextVerifySql fail-closed). **TODO (ops)**
- [ ] Missed-call: callee không bắt sau `Voice__RingTimeoutSeconds` (30s) → record missed call hiện trong chat/history. **TODO (ops)**
- [ ] Metering event: sau call kết thúc, `voice.call` (+ `voice.minute` nếu >0s) xuất hiện ở metering usage. **TODO (ops)**

## 2. Khi nào KHÔNG bật

- Tenant chưa có metering rate-card `voice.*` → usage chỉ MeterOnly (không thu phí được) — quyết định business trước.
- TURN chưa provision mà user base dùng 4G nhiều → tỉ lệ fail cao, đừng bật.

## 3. Rollback

- Tắt `Voice_Call_Enabled` tại `/settings/shop-features` — nút call biến mất ngay, không cần restart.
- Nếu voice service lỗi toàn cục: scale container về 0; flag tắt = surface đóng hoàn toàn (fail-closed).

## 4. Tham chiếu file

| Thứ | File |
|---|---|
| Voice API config | `10_Voice/vanan-voice/src/VanAn.Voice.Api/appsettings.json` |
| Call state machine + metering ingest | `10_Voice/vanan-voice/src/VanAn.Voice.Api/Services/CallService.cs` |
| Metering client (fail-open, cache 30s) | `10_Voice/vanan-voice/src/VanAn.Voice.Api/Services/MeteringClient.cs` |
| Demo compose pins | `deploy/demo/docker-compose.demo.yml` (service `voice`, ~line 466) |
| Tenant flag | `3_CoreHub/Infrastructure/Entities/ShopFeatureSettingsEntity.cs` (`Voice_Call_Enabled`) |
| Settings UI | `5_WebApps/ShopERP/Components/Pages/Settings/ShopFeatures.razor` |
| Entry points call | `5_WebApps/KhachLink/Pages/OrderTracking.razor` + `Components/ChatPanel.razor`; `5_WebApps/ShopERP/Components/Pages/Community/ShopInbox.razor` |
| Task card | `docs/AI/tasks/comms_matrix/task_card_05_voice_ops_enablement.md` |

## 5. Evidence cần thu thập khi thực hiện (điền khi ops chạy)

- [ ] Env dump `Voice__ContextVerifySql__*` trên prod + demo. **TODO (ops)**
- [ ] List metering rate-cards `voice.*` / `video.*`. **TODO (ops)**
- [ ] Kết quả call xuyên NAT (pass/fail + TURN config đã dùng). **TODO (ops)**
