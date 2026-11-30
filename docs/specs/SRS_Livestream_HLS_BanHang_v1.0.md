# SRS — Livestream Bán Hàng: Quán Phát Live, Khách Xem + Chat + Đặt Món
## ShopERP broadcast control (seller) · KhachLink watch page (viewer) · Gateway lifecycle + metering (platform)

- **Version:** 1.0 (DRAFT — for review)
- **Date:** 2026-11-30
- **Status:** PROPOSED
- **Scope:** Livestream **1:N kiểu "quán live bán hàng"** — seller phát video từ điện thoại, khách xem trên KhachLink, chat realtime, đặt món ngay trong lúc xem. Media path = **RTMP ingest → HLS** (đã chốt, KHÔNG dùng SFU).
- **Nền tảng tham chiếu:** phân nhóm CPU/VPS (session 2026-11-30), `docker-compose.voice.yml` (media service pattern), `SRS_Cafe_Takeaway_Layout_v1.0.md`, metering `8_Metering` (wallet/topup/rate-card/deny-gate).
- **Out of scope:** SFU/interactive livestream (guest co-stream, auction realtime), video call (đã có `vanan-voice`), adaptive bitrate đa tầng, VOD/recording, scheduled streams, chat moderation tools nâng cao.

---

## 1. Bối cảnh & Mục tiêu

### 1.1 Bối cảnh

Mô hình "live bán hàng" (Shopee Live / TikTok Shop) phù hợp tenant F&B và retail của hệ thống: quán phát live giới thiệu món, khách xem và **đặt món ngay trong phiên live** — tận dụng toàn bộ pipeline order/checkout/takeaway đã xây, chỉ thêm media path.

Quyết định kỹ thuật nền: **HLS thay SFU** vì use-case "khách chỉ xem + chat" không cần sub-second latency; HLS đẩy bandwidth viewer ra CDN → chi phí server gần như độc lập với số viewer (khác call 1:1 WebRTC P2P của `vanan-voice`, và khác SFU phải forward N stream).

### 1.2 Ba nhóm yêu cầu

| Nhóm | Actor | Bản chất |
|---|---|---|
| **G1 — Seller broadcast** | Chủ quán/nhân viên | Nhận stream key, phát RTMP từ điện thoại, pin sản phẩm, kết thúc live |
| **G2 — Viewer** | Khách (guest + logged) | Mở trang live, xem video HLS, chat, bấm sản phẩm ghim → đặt hàng |
| **G3 — Platform** | Hệ thống/sysadmin | Stream lifecycle (key/liveness), metering `live.minutes` tính phí seller, storefront "ĐANG LIVE" |

### 1.3 Mục tiêu đo được

| ID | Mục tiêu | Chỉ số |
|---|---|---|
| O1 | Seller bắt đầu live (từ lúc có key đến hình lên) | ≤ 3 bước, không cần kỹ thuật viên |
| O2 | Viewer từ trang live → đặt xong món được pin | ≤ 4 chạm |
| O3 | Latency video (glass-to-glass) | 8–20 giây — chấp nhận được cho "xem + chat" |
| O4 | Chi phí viewer bandwidth | ≈ 0 khi gắn CDN (HLS segments qua CDN) |
| O5 | Tương thích | hls.js — Safari native HLS + Android/desktop qua MSE |

### 1.4 Non-goals

- Không build SFU / interactive multi-guest / PK battle.
- Không động vào pipeline Order/Checkout/Payment — live chỉ là **entry point mới** đổ vào flow sẵn có.
- Không làm VOD/replay trong MVP (stream xóa sau khi end — HLS segments dọn theo retention).
- Không làm broadcaster in-browser (WHIP) trong MVP — seller dùng app RTMP (Larix/OBS mobile).

---

## 2. Findings — hiện trạng có evidence trong codebase

### 2.1 Nền tảng media & realtime đã có

