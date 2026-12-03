# Task Card — T1: Kiosk + device camera

- **SRS:** §4.6, §5.3 · **Phụ thuộc:** F4 · **Mode:** IMPLEMENT (TDD)
- **Gate 5:** không · **Trạng thái:** 📝 PLANNED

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

- [ ] 10 test xanh.
- [ ] Playwright `--use-fake-device-for-media-stream` capture OK.
- [ ] Offline issue với camera thiết bị.
- [ ] Kiosk không sleep/không thoát app.
- [ ] Build + guard-check PASS.

---

## 5. RV

`task_rv_sweep.md` L4 (fake device).
