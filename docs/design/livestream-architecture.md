# Livestream HLS Bán Hàng — Kiến trúc & cách thức hoạt động

> **Spec:** `docs/specs/SRS_Livestream_HLS_BanHang_v1.0.md` (D1–D12) · `docs/specs/SRS_Livestream_SellerUX_v1.0.md` (Grove QR + signal poll) · **Plan:** `docs/AI/plans/livestream-hls-master-plan.md`
> **Trạng thái:** Production-deployed 2026-11-30 · media host `vanan-live` (34.142.181.60, asia-southeast1-b)
> Cập nhật: 2026-12-01 (governance gate `73525a1e` + seller-UX `a70bb1dc`) · Nguồn: code + deployment thật — không phải thiết kế trên giấy

---

## 1. Nguyên lý thiết kế

Use-case: "quán live bán hàng, khách chỉ xem + chat" → **HLS thắng SFU/WebRTC** vì:

- Không cần sub-second latency (8–15s chấp nhận được cho bán hàng)
- Segments `.ts`/`.m4s` là static files → **đẩy bandwidth qua CDN được** (viewer gần như vô hạn, chi phí ~0)
- Không cần SFU theo dõi từng viewer → ops đơn giản

**Control plane tách khỏi media plane:** session/key/billing/chat ở Gateway + CoreHub; media ingest/relay thuần ở `vanan-live`. Media server **không giữ state nghiệp vụ** — nó chỉ báo sự kiện (webhook) cho Gateway.

**Liveness = webhook truth (D4):** nút client không đáng tin — phiên chỉ `Live` khi mediamtx báo `publish`, `Ended` khi `unpublish`. Seller tắt app/mất mạng → stream tự end + chốt phí → anti-fraud billing đúng theo thời gian phát thật.

## 2. Topology triển khai

```
                    ┌──────────────────────────────────────────────────┐
                    │              vanan-live (e2-small)               │
 Seller (Larix/OBS) │                                                  │
  RTMP :1935 ──────►│  mediamtx 1.15.3-ffmpeg  ──► HLS muxer :8888    │
                    │     │                      (LL-HLS: seg 2s,     │
                    │     │ API :9997               part 200ms)        │
                    │     │ (VPC-internal,              ▲             │
                    │     │  authHTTPExclude:api)       │             │
                    │     └─ auth/publish/unpublish     │ proxy       │
                    │        HTTP hooks ─────────┐      │             │
                    │                            │   nginx :80/:443   │
                    │                            │   live.timlathay  │
                    └────────────────────────────│──────┼─────────────┘
                                                 │      │
                        VPC/public HTTP          ▼      ▼
                    ┌──────────────────────────────────────────────────┐
   Viewer HTTPS ───►│         vanan-gateway (136.85.94.119)            │
   /api/livestreams │  LivestreamsController ──► CoreHub               │
   /hubs/liveChat   │    ├─ LivestreamService (session/key/liveness)   │
                    │    ├─ LiveChatHub + LiveChatService (chat+count) │
                    │    ├─ LivestreamWatchdogService (>3h auto-end)   │
                    │    ├─ IMeteringClient → vanan-metering           │
                    │    └─ PG: livestream_sessions                    │
                    └──────────────────────────────────────────────────┘
```

| Thành phần | Vai trò | Ghi chú triển khai |
|---|---|---|
| `bluenviron/mediamtx:1.15.3-ffmpeg` | RTMP ingest → LL-HLS remux | **Phải dùng `-ffmpeg` variant** — image base là scratch, thiếu `sh`/`wget` cho hooks + healthcheck |
| `nginx` trên vanan-live | TLS `live.timlathay.com` + proxy `/hls/` → :8888 | CORS `*` cho hls.js; ACME webroot cho cert renew; cert certbot standalone ở `/etc/letsencrypt` |
| Gateway | Control plane + hooks receiver | `Livestream__WebhookSecret` env |
| KhachLink `/live/{id}` | Viewer page: hls.js player + chat + pinned products + viewer count | hls.js qua CDN script tag — không thêm dependency build |
| ShopERP `/live` | Seller console: tạo phiên, **QR Grove + deep-link Larix** (ẩn rtmp/key khỏi seller), signal badge auto-poll, pin products, end-live | InteractiveServer; thiết lập thủ công (OBS) giấu trong `<details>` |
| ShopERP `/admin/livestreams` | SystemAdmin console: global kill-switch + per-tenant grants + live monitor + force-end | `LivestreamAdmin.razor` + `LivestreamAdminApiClient` |
| `LiveChatHub` (`/hubs/liveChat`) | Broadcast chat + `ViewerCount` + pinned updates; **viewer counting** qua connection tracking | Group `live_{id}`; join no-auth (D9 guest readonly) |