| # | Finding | Evidence | Dùng cho livestream |
|---|---|---|---|
| F1 | Media service boundary đã có precedent: `docker-compose.voice.yml` = app + coturn, deploy qua `deploy-voice` job trong `cd-multivps.yml` | `docker-compose.voice.yml`, `.github/workflows/cd-multivps.yml` L126-128, L358+ | Pattern y hệt cho `docker-compose.livestream.yml` + `LIVE_REMOTE_HOST` |
| F2 | Signaling/chat realtime: `MessagingHub` có group-join (`chat_{orderId}`, shop shared group), `OrderTracking.razor` dùng `HubConnection` client-side | `2_Gateway/Hubs/MessagingHub.cs` L58-64, `ChatHub.cs` L45-59 | Chat livestream = group `live_{streamId}` — tái dùng hub, không hub mới nếu phù hợp auth |
| F3 | R2 object storage + cleanup job đã chạy (`R2CleanupHostedService`) — hạ tầng CDN có sẵn | `3_CoreHub/Infrastructure/R2CleanupHostedService.cs` | HLS segments → R2 + CDN khi vượt ngưỡng viewer |
| F4 | Metering đầy đủ: wallet + credit lots + rate-card version + deny-gate; `TenantAi.QuotaGate` + `MeteringClient` (voice) là precedent metered-endpoint | `8_Metering/.../CreditLot.cs`, `RateCardVersion.cs`, `TenantAi.Api/Services/QuotaGate.cs`, `Voice.Api/Services/MeteringClient.cs` | Thêm rate `live.minutes` — accrue theo publish duration qua webhook |
| F5 | Feature flag per-tenant `ShopFeatureSettings` + batch `GetFeatureFlagMapAsync` — đã có pattern `Takeaway_Mode_Enabled`, `Ai_Chat_Enabled` | `3_CoreHub/Services/ShopFeatureSettingsService.cs`, `TenantSearchService.GetFeatureFlagMapAsync` | `Livestream_Enabled` flag + storefront badge không cần query mới |

### 2.2 Entry point & commerce hook đã có

| # | Finding | Evidence | Dùng cho livestream |
|---|---|---|---|
| F6 | Checkout/order pipeline hoàn chỉnh, stamp-context pattern (`?mode=&table=`, `OrderType` vào cart) | `TakeawayStore.razor`, `Checkout.razor` fast-mode | Product pin → deep-link `/store/{slug}/order?live={id}` — **không fork checkout** |
| F7 | Storefront `/store/{slug}` có sections có điều kiện (campaigns, booking) + widget block đã fix NRE | `Store.razor` | Thêm section "🔴 ĐANG LIVE" khi stream active — cùng pattern conditional section |
| F8 | Guest identity + conversation infra (`customer_device_id`, conversations per order) | `TakeawayStore` bootstrap, `RealtimeController` | Chat livestream guest-safe; viewer nhận diện bằng display name |
| F9 | ShopERP settings pages + Sitemap pattern (`OrderQr.razor` — cấp link/QR cho quán) | `Components/Pages/Settings/` | Trang `/live` cấp stream key + hướng dẫn — pattern y hệt Order QR |

**Kết luận findings:** mọi tầng trừ **media ingest/transcode/serve** đều có sẵn. Feature này = 1 compose mới (MediaMTX) + control-plane CRUD + 2 trang UI + 1 rate-card. Không domain mới bắt buộc (stream là config/runtime state, không phải phiếu kế toán).

---

## 3. Personas & Journeys

### 3.1 Personas

- **P1 — Chủ quán live bán hàng:** phát live 30-90 phút/buổi bằng điện thoại gác chân đế, giới thiệu món, trả lời chat bằng miệng (không gõ), pin món đang nói tới.
- **P2 — Khách xem:** khách quen của quán hoặc từ link share; xem trên điện thoại, chat hỏi giá/size, bấm món được pin để đặt.
- **P3 — Sysadmin/platform:** giám sát stream qua audit/metering; seller trả phí `live.minutes`.

### 3.2 Journeys

