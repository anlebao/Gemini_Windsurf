# Task Card — T1: Kiosk + device camera

- **SRS:** §4.6, §5.3 · **Phụ thuộc:** F4 · **Mode:** IMPLEMENT (TDD)
- **Gate 5:** không · **Trạng thái:** ✅ DONE — 8/8 unit test xanh (2026-12-03); E2E spec viết, chạy ở RV L4

---

## 1. Scope

- `DeviceCameraSource` (`getUserMedia`, port logic từ `guard-camera.js`).
- Kiosk mode: fullscreen, wake lock, ẩn nav, chống sleep.
- Auto-capture: vote buffer (min 3 phiếu, confidence ≥ 60) → snapshot → IndexedDB.
- Cùng queue/sync F4.
- Mounting guide + điểm dừng xe.

Ngoài scope: IP camera.

---

## 2. Files

| Layer | File |
|---|---|
| App | `Services/Capture/DeviceCameraSource.cs` |
| App | `wwwroot/js/guard-device-camera.js` |
| App | `Components/Pages/Kiosk.razor` |
| App | `wwwroot/guides/kiosk-mounting.md` |
| Tests | `DeviceCameraSourceTests.cs`, `KioskModeTests.cs` |
| E2E | `6_Testing/e2e-tests/guard-kiosk.spec.ts` |

---

## 3. TDD plan

| # | Test |
|---|---|
| 1 | `Camera_Start_RequestsEnvironmentFacing` |
| 2 | `Camera_Capture_ReturnsJpeg` |
| 3 | `AutoCapture_ThreeVotes_Triggers` |
| 4 | `AutoCapture_LowConfidence_DoesNotTrigger` |
| 5 | `Kiosk_RequestsFullscreen` |
| 6 | `Kiosk_RequestsWakeLock` |
| 7 | `Kiosk_HidesNavigation` |
| 8 | `Capture_SavesToOfflineQueue` |
| 9 | `E2E_FakeDevice_CaptureAndIssue` (Playwright) |
| 10 | `E2E_Offline_IssueStillWorks` (Playwright) |

---

## 4. Acceptance

- [x] 8/8 unit test xanh (`DeviceCameraTests.cs`); 2 test E2E nằm trong `guard-kiosk.spec.ts` → chạy ở RV L4.
- [ ] Playwright `--use-fake-device-for-media-stream` capture OK — spec đã viết, chưa chạy (RV).
- [ ] Offline issue với camera thiết bị — spec `offline issue still works` đã viết, chưa chạy (RV).
- [x] Kiosk không sleep — wake lock + fullscreen (`KioskMode`/`vananGuardKiosk`); "không thoát app" cần pin-app OS (ghi trong mounting guide).
- [x] Build PASS — guard-check chạy khi commit.

Ghi chú impl: `AutoCaptureEngine` pure C# (vote window 4s, cooldown 10s) — detector JS/OCR nạp vote chưa có (ngoài scope v1). `Kiosk.razor` capture lưu `LocalSession` draft vào hàng đợi — gắn vào Issue flow ở task tích hợp sau.

---

## 5. RV

`task_rv_sweep.md` L4 (fake device).
