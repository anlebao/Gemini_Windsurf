# Task Card — T3: Box + IP camera (tham chiếu)

- **SRS:** §4.7, §5.4 · **Phụ thuộc:** F4 + A0–A6 · **Mode:** IMPLEMENT
- **Gate 5:** đã duyệt (`ParkingCamera`, `CameraTransport`) · **Trạng thái:** 📝 BACKLOG

---

## 1. Scope

- Dùng nguyên bộ `docs/AI/tasks/parking_camera_provider/` (A0–A6) + `task_b1_edge_agent.md`.
- GuardApp chỉ hiển thị ảnh do box cấp (qua Gateway).
- `CaptureSource = BoxCaptureSource` gọi `POST /api/parking/cameras/{id}/capture`.
- Box offline → `evidenceMissing`, issue vẫn thành công.

Ngoài scope: code mới ngoài adapter hiển thị.

---

## 2. Files

| Layer | File |
|---|---|
| App | `Services/Capture/BoxCaptureSource.cs` |
| Tests | `BoxCaptureSourceTests.cs` |

---

## 3. TDD plan

| # | Test |
|---|---|
| 1 | `Box_Capture_ReturnsJpegFromGateway` |
| 2 | `Box_Offline_ReturnsAgentOffline` |
| 3 | `Box_Fail_DoesNotBlockIssue` |
| 4 | `Box_ResponseTooLarge_Rejected` |

---

## 4. Acceptance

- [ ] 4 test xanh.
- [ ] Sweep L4 với camera thật (Tapo/Hikvision) qua box.
- [ ] Không credential trong GuardApp.

---

## 5. RV

`task_rv_sweep.md` L4 (box).