## 3. Luồng hoạt động chi tiết

### 3.1 Tạo phiên (seller)

```
ShopERP /live ──JWT──► POST /api/livestreams ──► LivestreamService.CreateAsync
                                                    ├─ flag Livestream_GlobalEnabled gate (kill-switch, default OFF)
                                                    ├─ flag Livestream_Enabled gate (admin-grant per tenant)
                                                    ├─ sinh session (status=Draft)
                                                    ├─ sk_{random} → SHA-256 hash lưu DB
                                                    │   (plaintext key trả về 1 lần duy nhất)
                                                    └─ trả { publishUrl, playbackUrl }
```

`StreamKeyHash` unique-indexed; DB không giữ plaintext (rotation = hash mới).

**Seller UX (SRS_Livestream_SellerUX FR-UX1):** seller không bao giờ thấy `publishUrl`/`sk_` trực tiếp. `LivestreamGroveLink.BuildUrl(publishUrl, connName)` (CoreHub, static, 12 tests) build **Larix Grove deep-link**:

```
larix://set/v1/?conn[][url]=<escaped publishUrl>&conn[][name]=VanAn%20Live{xxxxxx}
   &conn[][overwrite]=on&conn[][active]=on&conn[][mode]=va
   &enc[vid][res]=1280x720&enc[vid][fps]=30&enc[vid][bitrate]=1500
   &enc[vid][format]=avc&enc[vid][keyframe]=2&enc[vid][adaptiveBitrate]=1
   &enc[aud][bitrate]=128&enc[aud][channels]=2&enc[aud][samples]=48000
```

`LiveControl.razor` render QR bằng endpoint có sẵn `GET /api/orders/order-qr?url={groveUrl}` (server-side `IQrCodeService` PNG — reuse pattern `OrderQr.razor`, auth-gated cùng trang) + nút `href={groveUrl}` cho seller mở trang trên chính điện thoại. Encoder preset **khóa trong QR** — seller không tự chọn res/bitrate (O4). Chỉ hiện khi `_keyOnce` non-empty (sau create/rotate — key chỉ hiện 1 lần). OBS/manual setup giấu trong `<details>`.

**Signal badge (FR-UX2):** khi session `created`, page chạy `PeriodicTimer(5s)` poll `GET /api/livestreams/active` — publish webhook → status `live` → badge "⏳ Chưa nhận tín hiệu" tự chuyển "🔴 Đã nhận tín hiệu — ĐANG PHÁT" (không cần F5). Poll bounded 30 phút + nút "Kiểm tra tín hiệu" manual; `@implements IDisposable` hủy CTS khi rời trang.

### 3.2 Publish — 2 hook của mediamtx

**Hook 1 — auth (`authHTTPAddress`, mọi action trừ `read`):**

```
mediamtx POST → {GATEWAY}/api/livestreams/hooks/auth?hook_secret=SECRET
    body: {action:"publish", path:"live/{sessionId}", protocol:"rtmp", query:"secret=sk_..."}
→ VerifyPublishAsync:
    ├─ hook_secret fixed-time compare (fail-closed — không set secret = deny)
    ├─ action=read → allow (nhưng đã exclude ở mediamtx nên không gọi tới)
    ├─ path → session lookup; key hash compare constant-time
    ├─ flag Livestream_GlobalEnabled ON (kill-switch)
    ├─ flag Livestream_Enabled ON
    ├─ FREE QUOTA: monthUsed < 100ph → allow
    └─ monthUsed ≥ 100ph → ví check qua IMeteringClient (deny nếu không đủ)
→ 2xx = allow publish / non-2xx = mediamtx reject kết nối
```

**Hook 2 — publish event (`runOnReady` trên path `~^live/`):**

```
wget POST → {GATEWAY}/hooks/publish   → session.status = Live, StartedAt=now
wget POST → {GATEWAY}/hooks/unpublish → session.Ended, AccrueMinutes, ReportViewerPeak
```

`runOnReady`/`runOnNotReady` chạy `sh -c "wget ..."` — shell expansion env (`$GATEWAY_INTERNAL_URL`, `$LIVE_HOOK_SECRET`, `$MTX_PATH`, `$MTX_QUERY`); `|| true` để fire-forget không block stream.

### 3.3 Viewer playback

