# MASTER PLAN: Guard Offline-First (3 tầng camera)

> **Created:** 2026-12-03
> **SRS:** `docs/specs/SRS_Guard_Offline_First_v1.0.md`
> **Nguồn:** directive user 2026-12-03 — *"làm đủ 3 tầng, ưu tiên tầng 2"* · Gate 5 APPROVED
> **Workflow:** `newfeaturebuild.md` (ANALYZE → IMPLEMENT)
> **Domain change:** YES — `GuardDevice` + `GuardToken` (Gate 5 duyệt 2026-12-03)
> **Architecture change:** YES — GuardApp WASM PWA mới + batch sync API
> **Branch/worktree:** `feature/guard-offline-first` @ `C:/VibeCoding/Gemini_Windsurf-guard`

---

## Release Status

| Release | Phase | Nội dung | Trạng thái |
|---|---|---|---|
| **R-F** | F1–F4 | Foundation: device/token + sync API + GuardApp PWA + offline flow | ✅ CODE DONE + DEPLOYED 2026-12-03 (PR #201 `976f0d1e` · CD `47045340619` success · `/guard/` live 200) — ⚠ RV chưa hoàn thành |
| **R-T2** | T2 | BrowserDirect capture + verified list | 📝 PLANNED (next — ưu tiên) |
| **R-T1** | T1 | Kiosk + device camera | 📝 PLANNED |
| **R-T3** | T3 | Box + edge agent (A0–A6 + B1) | 📝 BACKLOG |

**Nguyên tắc release:** flag `Guard:OfflineFirstEnabled` default false; bật theo tenant sau RV.

---

## 1. Vấn đề & mục tiêu

Xem SRS §1. Tóm tắt: guard page Blazor Server không offline được; ảnh bắt buộc gây phân tâm; camera IP LAN không gọi được từ PWA cloud.

Mục tiêu: cấp vé 100% offline · sync ≥99.9% · có camera ở mọi cấu hình · 1 thao tác/lượt.

---

## 2. Kiến trúc

```
Foundation: GuardApp WASM PWA (SW + IndexedDB + sync engine)
   ├─ Tier 2: BrowserDirect (camera IP, fetch + CORS)
   ├─ Tier 1: Kiosk (camera thiết bị, getUserMedia)
   └─ Tier 3: Box (edge agent cấp ảnh qua Gateway)
```

Chi tiết: SRS §3.

---

## 3. Scope

### 3.1 F1 — Domain + EF (✅ DONE)

- `GuardDevice` + `GuardToken` + VO + enum.
- EF config + DbSet + migration `AddGuardDeviceAndTokens`.
- Tests domain (18).

### 3.2 F2 — API

- `GuardDeviceController`: CRUD + pairing + revoke + heartbeat.
- `GuardTokenController`: reserve + remaining.
- `GuardSyncController`: batch sync.
- Tests service/controller.

### 3.3 F3 — GuardApp shell

- Project `5_WebApps/GuardApp` (Blazor WASM) — **cần duyệt csproj** (đã nằm trong plan APPROVED).
- Service worker + IndexedDB (port từ KhachLink).
- Auth: pairing + device token + PIN.
- Layout UI Platform.

### 3.4 F4 — Offline flow

- Issue/verify/checkout offline.
- QR local + in vé.
- Outbox + sync engine + badge.
- Token batch UI.

### 3.5 T2 — BrowserDirect

- `BrowserSnapshotSource` (fetch, validate JPEG).
- CORS/cert/LNA probe.
- Credential vault (WebCrypto).
- Verified list + guidance.

### 3.6 T1 — Kiosk

- Kiosk mode + `getUserMedia` + auto-capture.
- Mounting guide.

### 3.7 T3 — Box

- Dùng A0–A6 + B1 (docs riêng).

---

## 4. Dependency graph

```
F1 (domain/EF)
  └─ F2 (API)
       └─ F3 (PWA shell)
            └─ F4 (offline flow)
                 ├─ T2 (BrowserDirect)  ← ưu tiên
                 ├─ T1 (Kiosk)
                 └─ T3 (Box — độc lập, dùng A0–A6)
```

---

## 5. Success Criteria

### F1
- 18 test xanh; migration `0 DROP`; build 0 error.

### F2
- Pairing → reserve → sync happy path; duplicate/conflict/expired; cross-tenant 404.

### F3
- PWA offline boot; IndexedDB init; pairing UI.

### F4
- Issue offline → reload → queue còn; reconnect → sync; badge đúng.

### T2
- Mock camera CORS → capture + upload; fail modes hiển thị đúng.

### T1
- Playwright fake device → capture; kiosk mode.

### T3
- Sweep L4 với camera thật.

---

## 6. RV Plan — sweep-first

Script: `6_Testing/rv-scripts/guard-offline-rv-sweep.mjs` (51 checks, SRS §12).

**Trạng thái run 2026-12-03 (chưa đạt acceptance):** prod `https://timlathay.com/guard` partial — L3-2/L3-4 PASS (SW + offline shell) · L3-1/L3-3 FAIL (Blazor WASM không mount ~65s; selector/base-href/`blazor.webassembly.js` 200 đều OK — cần capture console/pageerror) · L0–L2 SKIP (chờ `RV_OWNER_TOKEN` + device creds) · L4 SKIP (T2/T1 chưa implement).

- L0 API device/token (12)
- L1 sync (14)
- L2 DB/secret (8)
- L3 PWA offline (10)
- L4 capture T2/T1 (6)

**Self-clean:** device `RV-{timestamp}`, token batch; xoá cuối run; assert 0.

**Không fix case-by-case:** chạy 1 lần → nhóm root-cause → fix → deploy → re-sweep.

---

## 7. Ops

| # | Hạng mục |
|---|---|
| O1 | `Guard:OfflineFirstEnabled=false` mặc định |
| O2 | Device token TTL 30 ngày; key rotate qua revoke |
| O3 | IndexedDB persist request; cảnh báo quota |
| O4 | Migration auto-apply qua CD |
| O5 | Không secret mới (pairing key sinh runtime, hash DB) |

---

## 8. Risks

| # | Rủi ro | Giảm thiểu |
|---|---|---|
| R1 | Foundation lớn | F1–F4 tuần tự, RV từng phase |
| R2 | T2 fail CORS | T1 fallback; flag off |
| R3 | iOS eviction | sync sớm + kiosk |
| R4 | Token double-spend | atomic consume |
| R5 | PWA cache | versioned SW + SRI fix |
| R6 | WASM workload CI | build local trước; Docker publish |

---

## 9. Decision log

| ID | Quyết định |
|---|---|
| D1 | 3 tầng + foundation chung |
| D2 | Tier 2 ưu tiên sau foundation |
| D3 | Không spike card riêng |
| D4 | Credential T2 local-only |
| D5 | Batch = nhóm token cùng `BatchId` |
| D6 | Reserve 500 token/ngày/device |
| D7 | Làm trên worktree riêng `feature/guard-offline-first` |
| D8 | GuardApp serve trong KhachLink image tại `/guard/` — không deployable mới (Dockerfile publish + nginx `location /guard/` + `deployment-impact.yml` `guardapp`) |

---

## 10. Open questions

| ID | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Device token dùng JWT hay opaque key? | JWT HS256 + `device_id` claim |
| Q2 | Short code dải per device? | `deviceIndex*1000 + seq` |
| Q3 | Sync ảnh trước hay session trước? | Session trước, ảnh sau (fail-open) |
| Q4 | Có cần admin UI quản lý device v1? | Có, tối thiểu list + create + revoke |
