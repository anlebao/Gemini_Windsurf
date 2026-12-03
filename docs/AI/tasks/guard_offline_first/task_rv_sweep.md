# Task Card — RV: sweep-first (guard offline)

- **SRS:** §12 · **Rule:** `.devin/rules/runtime-verification.md`
- **Trạng thái:** ✅ SCRIPT DONE 2026-12-03 — `6_Testing/rv-scripts/guard-offline-rv-sweep.mjs` (51 checks, PASS/FAIL/SKIP + report JSON)

**Đã chạy smoke API-only:** 1 PASS · 0 FAIL · 45 SKIP (chưa set `RV_OWNER_TOKEN`/`GUARDAPP_URL`). Khi có env, L0/L1/L2/L3 chạy thật; L4 skip vì T2/T1 chưa implement.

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
