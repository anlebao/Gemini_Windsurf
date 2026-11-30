# MASTER PLAN — LIVESTREAM HLS BÁN HÀNG (quán live → khách xem+chat+đặt)

> **Date:** 2026-11-30 · **Status:** ĐÃ DUYỆT — implement theo phasing
> **SRS:** `docs/specs/SRS_Livestream_HLS_BanHang_v1.0.md` (D1-D12 đã chốt)
> **Objective:** Seller phát live RTMP từ điện thoại → viewer xem HLS trên KhachLink + chat + đặt món — media path MediaMTX, billing `live.minutes` (100 phút free/tháng), host `LIVE_REMOTE_HOST` riêng.

## 0. QUYẾT ĐỊNH ĐÃ CHỐT (SRS §10-12)

HLS không SFU · MediaMTX không nginx-rtmp · key `sk_` lưu hash · liveness=webhook không tin client · chat tái dùng hub · guest chỉ xem, logged-in mới chat · `live.timlathay.com` · `LIVE_REMOTE_HOST` riêng · single 720p30 MVP · không VOD.

## 1. W1 — CONTROL PLANE + MEDIA PATH (lõi, task này)

### 1.1 Entity `LivestreamSession` (3_CoreHub Infrastructure — control-plane, KHÔNG Domain.cs)

```
LivestreamSessionEntity : BaseEntity-ish pattern (theo PickupCodeRecordEntity precedent)
  TenantId (Guid, index)
  StreamKeyHash (string, sha256 — unique index)
  Title (string, ≤200)
  Status (enum: Created=0, Live=1, Ended=2)
  CreatedAt, PublishedAt?, EndedAt?
  ViewerPeak (int, default 0)
  PinnedItemsJson (string? — ≤5 {productId,name,price})
```
EF config + migration `AddLivestreamSessions`. DbSet trên `IVanAnDbContext`/`VanAnDbContext` (PG gateway).

### 1.2 Feature flag

`ShopFeatureSettingsEntity += Livestream_Enabled` (ctor param, default false) + `ShopFeatureSettingsDto` + service map + `ShopFeatures.razor` toggle + label map + `TenantFeatureFlags` record struct += `LivestreamEnabled` (record struct — update mọi constructor site!) + `GetFeatureFlagMapAsync` map.

### 1.3 Service `LivestreamService` (3_CoreHub/Services)

- `CreateAsync(tenantId, title)` → flag-gate → mint key `sk_{32 hex}` → store sha256(key) → return (session, plaintext key — **chỉ trả 1 lần**)
- `GetPublicAsync(streamId)` → DTO playback (status, title, playbackUrl, pinned items, viewerPeak) — không lộ key/tenant internals
- `GetLiveByTenantAsync(tenantId)` → stream đang `Live` (badge storefront)
- `VerifyStreamKeyAsync(key)` → hash lookup → {tenantId, flagOn, walletOk?} — cho auth hook (wallet check ở W4)
- `OnPublishAsync(key)` → mark `Live` + `PublishedAt`
- `OnUnpublishAsync(key)` → mark `Ended` + `EndedAt` + (W4: metering accrual)
- `EndAsync(tenantId, streamId)` → seller chủ động end
- `RevokeKeyAsync(tenantId, streamId)` → reset key
- `UpdatePinnedItemsAsync(tenantId, streamId, items)` — ≤5 items
- `ListHistoryAsync(tenantId)` → phiên gần đây

### 1.4 `LivestreamsController` (2_Gateway/Controllers)

```
[Authorize]  POST   /api/livestreams                      → tạo phiên, trả key 1 lần
[Authorize]  GET    /api/livestreams                      → history tenant mình
[Authorize]  POST   /api/livestreams/{id}/end             → seller end
[Authorize]  POST   /api/livestreams/{id}/revoke-key      → reset key
[Authorize]  PUT    /api/livestreams/{id}/pinned-items    → pin ≤5
[AllowAnon]  GET    /api/livestreams/{id}                 → playback info (public)
[AllowAnon]  GET    /api/livestreams/live?tenantId=       → badge storefront
[internal]   POST   /api/livestreams/hooks/publish        → MediaMTX onPublish (HMAC)
[internal]   POST   /api/livestreams/hooks/unpublish      → MediaMTX onUnpublish (HMAC)
[internal]   POST   /api/livestreams/hooks/auth           → MediaMTX auth check (HMAC)
```
Hook auth = `X-Live-Secret` HMAC/shared header (không expose public). Seller auth = tenant-scoped như OrdersController pattern.
Controller vào exempt list `AuthorizationEnforcementTests` pattern (class-level [Authorize] + internal hook endpoints bằng shared secret — cần cơ chế: `[AllowAnonymous]` + secret-check trong action, add controller name vào exempt với comment).

### 1.5 Media layer

