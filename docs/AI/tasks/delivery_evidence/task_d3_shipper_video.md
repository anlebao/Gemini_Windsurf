# Task Card — D3: Shipper video evidence (PWA capture) — nhỏ

- **Nguồn:** yêu cầu user 2026-12-03 — shipper smartphone/bodycam
- **Wave:** D3 (sau D1) · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** KHÔNG
  (tái dùng `DeliveryEvidence`, `MediaType="video/mp4"`, Source=ShipperPhone)
- **Phụ thuộc:** D1
- **Trạng thái:** 📝 PLANNED — S–M

---

## Scope

- Trang shipper (PWA/app hiện có): nút quay 10–15s tại ShopHandover + Delivered.
- 2 phương án capture — chọn theo thiết bị:
  - `<input type="file" accept="video/*" capture>` — đơn giản nhất, mở camera app.
  - `MediaRecorder` API — quay trong trang, không rời app, giới hạn 15s + auto-stop.
- Upload: multipart → `POST /api/delivery/orders/{orderId}/evidence` (mở rộng D1
  accept `video/mp4`, cap 50MB) hoặc presigned PUT.
- Bodycam: **ngoài scope v1** — không lấy clip qua mạng được trong ca, sync thủ
  công là vận hành nặng.

## Quyết định cần duyệt

| # | Quyết định | Đề xuất |
|---|---|---|
| D3-D1 | MediaRecorder vs input capture | **MediaRecorder** (giữ trong app, auto 15s, consistent quality); input capture fallback nếu browser kém |
| D3-D2 | Bắt buộc video ở Delivered? | **KHÔNG** — optional như ảnh (D1-D6); shop tự quyết qua config `Delivery:RequireEvidenceVideo` (default off) |

## TDD (~6 test)

Upload video → 201 + MediaType video/mp4; >50MB → 400; không phải shipper → 403;
list trả presigned; UI nút quay theo stage; iOS Safari MediaRecorder fallback.

## Ràng buộc cứng (user directive 2026-12-03)

- **Không impact ngược:** chỉ mở rộng accept `video/mp4` trên endpoint D1 — ảnh
  JPEG path giữ nguyên; nút quay video chỉ render khi `Delivery:EvidenceVideoEnabled`
  (default off); shipper không quay vẫn transition bình thường.
- **TDD nghiêm chỉnh:** RED → GREEN → REFACTOR.

## 13. IMPLEMENTED (2026-12-04)

- `DeliveryEvidenceService`: video ext `.mp4/.webm/.mov` → `video/mp4|webm|quicktime`,
  cap 50MB (ảnh vẫn 10MB); flag `Delivery:EvidenceVideoEnabled` (default OFF →
  `VideoDisabled` → 400 `EVID_VIDEODISABLED`); metering video → `delivery.evidence.clip`
  + `.bytes` (ảnh giữ photo codes); ctor += optional `IConfiguration`.
- `DeliveryEvidenceController`: `[RequestSizeLimit(55MB)]` trên upload (Kestrel default
  30MB); `GET /api/delivery/evidence-flags` (AllowAnonymous, 503 khi evidence OFF)
  → `{evidenceEnabled, videoEnabled}`.
- `CommunityHttpService.GetDeliveryEvidenceFlagsAsync` + `DeliveryEvidenceFlagsResult`.
- `DeliveryTracking.razor`: `_evidenceVideoEnabled` + nút "Quay bàn giao/đã giao"
  (`btn-video-shophandover/delivered`) → `ToggleVideoRecording` → JS
  `vananDeliveryRecorder.start/stop` (MediaRecorder, auto-stop 15s, 1.5Mbps);
  không support → fallback `InputFile accept="video/*"`; `OnEvidenceVideoFile`
  cap 52MB. Upload reuse `UploadDeliveryEvidenceAsync`.
- `wwwroot/js/delivery-recorder.js` (mới) + index.html script tag.
- `docker-compose.gateway.yml`: `Delivery__EvidenceVideoEnabled` env wiring.
- Tests: Slice2 T20a–e + Slice3 T21a/b — tất cả GREEN.
