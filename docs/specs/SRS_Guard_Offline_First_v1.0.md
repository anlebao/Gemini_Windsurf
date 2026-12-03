# SRS — Guard Offline-First (3 tầng camera)

- **Mã:** SRS_Guard_Offline_First_v1.0
- **Trạng thái:** APPROVED · F1–F4 IMPLEMENTED + DEPLOYED 2026-12-03 (PR #201 `976f0d1e` · CD `47045340619` · `/guard/` live) · ⚠ RV CHƯA HOÀN THÀNH (L3-1/L3-3 FAIL `/pair` render timeout; L0–L2 chờ creds) · next: T2 BrowserDirect
- **Nguồn:** directive user 2026-12-03 — *"chọn offline-first PWA… làm đủ 3 tầng, ưu tiên tầng 2"*
- **Liên quan:** `SRS_Parking_Camera_Provider_v1.0.md` (Tier 3) · `guard-offline-first-master-plan.md`
- **Phạm vi:** `1_Shared` (Gate 5) · `3_CoreHub` · `2_Gateway` · `5_WebApps/GuardApp` (WASM PWA mới) · `6_Tests` · `6_Testing/rv-scripts`

---

## 0. Document control

| Mục | Nội dung |
|---|---|
| Thay thế | phần BrowserDirect trong `SRS_Parking_Camera_Provider_v1.0` |
| Mode | IMPLEMENT theo phase; Gate 5 đã duyệt 2026-12-03 |
| DONE | tests xanh · build 0 error · guard-check PASS · RV sweep 0 FAIL |
| Doc commit | kiến trúc → commit LOCAL, không push |

---

## 1. Bối cảnh & mục tiêu

### 1.1 Vấn đề

| # | Vấn đề | Evidence |
|---|---|---|
| P1 | Guard page là Blazor Server → mất mạng là mất UI | `ShopERP/Components/Pages/Guard/Scan.razor:1-3` |
| P2 | Ảnh biển bắt buộc → guard cầm điện thoại ngắm | `GuardController.cs:168-169` · `1_Shared/Domain.cs:6153-6154` |
| P3 | Không có phát vé offline | không có token batch/queue |
| P4 | Camera IP LAN không gọi được từ PWA cloud | mixed content + CORS |
| P5 | Không có thiết bị cố định tại cổng | guard dùng điện thoại cá nhân |

### 1.2 Mục tiêu

| # | Mục tiêu | Chỉ số | Target |
|---|---|---|---|
| G1 | Cấp vé khi mất mạng | % issue offline | 100% |
| G2 | Không mất dữ liệu offline | % vé sync thành công | ≥ 99.9% |
| G3 | Có camera ở mọi cấu hình | % shop có ≥1 nguồn ảnh | 100% |
| G4 | Không thao tác camera thủ công | thao tác/lượt | 1 |
| G5 | Thời gian cấp vé | p95 | ≤ 10s |
| G6 | Sync sau reconnect | 50 vé | ≤ 60s |

### 1.3 Non-goals

- Không ANPR/nhận dạng khuôn mặt v1.
- Không thu phí giữ xe.
- Không live view/stream.
- Không đổi state machine `VehicleSession`.

---

## 2. Findings

| Năng lực | Trạng thái | Evidence |
|---|---|---|
| Blazor WASM + SW + IndexedDB | ✅ có (KhachLink) | `VanAn.KhachLink.csproj:1-30` · `IndexedDBService.cs:6-14` |
| QR offline | ✅ có | `qrcode.js` / `vananQrWallet` |
| In vé | ✅ có (`window.print`) | `PrintTicket.razor:20-22` |
| Guard issue/verify/checkout | ✅ có (server) | `GuardController.cs` |
| Device/pairing | ❌ thiếu | không entity |
| Token batch | ❌ thiếu | không entity |
| Batch sync API | ❌ thiếu | không endpoint |
| Guard WASM PWA | ❌ thiếu | guard nằm trong ShopERP Server |
| BrowserDirect capture | ❌ thiếu | chưa có client capture |

---

## 3. Kiến trúc

```
┌──────────────── Foundation (dùng chung) ─────────────────┐
│ GuardApp (Blazor WASM PWA)                               │
│  ├─ Service Worker (app shell, offline boot)             │
│  ├─ IndexedDB (sessions, tokens, photos, outbox)         │
│  ├─ Sync engine (batch, idempotent, retry)               │
│  └─ Offline state machine (issue/verify/checkout)        │
└──────────┬──────────────────┬──────────────────┬─────────┘
           │                  │                  │
     TIER 2 (ưu tiên)     TIER 1              TIER 3
     BrowserDirect        Kiosk               Box + IP
     camera IP LAN        camera thiết bị      edge agent
     (fetch + CORS)       (getUserMedia)       (ONVIF/HTTP)
```

| Tầng | Nguồn ảnh | Box | Offline | Phụ thuộc |
|---|---|---|---|---|
| **2** | Camera IP qua `fetch` | Không | Có (LAN) | CORS + cert + query auth + LNA |
| **1** | Camera tablet/phone | Không | Có | Không |
| **3** | Camera IP qua edge agent | Có | Có | Box + LAN |

**Nguyên tắc:** foundation không phụ thuộc tầng; mỗi tầng là một `ICaptureSource`.

---

## 4. Luồng nghiệp vụ

### 4.1 Pairing

1. Owner tạo device trong ShopERP → nhận `deviceId` + `pairingKey` (hiện 1 lần).
2. GuardApp nhập `deviceId` + `pairingKey` + PIN local.
3. `POST /api/guard/devices/pair` → device token (JWT 30 ngày, device-bound).
4. Server lưu hash; plaintext chỉ ở thiết bị.

### 4.2 Reserve token batch

1. `POST /api/guard/tokens/reserve { deviceId, count=500, forDate }`.
2. Gateway sinh token 256-bit + short code trong dải device/ngày; lưu hash + `Reserved`.
3. Trả `[{tokenId, token, shortCode}]` một lần.
4. GuardApp lưu batch vào IndexedDB (mã hoá).

### 4.3 Cấp vé offline

1. Guard nhập/OCR biển (tùy chọn) → chọn nguồn ảnh (T2/T1/không ảnh).
2. Lấy token `Reserved`, tạo `clientSessionId` (UUIDv7), `issuedAtLocal`, `clockOffsetMs`.
3. Sinh QR local `{t, tn, sc}`; hiển thị + in vé.
4. Lưu session + ảnh vào IndexedDB, `syncStatus=Pending`.
5. Batch cạn → "vé tạm" (mã device + số thứ tự), đánh dấu đối soát.

### 4.4 Sync

1. Trigger: online / foreground / nút Đồng bộ / Background Sync (Android).
2. `POST /api/guard/sessions/sync` batch ≤ 50:
   `[{clientSessionId, tokenId, token, plateNumber, issuedAtLocal, clockOffsetMs, status, photos[]}]`.
3. Gateway verify token hash → tạo `VehicleSession` với `Id=clientSessionId`, idempotent.
4. Trả kết quả từng item: `Created | Duplicate | TokenConflict | InvalidToken`.
5. GuardApp cập nhật `syncStatus`, upload ảnh qua Gateway.

### 4.5 Tier 2 — BrowserDirect

1. Owner cấu hình camera **trên thiết bị** (endpoint, template, query-token).
2. Test kết nối client-side: CORS, cert, LNA, auth, JPEG.
3. Cấp vé → `fetch` snapshot → validate JPEG → IndexedDB → sync sau.
4. Fail → fallback T1/không ảnh.

### 4.6 Tier 1 — Kiosk

1. Tablet Android treo cổng, GuardApp full-screen.
2. Camera `getUserMedia`, auto-capture (vote buffer).
3. Cùng queue/sync.

### 4.7 Tier 3 — Box

1. Box + edge agent (B1) cấp ảnh qua Gateway.
2. GuardApp chỉ hiển thị.

---

## 5. Requirements — Functional

### 5.1 Foundation

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-GD-01 | CRUD `GuardDevice` theo tenant; Owner-only | P0 |
| FR-GD-02 | Pairing key hash-only; plaintext trả 1 lần | P0 |
| FR-GD-03 | Device token 30 ngày + revoke | P0 |
| FR-GD-04 | `Touch()` cập nhật `LastSeenAt` | P0 |
| FR-TB-01 | Reserve N token/ngày/device; hash-only server | P0 |
| FR-TB-02 | Short code unique `(TenantId, ForDate, ShortCode)` | P0 |
| FR-TB-03 | Token `Consume` một lần; hết hạn theo `ExpiresAt` | P0 |
| FR-TB-04 | Batch cạn → cảnh báo + vé tạm | P0 |
| FR-SY-01 | Batch sync ≤ 50, idempotent theo `clientSessionId` | P0 |
| FR-SY-02 | Kết quả từng item, không all-or-nothing | P0 |
| FR-SY-03 | Token conflict → reject item + cảnh báo | P0 |
| FR-SY-04 | Upload ảnh qua Gateway → R2 | P0 |
| FR-SY-05 | Retry backoff; queue bền qua reload | P0 |

### 5.2 Tier 2

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-T2-01 | `fetch` `mode:'cors'`, query-token/anonymous (không header auth) | P0 |
| FR-T2-02 | Test client-side: `CORS_MISSING`, `CERT_UNTRUSTED`, `LNA_DENIED`, `AUTH_PREFLIGHT_BLOCKED`, `NO_HTTP_SNAPSHOT` | P0 |
| FR-T2-03 | Credential local (WebCrypto), không gửi Gateway | P0 |
| FR-T2-04 | Verified list model/firmware/auth mode | P0 |
| FR-T2-05 | Ẩn Tier 2 trên iOS | P0 |
| FR-T2-06 | Fallback T1/không ảnh | P0 |

### 5.3 Tier 1

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-T1-01 | `getUserMedia`, không cần LAN | P0 |
| FR-T1-02 | Auto-capture vote buffer | P0 |
| FR-T1-03 | Kiosk mode, chống sleep | P0 |
| FR-T1-04 | Cùng queue/sync với T2 | P0 |
| FR-T1-05 | Hướng dẫn gắn thiết bị + điểm dừng | P1 |

### 5.4 Tier 3

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-T3-01 | Dùng A0–A6 + B1 | P0 |
| FR-T3-02 | GuardApp hiển thị ảnh box cấp | P0 |
| FR-T3-03 | Box offline → `evidenceMissing`, issue vẫn OK | P0 |

---

## 6. NFR

| ID | Yêu cầu | Ngưỡng |
|---|---|---|
| NFR-01 | Offline boot | PWA mở được sau 30 ngày không online |
| NFR-02 | Queue durability | Không mất vé sau reload/crash |
| NFR-03 | Sync latency | 50 vé ≤ 60s |
| NFR-04 | Secret | 0 credential trong log/response |
| NFR-05 | Multi-tenant | cross-tenant 404 |
| NFR-06 | UI Platform | 0 HTML/CSS thô cho control có sẵn |
| NFR-07 | Test | domain/service unit-testable; sweep 0 FAIL |

---

## 7. Data model (Gate 5 — APPROVED 2026-12-03)

### 7.1 `GuardDevice` (PG)

```
GuardDevice : BaseEntity, IMustHaveTenant
- GuardDeviceId (VO, Ignore EF)
- Name (128)
- KeyHash (64)
- IsEnabled
- PairedAt
- LastSeenAt?
- LastSyncAt?
```

### 7.2 `GuardToken` (PG)

```
GuardToken : BaseEntity, IMustHaveTenant
- GuardTokenId (VO, Ignore EF)
- BatchId (Guid)
- DeviceId (Guid)
- TokenHash (64)
- ShortCode (8)
- ForDate (DateTime UTC date)
- Status: Reserved | Consumed | Expired | Revoked
- SessionId? (Guid)
- ConsumedAt?
- ExpiresAt
```

**Batch = nhóm token cùng `BatchId`** — không bảng riêng.

### 7.3 Index

- `GuardTokens`: unique `(TenantId, TokenHash)`; unique `(TenantId, ForDate, ShortCode)`; index `(TenantId, DeviceId, Status)`.
- `GuardDevices`: unique `(TenantId, Name)`.

### 7.4 Client IndexedDB

- `guard_sessions` (clientSessionId, tokenId, plate, status, syncStatus, photos)
- `guard_tokens` (tokenId, token, shortCode, batchId, status)
- `guard_outbox` (operation, payload, retryCount, nextRetryAt)
- `guard_camera` (endpoint, template, authMode, credentialCipher)

---

## 8. API surface

| Method | Route | Auth | Mô tả |
|---|---|---|---|
| GET | `/api/guard/devices` | Owner | danh sách |
| POST | `/api/guard/devices` | Owner | tạo + pairing key |
| POST | `/api/guard/devices/{id}/revoke` | Owner | thu hồi |
| POST | `/api/guard/devices/pair` | Pairing key | đổi key → token |
| POST | `/api/guard/tokens/reserve` | Device token | reserve batch |
| GET | `/api/guard/tokens/remaining` | Device token | còn lại |
| POST | `/api/guard/sessions/sync` | Device token | batch sync |
| POST | `/api/guard/devices/heartbeat` | Device token | last seen |

**Error codes:** `GD_NOT_FOUND`, `GD_DISABLED`, `GD_KEY_INVALID`, `TB_EXHAUSTED`, `TB_CONFLICT`, `TB_EXPIRED`, `SYNC_PARTIAL`, `SYNC_INVALID_TOKEN`.

---

## 9. Invariants

| ID | Invariant |
|---|---|
| INV-01 | `GuardDevice.Id == GuardDeviceId.Value`; `GuardToken.Id == GuardTokenId.Value` |
| INV-02 | Mọi query tenant-scoped |
| INV-03 | Server chỉ lưu hash; plaintext không persist |
| INV-04 | Token `Consumed` không dùng lại |
| INV-05 | Sync idempotent theo `clientSessionId` |
| INV-06 | Camera credential T2 không rời thiết bị |
| INV-07 | Offline issue không phụ thuộc server |
| INV-08 | Queue không mất khi reload/crash |
| INV-09 | Sync partial không fail toàn batch |
| INV-10 | Cross-tenant 404 |

---

## 10. Threat model

| # | Threat | Giảm thiểu |
|---|---|---|
| T1 | Lộ pairing key | hash-only, hiện 1 lần, revoke |
| T2 | Token dùng 2 lần | `Consume` atomic + status check |
| T3 | Thiết bị mất | revoke token + PIN + credential local encrypted |
| T4 | Sync replay | idempotency `clientSessionId` + token hash |
| T5 | Cross-tenant | tenant filter + test |
| T6 | Camera credential lộ | local-only, WebCrypto, read-only user |
| T7 | iOS eviction | persist + badge + sync sớm; kiosk cho fleet |
| T8 | Clock skew | `clockOffsetMs` + audit |

---

## 11. KPIs

| KPI | Cách đo | Target |
|---|---|---|
| K1 offline issue success | local counter | 100% |
| K2 sync success | server result | ≥ 99.9% |
| K3 queue age | max pending age | < 24h |
| K4 token exhaustion | remaining < 20% | cảnh báo |
| K5 camera availability | ≥1 source | 100% |

---

## 12. Acceptance & RV sweep-first

- [ ] TDD xanh trước implementation từng phase.
- [ ] `guard-check.ps1` + `dotnet build VanAn.sln` PASS.
- [ ] RV sweep `guard-offline-rv-sweep.mjs` 0 FAIL.

**Sweep (~50):**

| Lớp | Nội dung | Số check |
|---|---|---|
| L0 | device CRUD/pairing/revoke; token reserve/remaining | 12 |
| L1 | sync happy/duplicate/conflict/expired/invalid; cross-tenant; partial | 14 |
| L2 | migration applied; hash-only DB; no plaintext token in logs | 8 |
| L3 | PWA offline boot; issue offline; reload giữ queue; sync reconnect; badge | 10 |
| L4 | T2 capture (mock CORS camera); T1 getUserMedia (fake device); fallback | 6 |

---

## 13. Phasing

| Phase | Nội dung | Gate |
|---|---|---|
| F1 | `GuardDevice` + `GuardToken` + EF + migration | Gate 5 approved |
| F2 | Pairing + reserve + sync API | F1 |
| F3 | GuardApp WASM shell + SW + IndexedDB | F2 |
| F4 | Offline flow + print + QR | F3 |
| T2 | BrowserDirect capture + verified list | F4 |
| T1 | Kiosk + device camera | F4 |
| T3 | Box + edge agent | A0–A6 |
| RV | Sweep-first toàn bộ | mỗi phase |

---

## 14. Reuse

| Thành phần | Dùng lại |
|---|---|
| IndexedDB | `KhachLink/Services/IndexedDBService.cs` |
| Service worker | `KhachLink/wwwroot/js/pwa.js` + SRI fix |
| QR | `qrcode.js` / `vananQrWallet` |
| Print | `PrintTicket.razor` pattern |
| Camera capture | `guard-camera.js` scan loop/vote |
| Domain | `VehicleSession` (không đổi) |
| R2 | `IR2StorageService` |
| RV | `6_Testing/rv-scripts/*.mjs` |

---

## 15. Risks

| # | Rủi ro | Giảm thiểu |
|---|---|---|
| R1 | Foundation lớn | chia F1–F4, RV từng phase |
| R2 | T2 không camera nào pass | T1 fallback; T2 flag off |
| R3 | iOS eviction | sync sớm + kiosk |
| R4 | Token double-spend | atomic consume + test |
| R5 | PWA cache cũ | versioned SW + SRI fix |
| R6 | WASM app mới | tái dùng KhachLink pattern |

---

## 16. Decisions

| ID | Quyết định | Trạng thái |
|---|---|---|
| D1 | 3 tầng + foundation chung | APPROVED |
| D2 | Tier 2 ưu tiên sau foundation | APPROVED |
| D3 | Không spike card; verify trong T2 test connection | APPROVED |
| D4 | Credential T2 local-only | APPROVED |
| D5 | Batch = nhóm token cùng `BatchId` | APPROVED |
| D6 | Reserve 500 token/ngày/device | APPROVED |
| D7 | GuardApp trong KhachLink image, serve `/guard/` — không deployable mới | DEPLOYED |