`docker-compose.livestream.yml`:
```yaml
mediamtx: image bluenviron/mediamtx:latest-ffmpeg... (dùng non-ffmpeg variant)
  volumes: mediamtx.yml config:
    - RTMP :1935 ingest, HLS :8888, API :9997 internal-only
    - externalAuthenticationURL → http://gateway/hooks/auth? (auth hook)
    - runOnPublish → gateway hooks/publish
    - runOnUnpublish → hooks/unpublish
    - hlsSegmentDuration 2s, partDuration 200ms, variant lowDelay
    - hlsDirectory /data/hls (tmpfs/disk + cleanup)
```

### 1.6 CD wiring (3 chỗ theo `cd-deployment.md`)

- `docker-compose.gateway.yml`/`prod.yml`: upstream `LIVE_REMOTE_HOST` nếu gateway proxy tới live (playback URL qua nginx edge `live.timlathay.com` → media VPS)
- `cd-multivps.yml`: `printf` env block += `LIVE_REMOTE_HOST=${FINAL_LIVE}` + `DEPLOY_LIVE_REMOTE_HOST` envs + `DEPLOY_LIVE_REMOTE_HOST: ${{ secrets.LIVE_REMOTE_HOST }}` + `livestream` vào deploy_set + build job image
- GH secret `LIVE_REMOTE_HOST` — **user tạo** (mình không set secret được)
- nginx `live.timlathay.com` block: proxy `/` → MediaMTX HLS + `/hls/*`; `/api/*` → gateway (external-domain block pattern)

### 1.7 Tests (TDD)

`6_Tests/VanAn.Core.Tests/Services/LivestreamServiceTests.cs`:
- Create: flag OFF → InvalidOperation; flag ON → returns `sk_` key + session Created; key hash stored, not plaintext
- Verify: wrong key → fail; right key → tenantId đúng
- Publish→Unpublish → status Live→Ended, timestamps set
- End/revoke: owner-gate (tenant khác → forbidden), revoke vô hiệu key cũ
- Pin ≤5, >5 → reject
- Controller tests (mức hợp lý — pattern controllers hiện có)

## 2. W2 — VIEWER PAGE (KhachLink)

- `Pages/Live.razor` `@page "/live/{StreamId:guid}"` — hls.js CDN script (`index.html` dynamic inject khi cần), autoplay muted + unmute button, ended poster + CTA storefront.
- `Store.razor` += live card/badge khi `GetLiveByTenant` non-null (poll 30s hoặc fetch on-load) — guard `_store != null`.
- Public DTO client + `LivestreamHttpService` (pattern services Http/).
- Tests: bUnit render player shell/ended card + API contract.

## 3. W3 — CHAT + PIN PRODUCTS

- Chat: reuse `MessagingHub`-style group `live_{streamId}` — hoặc lightweight `LiveChatHub` nếu MessagingHub auth model không khớp (decision khi code — prefer reuse).
- Send: POST `/api/livestreams/{id}/chat` (logged-in only) → broadcast group. History: in-memory ring buffer 50 tin (không persist — ephemeral).
- Pinned items: PUT đã có ở W1 → push `PinnedItemsUpdated` qua group → viewer card update realtime.
- `?live={id}` context vào checkout notes (pattern `Tên đơn` — `BuildCustomerNotes` += live ref).

## 4. W4 — METERING + WATCHDOG + AUDIT

- `live.minutes` rate-card + accrual trong `OnUnpublish`/watchdog → `IMeteringClient` charge (fire-and-forget + reconcile pattern của voice `VoiceReconciliation`).
- Auth hook += wallet check (free quota 100 phút/tháng per rate-card version → deny-gate).
- Watchdog `LivestreamWatchdogService` (hosted): `Live` > 3h no unpublish → End + chốt phí.
- AuditLog SecurityEvent: key mint/revoke, publish start/end, denied publish.

## 5. W5 — POLISH + CDN + PILOT

- R2 segments + CDN playback URL (viewer count từ API mediamtx `GET /v3/hlsmuxers/list`).
- Share button, viewer count realtime, Larix guide cải thiện, `?from=live` back-link.
- RV pilot trên Vạn An: flag ON → publish RTMP tay → xem trên prod → đặt món trong live → check `live.minutes` accrue.

## 6. RÀNG BUØC / RISK

- `livestream_sessions` là control-plane (giống PickupCodeRecords precedent) — **không đụng Domain.cs**, không phiếu kế toán.
- Webhook endpoints `[AllowAnonymous]` + shared-secret header — phải có trong exempt list arch test + comment.
- MediaMTX auth hook timeout → reject publish (fail-closed cho billing) nhưng log cảnh báo (khả năng gateway blip → seller không live được — monitor).
- Key leak = ai cũng publish được → hash + revoke + audit; không lưu plaintext (trả đúng 1 lần).
- ShopERP/KhachLink không query `livestream_sessions` trực tiếp — qua Gateway API (data-flow rule).
- Version MediaMTX pin tag cụ thể, không `latest`.