**J1 — Seller phát live (G1):** ShopERP `/live` → "Tạo phiên live" → nhận `rtmp://live.../{key}` + hướng dẫn Larix → mở app bấm Go → MediaMTX webhook `onPublish` → Gateway mark `Live` + bắt đầu metering → storefront hiện badge 🔴. Kết thúc: seller bấm "Kết thúc" HOẶC tắt app → `onUnpublish` → `Ended` + chốt `live.minutes`.

**J2 — Viewer xem & mua (G2):** vào `/store/{slug}` thấy badge/live card → `/live/{id}` → player HLS tự play (muted, autoplay-safe) → chat `live_{id}` → seller pin "Trà đào 45k" → khách bấm card → add to cart `/store/{slug}/order` → fast-checkout → quay lại xem (deep-link back `?from=live`).

**J3 — Platform lifecycle (G3):** webhook liveness là nguồn truth (không tin nút bấm client); stream >N phút `onUnpublish` mất → watchdog mark `Ended` + metering chốt; audit log SecurityEvent nếu key lạ publish (rejected publish = MediaMTX auth hook gọi Gateway verify).

---

## 4. Kiến trúc đề xuất

```
SELLER                                   VIEWER
ShopERP /live (server-side Blazor)       KhachLink /live/{id} (WASM)
  Tạo phiên → stream key                   hls.js player + chat panel
  Pin products → POST pinned-items         + pinned product cards
       │                                        │
       │ RTMP :1935                            │ GET .m3u8 (+ .ts segments)
       ▼                                        ▼
  ┌────────────────────────────────────────────────────┐
  │  VPS media (compose.livestream.yml)                │
  │  mediamtx  ── RTMP ingest → HLS out :8888          │
  │    │ onPublish / onUnpublish / auth hook           │
  └────┼───────────────────────────────────────────────┘
       │ webhooks (HTTP)
       ▼
  GATEWAY  LivestreamsController
   POST /api/livestreams (seller, authorize)
   GET  /api/livestreams/{id} (public playback info)
   GET  /api/livestreams/live?tenantId= (storefront badge)
   POST /api/livestreams/webhooks/mediamtx (internal, IP/HMAC)
   Metering accrual: live.minutes on publish→unpublish window
       │
       ▼
  PG: livestream_sessions (control-plane rows)
  NATS → ShopERP sync (live status hiện trên board? — optional)
```

**MediaMTX** (thay nginx-rtmp+ffmpeg): single Go binary, RTMP ingest + HLS output native + HTTP hooks (`runOnPublish`, `runOnUnpublish`, `runOnRecordComplete`, auth `externalAuthenticationURL`). Không cần ffmpeg cho single-bitrate MVP.

**Viewer bandwidth path (2 giai đoạn):**
- MVP: nginx trên media VPS serve `/hls/` trực tiếp (đủ ~150 viewer/stream @1.5Mbps).
- Scale: MediaMTX ghi segments → R2 bucket, viewer kéo qua Cloudflare CDN (infra R2 sẵn). Chuyển đổi = đổi playback URL, không đổi viewer code.

---

## 5. Wireframe

### 5.1 KhachLink `/live/{id}` (viewer, mobile-first)

```
┌─────────────────────────────┐
│ 🔴 LIVE · Vạn An Cafe       │  ← header: tenant + LIVE badge
│ ┌─────────────────────────┐ │
│ │                         │ │
│ │     VIDEO (16:9 HLS)    │ │  ← hls.js, autoplay muted,
│ │                         │ │    tap-to-unmute
│ └─────────────────────────┘ │
│ 👁 128 đang xem             │
│ ─────────────────────────── │
│ 🛒 Đang giới thiệu:         │  ← pinned product card
│ ┌─────────────────────────┐ │
│ │ Trà đào cam sả  45.000đ │ │
│ │              [+ Đặt ngay]│ │  → /store/{slug}/order?live={id}
│ └─────────────────────────┘ │
│ ─────────────────────────── │
│ 💬 Chat (cuộn, ~50 tin gần) │
│  Lan: còn size M ko shop?   │
│  ┌─────────────┐ ┌────────┐ │
│  │ Nhập...     │ │ Gửi 💬 │ │  ← guest: input disable,
│  └─────────────┘ └────────┘ │     hiện "Đăng nhập để chat"
└─────────────────────────────┘
```