```
KhachLink /live/{id}
  ├─ GET /api/livestreams/{id} → playbackUrl + session info (public, AllowAnonymous)
  ├─ hls.js → https://live.timlathay.com/hls/{id}/index.m3u8 → nginx → mediamtx :8888
  │    (read action excluded khỏi auth — public by design D9)
  ├─ SignalR /hubs/liveChat join group live_{id} (no-auth) → nhận chat + ViewerCount
  ├─ Chat send: POST /api/livestreams/{id}/chat (customer JWT — guest chỉ đọc)
  └─ Pinned product card → /store/{slug}/order?live={id} → CartState.LiveSessionId
       → checkout CustomerNotes += "[Live: {id}]" (attribution — checkout pipeline không đổi)
```

### 3.4 Billing lifecycle (`live.minutes`)

```
unpublish (hoặc watchdog end)
  → duration = EndedAt - StartedAt
  → monthUsedPrior = Σ phút các session cùng tháng UTC
  → billable = max(0, min(duration, monthUsedPrior+duration-100))
  → billable > 0 → IMeteringClient.AccrueUsage(tenant, live.minutes, billable)
  → audit SecurityAlert event (fire-and-forget)
```

Rate-card: `live.minutes`, unit `minute`, **1000đ/phút**, enforcement **Deny**, scope Global, ACTIVE — seeded qua metering admin API (mirror `voice.minute`).

**Caller-side free quota (D10):** rate-card model không có field quota → logic 100ph/tháng nằm trong `LivestreamService` (`FreeMonthlyMinutes`, `MonthUsedMinutesAsync` đọc `livestream_sessions` cùng tháng UTC).

### 3.5 Watchdog

`LivestreamWatchdogService` (hosted, chu kỳ ~1 phút): session `Live` mà `StartedAt > 3h` → force Ended + chốt phí như unpublish. Chống treo nếu unpublish webhook bị mất.

## 4. Mô hình bảo mật

| Bề mặt | Cơ chế |
|---|---|
| Stream key `sk_` | Random, lưu **SHA-256 hash only** (plaintext trả 1 lần), rotate = hash mới, compare constant-time |
| Media hooks | `hook_secret` query param (mediamtx không gắn custom header được cho authHTTPAddress) + `X-Live-Secret` header cho publish/unpublish; **fail-closed** — secret trống = deny; fixed-time compare |
| Viewer read | `authHTTPExclude: [read]` — HLS segment fetch không gọi auth (per-segment auth sẽ dội gateway + playback vốn public) |
| Chat | join group no-auth (D9) · send qua REST + customer JWT · throttle 1 tin/2s/sender · ring buffer giới hạn |
| Seller endpoints | `[Authorize]` class-level + tenant-scoped (session thuộc tenant mới thao tác được) |
| mediamtx API :9997 | **VPC-internal only** — publish :9997 tất cả interface nhưng GCP firewall chặn external (chỉ mở 1935/80/443); `default-allow-internal` cho gateway reach `10.148.0.10:9997` (force-end kick). `authHTTPExclude: [read, api]` — API không qua auth hook vì đã chặn lớp mạng |
| Liveness | webhook truth — client không tự mark Live |
| Governance (legal gate) | **admin-grant-only 3 tầng**: ① `Livestream_GlobalEnabled` FeatureFlag default OFF (kill-switch — `LivestreamService.GlobalOnAsync` gate create/publish-auth/public-playback/live-badge; unpublish/end-bookkeeping KHÔNG gate — phải chốt phí được) ② `Livestream_Enabled` grant-only (SystemAdmin `PUT /api/admin/livestreams/grants/{tid}` hoặc `PUT /api/v1/tenants/{id}/livestream`; tenant UI read-only) ③ admin force-end `POST /api/admin/livestreams/{id}/force-end` → Ended + rotate key + chốt phí + `DELETE /v3/paths/delete/live/{id}` kick mediamtx. Effective = global AND tenant. UI: `/admin/livestreams` (LivestreamAdmin.razor) |

## 5. Bài học triển khai (ops pitfalls — đã fix, ghi để tái dùng)

