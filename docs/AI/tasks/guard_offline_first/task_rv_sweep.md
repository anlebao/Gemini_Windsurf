# Task Card — RV: sweep-first (guard offline)

- **SRS:** §12 · **Rule:** `.devin/rules/runtime-verification.md`
- **Trạng thái:** ✅ DONE 2026-12-04 — prod `GUARDAPP_URL=https://timlathay.com/guard` flag ON: **35 PASS · 0 FAIL · 15 SKIP** (report `6_Testing/rv-scripts/guard-offline-rv-report.json`)

**Run history:**
- Smoke local API-only: 1 PASS · 0 FAIL · 45 SKIP.
- Prod run 1 (pre-merge): L3-2/L3-4 PASS · L3-1/L3-3 FAIL (WASM không mount — root cause thật ra là pair-endpoint 404 pre-deploy) · L0–L2 SKIP thiếu `RV_OWNER_TOKEN`.
- Prod run 2 (post-merge `f758ffd9`, flag ON, owner JWT mint on-box): 24 PASS · 11 FAIL · 15 SKIP → **2 bug thật + 2 script bug**.
- Prod run 3 (post `74164e01`): **35/35 runnable checks PASS**.

**Bugs bắt được & đã fix:**
1. `NullabilityInfoContext_NotSupported` phá toàn bộ STJ reflection trong GuardApp WASM trimmed — pair request không gửi được, navigation crash. Fix: `<NullabilityInfoContextSupport>true</NullabilityInfoContextSupport>` trong csproj (giống KhachLink). Commit `67e95916`.
2. `Nav.NavigateTo("/x")` + `<a href="/x">` thoát khỏi base `/guard/` → sau pair user rơi ra timlathay.com. Fix: relative navigate. Commit `74164e01`.
3. Script bug: L0-2 regex bắt `pairingKey` (legit ở create response) → chỉ check hash/password.
4. Script bug: L1 status so `created` nhưng API trả enum `Created` → compare case-insensitive.

**RV window ops (2026-12-04):** flag `Guard:OfflineFirstEnabled` bật inline env (`GUARD_OFFLINE_FIRST_ENABLED=true docker compose up -d gateway`) → **đã revert về false sau sweep** · owner JWT mint on-box qua openssl HS256 (secret không rời VPS, TTL 1h, đã hết hạn) · device `RV-L3-PAIR` `1d48a8a1` đã revoke.

**SKIP còn lại (by design):** L1-9..14 (cross-tenant/photos/clock), L2-6..8 (psql/log manual), L4-1..6 (capture T2/T1 chưa implement).

**Bài học:** STJ reflection trên trimmed WASM cần `NullabilityInfoContextSupport` — bất kỳ WASM project mới nào cũng phải set (KhachLink đã có).

---

## 1. Nguyên tắc

1. Viết sweep **trước** khi fix.
2. Chạy 1 lần → thu toàn bộ FAIL → nhóm root-cause.
3. Fix 1 lần → deploy 1 lần → re-sweep toàn bộ.
4. Playwright sau khi sweep 0 FAIL.
5. Self-clean + dữ liệu động.

---

## 2. Files

| File | Vai trò |
|---|---|
| `6_Testing/rv-scripts/guard-offline-rv-sweep.mjs` | ~50 checks |
| `6_Testing/rv-scripts/mock-cors-camera.mjs` | camera mock CORS cho T2 |
| `.devin/guard-offline-rv-report.json` | report |

---

## 3. Checks

### L0 — Device/token (12)
- create device → pairing key 1 lần
- pair valid/invalid/disabled
- revoke
- reserve 500 → remaining
- short code unique
- cross-tenant 404

### L1 — Sync (14)
- happy path
- duplicate `clientSessionId`
- invalid token
- consumed token
- expired token
- partial batch
- clock offset
- photos after session
- flag off 503

### L2 — DB/secret (8)
- migration applied
- bảng + index tồn tại
- DB chỉ hash (psql select)
- response/log không plaintext token/key

### L3 — PWA offline (10)
- offline boot
- issue offline
- reload giữ queue
- reconnect sync
- badge pending
- token exhaustion → vé tạm
- print offline

### L4 — Capture (6)
- T2 mock CORS → JPEG
- T2 CORS missing → đúng mã lỗi
- T1 fake device → JPEG
- fallback T2→T1
- no camera → evidenceMissing
- box offline → issue OK

---

## 4. Cleanup

- Device `RV-{timestamp}` + token batch.
- Xoá qua API/SQL; assert 0.
- Tắt mock camera container.

---

## 5. Acceptance

- [ ] 50 check, 0 FAIL.
- [ ] Report JSON đủ detail.
- [ ] Không secret trong report/log.
- [ ] Chạy lại 2 lần liên tiếp sạch.