Khi stream `Ended`: poster "Buổi live đã kết thúc" + CTA "Xem menu & đặt hàng →" (không treo trang trắng).

### 5.2 ShopERP `/live` (seller control)

```
┌── 🔴 Livestream bán hàng ───────────────┐
│ Trạng thái: ● OFFLINE / 🔴 LIVE 12:34   │
│                                         │
│ [ ▶ Tạo phiên live mới ] / [ ■ Kết thúc]│
│                                         │
│ Stream key (giữ bí mật):                │
│ rtmp://live.timlathay.com/live/sk_•••   │  [📋 Sao chép] [↻ Reset]
│                                         │
│ 📱 Cách phát: cài "Larix Broadcaster"   │
│ → dán URL → Bắt đầu phát sóng           │
│                                         │
│ 📌 Ghim sản phẩm đang giới thiệu:       │
│ [+ chọn món] · Trà đào cam sả 45.000đ ✕ │
│                                         │
│ Phiên gần đây: 28/11 · 62 phút · 1.240  │
│ phút xem · phí 18.600đ                  │
└─────────────────────────────────────────┘
```

---

## 6. Requirements

### 6.1 G1 — Seller broadcast (ShopERP + Gateway API)

| ID | Requirement | Priority |
|---|---|---|
| FR-A1 | Seller (staff/owner role) tạo phiên live → nhận stream key dạng `sk_` opaque, gắn tenantId + sessionId | MUST |
| FR-A2 | Stream key chỉ hiện cho owner/staff; có nút reset (vô hiệu key cũ ngay) | MUST |
| FR-A3 | Publish chỉ được nhận khi key hợp lệ — MediaMTX auth hook gọi Gateway verify (`POST /internal/livestreams/auth`) | MUST |
| FR-A4 | Seller pin/unpin ≤ 5 sản phẩm (productId + label giá snapshot) — hiện real-time cho viewer qua hub | MUST |
| FR-A5 | Seller kết thúc live chủ động; kết thúc cũng tự xảy khi `onUnpublish` | MUST |
| FR-A6 | Seller xem lịch sử phiên: thời lượng, phút xem, phí | SHOULD |
| FR-A7 | Stream title/mô tả ngắn (vd "Live buổi chiều — món mới") | SHOULD |

### 6.2 G2 — Viewer (KhachLink)

| ID | Requirement | Priority |
|---|---|---|
| FR-B1 | `/live/{streamId}` render player HLS autoplay-muted + unmute control; fallback text khi trình duyệt không hỗ trợ | MUST |
| FR-B2 | Trang live **guest-OK** — không bắt đăng nhập để xem | MUST |
| FR-B3 | Chat room `live_{streamId}` qua realtime hub; **guest chỉ đọc — phải logged-in mới gửi được** (hub method require identity, input hiện CTA đăng nhập cho guest) — chốt spam anonymous | MUST |
| FR-B4 | Pinned product cards hiện realtime; bấm → `/store/{slug}/order?live={id}` (giữ nguồn trong notes/order context) | MUST |
| FR-B5 | Stream end → poster "đã kết thúc" + CTA về storefront — không trang trắng | MUST |
| FR-B6 | Storefront `/store/{slug}` hiện badge/card "🔴 ĐANG LIVE" khi tenant có stream live — click vào `/live/{id}` | MUST |
| FR-B7 | Viewer count hiển thị (approx, từ hub group count hoặc poll) | SHOULD |
| FR-B8 | Share link copy (PWA share/copy) | SHOULD |

### 6.3 G3 — Platform (Gateway + MediaMTX + Metering)