1. **`mediamtx.yml` KHÔNG expand `${VAR}`** — env chỉ override param qua `MTX_PARAMNAME` (MTX_AUTHHTTPADDRESS set trong compose `environment:` interpolate từ `--env-file .env.livestream`). runOn* commands chỉ thấy biến mediamtx cấp (`$MTX_PATH`...) — env thường cần `sh -c` wrapper (issue upstream #828).
2. **`externalAuthenticationURL` deprecated** ở 1.15.x → `authMethod: http` + `authHTTPAddress` + `authHTTPExclude` (list `{action:}`, không phải `authHTTPExcludeActions`).
3. **Image base scratch** — không `sh`/`wget`/`ls` → `-ffmpeg` variant (alpine, có busybox wget + ffmpeg sẵn cho 360p ladder).
4. **`authMethod: http` bảo vệ cả API :9997** → muốn gateway gọi control API (force-end) phải thêm `authHTTPExclude: {action: api}` + bind ra VPC-internal (publish :9997, GCP firewall vẫn chặn external). Healthcheck kiểm tra qua `wget -S | grep 'HTTP/'` (busybox wget luôn exit 1, không phải GNU-8).
5. **Viewer count**: mediamtx `/v3/hlsmuxers` không đếm được HLS viewer (stateless, upstream discussion #2881) → đếm `LiveChatHub` connections (`LiveChatService.TrackJoin/TrackLeave`), peak → `ReportViewerPeak` persist lúc unpublish.
6. **CD SSH user gateway = `vanan-deploy`** (uid 1002 — KHÔNG phải `deploy`/`lebaoan81`). `sudo mv` file vào `/opt/vanan` tạo root-ownership → scp-tar "Permission denied". Rule: deploy files qua CD hoặc `chown vanan-deploy:vanan-deploy` sau.
7. **Gateway edge :80 `default_server` proxy `/api/` không redirect** → hook URL `http://{gateway-ip}/api/livestreams/hooks` đi thẳng tới container, không cần HTTPS nội bộ.
8. **`docker build` trên e2-small** sẽ wedge máy (dotnet build Roslyn bước 17/17 >4h CPU-starvation, sshd chết, không OOM-kill) — **không bao giờ build trên VPS production/build phải qua CI**.

## 6. Giới hạn & deferred

| Giới hạn | Lý do | Khi nào gỡ |
|---|---|---|
| Single-bitrate 720p | mediamtx không transcode; ladder 360p cần ffmpeg pipeline | Pilot có viewer mạng yếu (W5-infra, ffmpeg đã sẵn trong image) |
| ~150-200 viewer/stream | direct-serve trên 200Mbps | Gắn CDN segments (R2/Cloudflare — R2 cleanup infra đã có) |
| Không VOD | MVP bỏ recording | Nhu cầu pilot |
| Latency 8-15s | HLS nature | Không gỡ (đủ cho bán hàng); nếu cần tương tác realtime → đánh giá lại SFU |
| Chat moderation tối thiểu | throttle 2s + login-gate | Tools (ban/slow-mode) khi có abuse thật |
| Không scheduled streams | MVP | Phase sau |
| Browser-publish (WHIP) chưa bật | SellerUX Phase 2 — mediamtx hỗ trợ WebRTC/WHIP ingest nhưng cần `webrtc: yes` + UDP 8189 + proxy `/whip` HTTPS + publisher page | Khi pilot cho thấy Larix+QR vẫn ma sát (SRS SellerUX §deferred) |

## 7. Tham chiếu nhanh

| Item | Giá trị |
|---|---|
| Ingest URL | `rtmp://live.timlathay.com/live` |
| Stream key format | `{session-guid}?secret=sk_...` |
| Playback | `https://live.timlathay.com/hls/{session-guid}/index.m3u8` |
| Viewer page | `{khachlink}/live/{session-guid}` |
| Seller console | ShopERP `/live` |
| Hooks base | `http://{gateway-ip}/api/livestreams/hooks` (`/auth` `?hook_secret=`, `/publish`, `/unpublish`) |
| Admin API (SystemAdmin) | `GET /api/admin/livestreams/live` · `GET /api/admin/livestreams/grants` · `PUT /api/admin/livestreams/grants/{tenantId}` · `POST /api/admin/livestreams/{streamId}/force-end` · grant alt: `PUT /api/v1/tenants/{id}/livestream` · global flag: `PUT /api/admin/feature-flags` (`Livestream_GlobalEnabled`) |
| Admin UI | ShopERP `/admin/livestreams` (kill-switch + grants + live monitor + force-end) · flag page `/admin/valcn-features` |
| mediamtx API | `http://10.148.0.10:9997` (VPC-internal, `authHTTPExclude: api`) — gateway env `Livestream__MediamtxApiUrl` (default trong `docker-compose.gateway.yml` qua `DEPLOY_LIVE_API_URL`) — force-end kick: `DELETE /v3/paths/delete/live/{id}` |
| Compose/env | `/opt/vanan-livestream/` trên vanan-live · `.env.livestream` = `GATEWAY_INTERNAL_URL` + `LIVE_HOOK_SECRET` |
| Rate-card | `live.minutes` 1000đ/ph, Deny, Global, ACTIVE |
| Sweep RV | `node 6_Testing/rv-scripts/livestream-infra-sweep.mjs` — 18 checks |