| ID | Requirement | Priority |
|---|---|---|
| FR-C1 | Bảng control-plane `livestream_sessions`: id, tenantId, keyHash (không lưu key plain — hash), title, status(created/live/ended), publishedAt, endedAt, viewerPeak | MUST |
| FR-C2 | MediaMTX `runOnPublish`/`runOnUnpublish` → Gateway webhook; **webhook là nguồn truth của status**, không tin client | MUST |
| FR-C3 | Auth hook từ chối publish khi: key không tồn tại, key revoked, tenant flag OFF, ví hết credit (deny-gate metering khi rate-card bật) | MUST |
| FR-C4 | Metering `live.minutes`: accrue = endedAt − publishedAt (làm tròn phút), charge owner tenant; free quota config per rate-card version | MUST |
| FR-C5 | Watchdog: `live` > 3 giờ không heartbeat/`unpublish` → auto-`ended` + chốt phí (crash-safe) | SHOULD |
| FR-C6 | Rate limit chat `live_{id}` (reuse `RateLimiter` pattern của voice) + giới hạn độ dài tin | MUST |
| FR-C7 | HLS retention: segments xóa sau kết thúc (không VOD) — `hlsDirectory` tmpfs/disk + cleanup job | MUST |
| FR-C8 | Audit: tạo key/reset/publish-start/end ghi `AuditLog` (SecurityEvent hoặc entity audit phù hợp) | SHOULD |
| FR-C9 | Deploy: `docker-compose.livestream.yml` + `LIVE_REMOTE_HOST` wiring 3 chỗ theo `cd-deployment.md`; có thể share VPS với voice ở giai đoạn MVP | MUST |

### 6.4 Non-functional

| ID | Requirement |
|---|---|
| NFR1 | Single-bitrate ~1.5Mbps (720p30) MVP; bitrate cap ở MediaMTX tránh seller đẩy 8Mbps |
| NFR2 | Latency mục tiêu 8–20s (HLS part/LL-HLS cân nhắc sau) |
| NFR3 | Player lib hls.js qua CDN script tag — **không** thêm npm build dependency |
| NFR4 | Bảo mật: stream key ≥ 128-bit entropy, store hash; webhook endpoint IP-allowlist + HMAC shared secret |
| NFR5 | Chat: sanitize HTML, max 500 ký tự, rate 5 tin/10s/user |
| NFR6 | Không Domain entity mới bắt buộc — session là control-plane record (Gateway PG), không thuộc `1_Shared/Domain.cs` accounting surface; nếu cần entity → trình Tech Lead trước |

---

## 7. Config & capability mapping (không fork UI)

- `ShopFeatureSettings.Livestream_Enabled` — gate toàn feature theo tenant (pattern `Takeaway_Mode_Enabled`).
- `TenantFeatureFlags` += `LivestreamEnabled` → storefront badge + `/live` link availability.
- Rate-card `live.minutes` per rate-card version; free-quota field (vd 120 phút/tháng) theo gói tenant.
- `LIVE__IngestBaseUrl`, `LIVE__PlaybackBaseUrl`, `LIVE__WebhookSecret` env trên Gateway; `MEDIAMTX__*` trên compose.

## 8. Tái sử dụng — KHÔNG rebuild

| Cần | Đã có | Không làm lại |
|---|---|---|
| Realtime chat room | `MessagingHub` group join pattern | Hub chat mới |
| Metered endpoint + quota | `QuotaGate`, `MeteringClient`, rate-cards, credit lots | Billing mới |
| Player | hls.js (CDN) | Player tự viết |
| Ingest→HLS | MediaMTX | ffmpeg/nginx-rtmp pipeline |
| Viewer→đặt món | `TakeawayStore` + `Checkout` fast-mode + `?mode=` params | Checkout riêng cho live |
| Tenant gating | `ShopFeatureSettings` + `GetFeatureFlagMapAsync` | Flag table mới |
| CDN/storage | R2 + cleanup job | Storage mới |
| Seller UX phát key | `OrderQr.razor` pattern | Onboarding UI mới |

## 9. KPIs & đo lường

- `live.session.duration_minutes` (metering accrual)
- `live.viewer_peak`, `live.viewer_minutes` (watch time — ước lượng từ segment requests hoặc heartbeat)
- `live.chat.messages_per_session`
- `live.order.attributed` — đơn có `live={id}` trong context/notes (đo conversion quan trọng nhất)
- `live.auth.rejected` (key lạ/revoked — security signal)

## 10. Decision Log

| # | Quyết định | Lựa chọn | Lý do |
|---|---|---|---|
| D1 | Media mechanism | **HLS**, không SFU | Use-case xem+chat; cost viewer→CDN; SFU = N×bandwidth |
| D2 | Ingest server | **MediaMTX** | Single binary, RTMP+WHIP+HLS native, HTTP hooks; đơn giản hơn nginx-rtmp+ffmpeg |
| D3 | Stream key | Opaque `sk_` + lưu **hash** | Key là secret; leak DB không lộ key dùng được |
| D4 | Liveness truth | **Webhook MediaMTX**, không tin client | Seller tắt app → stream phải end + chốt phí |
| D5 | Chat | Tái dùng realtime hub group `live_{id}` | Không phình scope; moderation nâng cao để sau |
| D6 | VOD | Không có trong MVP | Giảm scope + storage cost; thêm sau nếu cần |
| D7 | Billing | `live.minutes` trên vanan-metering, seller trả; **viewer luôn free** | Đúng chính sách "nặng→phí, nhẹ→free" |
| D8 | Ingest domain | **`live.timlathay.com`** (đã chốt 2026-11-30) | Cert riêng qua `init-ssl-timlathay.sh` pattern (external domain block như timlathay.com) |
| D9 | Chat quyền | **Guest chỉ xem; logged-in mới chat** (đã chốt) | Chặn spam anonymous ở hub method — xem vẫn frictionless |
| D10 | Free quota | **100 phút/tháng** mặc định (đã chốt) | Ghi trong rate-card version; vượt → trừ ví (deny-gate auth hook) |
| D11 | Host | **`LIVE_REMOTE_HOST` riêng ngay từ đầu** (đã chốt) | Livestream = sustained bandwidth; không chung với voice cũng không kéo gateway |
| D12 | Bitrate | **Single 720p30 ~1.5Mbps MVP; ladder 360p → W5** | MediaMTX không transcode — đa-bitrate cần thêm ffmpeg layer; pilot chưa cần |

## 11. Phasing đề xuất

- **W1 — Control plane + media path (lõi):** compose MediaMTX + `LivestreamsController` CRUD/auth-hook/webhooks + `livestream_sessions` + `Livestream_Enabled` flag. Test: publish RTMP tay → file `.m3u8` phát được.
- **W2 — Viewer page:** `/live/{id}` player + ended-state + badge storefront (`GetFeatureFlagMapAsync` + live query). bUnit + probe.
- **W3 — Chat + pin products:** hub group `live_{id}` + pinned items API + realtime push card.
- **W4 — Metering + watchdog + audit:** `live.minutes` accrual, deny-gate ở auth hook, watchdog end-session, audit events.
- **W5 — Polish + CDN path:** R2 segments + CDN playback URL, viewer count, share, hướng dẫn Larix trong ShopERP + RV pilot trên tenant Vạn An.

## 12. Open questions — ĐÃ CHỐT 2026-11-30 (→ Decision Log D8–D12)

1. ✅ `live.timlathay.com` — cert qua init-ssl pattern như external domains hiện có
2. ✅ Guest **chỉ xem**; logged-in mới chat (hub method yêu cầu identity)
3. ✅ Free quota **100 phút/tháng** — rate-card version config
4. ✅ **`LIVE_REMOTE_HOST` riêng ngay** — thêm slot thứ 8 vào cd-multivps (wiring 3 chỗ theo `cd-deployment.md`)
5. ✅ Single-bitrate 720p30 MVP; ladder 360p dời W5 (MediaMTX không transcode — cần ffmpeg layer khi đó)
