# Task Card — D2: Video clip evidence (edge agent ffmpeg ring buffer) — DESIGN FIRST

- **Nguồn:** yêu cầu user 2026-12-03 — video clip mới là "bằng chứng cứng"; ảnh là MVP sớm
- **Wave:** D2 (sau D1) · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** KHÔNG entity mới
  (tái dùng `DeliveryEvidence`, `MediaType="video/mp4"`)
- **Phụ thuộc:** B1 (edge agent running), D1 (DeliveryEvidence + QR)
- **Trạng thái:** 📝 DESIGN SKETCH — duyệt kiến trúc trước khi break task

---

## 1. Vì sao tự ghi ở edge — kết luận research 2026-12-03

| Nguồn clip | Thực tế | Kết luận |
|---|---|---|
| Camera SD + ONVIF Profile G | Hikvision OK (~6.5k model); **Tapo/Reolink/Imou/no-name không hoạt động** | ❌ không đáng tin cho camera rẻ |
| Tapo SD playback | TP-Link xác nhận 09/2026: RTSP chỉ live, **không có playback URL**; pytapo lậu fragile | ❌ |
| NVR rời | Chuẩn nhưng +2–4tr/shop, trùng vai trò agent | ❌ thừa |
| Vendor cloud (Tapo Care) | Phí lặp + cloud-only + vendor lock | ❌ |
| **Edge agent + ffmpeg ring buffer** | Mọi camera RTSP (kể cả Tapo 500k), box B1 đã có | ✅ **CHỌN** |

---

## 2. Kiến trúc

```
Camera ──RTSP──► Edge Agent ──ffmpeg -c copy -f segment──► 30s segments
                                                          /var/lib/edge/segments/{camId}/
                                                          ring buffer: xoá > N giờ

Cloud cần clip (orderId, t0, t1):
  ParkingEdgeHub → "ClipRequest" { correlationId, cameraId, fromUtc, toUtc, uploadUrl }
  Agent: concat segments phủ [from,to] + trim (ffmpeg -ss/-to -c copy)
        → PUT thẳng lên R2 presigned URL (KHÔNG qua hub — clip > 2MB)
        → "ClipResponse" { correlationId, mediaKey, bytes, errorCode? }
  Gateway: tạo DeliveryEvidence(MediaType=video/mp4, MediaKey)
```

**Điểm khác B1:** response chỉ chứa `mediaKey` (nhẹ), payload nặng đi qua
**presigned R2 PUT** — SignalR không chở video.

---

## 3. Thành phần mới (agent side)

| Component | Việc |
|---|---|
| `SegmentRecorder` | Spawn `ffmpeg -i rtsp://… -c copy -f segment -segment_time 30 -strftime 1` per camera; watchdog restart khi process chết; không transcode (Pi 4 gánh 2–4 cam) |
| `RingBufferJanitor` | Timer: xoá segment cũ hơn `Edge:RetentionHours` (default 72h); cap dung lượng `Edge:MaxStorageMb` |
| `ClipExtractor` | Tìm segments phủ [from,to] → concat demuxer + `-ss/-to` trim → mp4 tạm → PUT presigned URL → xoá tạm |
| `ClipRequestHandler` | On\<ClipRequest\> trong EdgeWorker → extractor → InvokeAsync ClipResponse |

Config mở rộng `cameras.json`: `rtspUrl` (bắt buộc cho video), `record: true`.

## 4. Thành phần mới (cloud side)

| Component | Việc |
|---|---|
| `ClipRequest`/`ClipResponse` contracts | Trong `EdgeAgentContracts.cs` — KHÔNG chứa credential |
| `IEdgeCaptureDispatcher.RequestClipAsync` | Reuse correlation/TCS; timeout 30s (cắt+upload lâu hơn capture) |
| `DeliveryEvidenceService.RequestClipAsync(orderId, cameraId, from, to)` | Mint presigned R2 PUT → dispatch → nhận mediaKey → tạo DeliveryEvidence |
| API | `POST /api/delivery/orders/{orderId}/evidence/clip { cameraId, fromUtc, toUtc }` → 202 (async — clip cắt vài giây) hoặc sync 30s timeout |

## 5. Error codes mới

`CAM_CLIP_NO_FOOTAGE` (khoảng thời gian không có segment — camera/agent down lúc đó),
`CAM_CLIP_UPLOAD_FAILED`, `CAM_RTSP_UNREACHABLE` (recorder watchdog).

## 6. Ops / dung lượng

- 2Mbps H.264 ≈ **1GB/giờ/camera** → 72h ≈ 72GB/camera → box cần SSD/SD ≥128GB cho 1–2 cam.
- `restart: unless-stopped` + watchdog → mất điện tự phục hồi.
- Segment 30s: clip max ±15s lệch biên (chấp nhận — bằng chứng cần ngữ cảnh rộng hơn là chính xác frame).
- ffmpeg bundled trong Docker image (`apt install ffmpeg` — image +~80MB; đo size, nếu >200MB cân nhắc base image riêng theo B1-D3).

## 7. TDD plan (sketch ~12)

- SegmentRecorder: spawn command đúng (mock process), watchdog restart, retention xoá file cũ.
- ClipExtractor: chọn đúng segment phủ [from,to] (fake FS), concat list đúng thứ tự, lỗi → CAM_CLIP_NO_FOOTAGE.
- Dispatcher: clip timeout → CAM_AGENT_TIMEOUT; response mediaKey → DeliveryEvidence đúng MediaType.
- API: 202 flow, shipper/owner auth, khoảng rỗng → missing flag.

## 8. Acceptance

- [ ] Scan QR đơn hàng → xem được clip mp4 30–60s quanh thời điểm đóng gói.
- [ ] Camera rút mạng giữa chừng → recorder tự reconnect; khoảng mất ghi nhận NO_FOOTAGE.
- [ ] Clip KHÔNG đi qua SignalR (chỉ mediaKey).
- [ ] Agent restart không mất segment cũ.
- [ ] Shop dùng Tapo C110 (~500k) vẫn được clip — không cần Hikvision.

## 9. Ràng buộc cứng (user directive 2026-12-03)

- **Không impact ngược:** `SegmentRecorder` chạy **song song**, không đụng luồng
  `EdgeCameraExecutor`/capture hiện có; camera chỉ record khi `record: true` trong
  `cameras.json` (default **false**); `ClipRequest` là method hub mới — agent cũ
  không hiểu thì bỏ qua, không crash; `DeliveryEvidence` chỉ thêm record
  `MediaType=video/mp4`, không đổi record ảnh.
- **TDD nghiêm chỉnh:** RED → GREEN → REFACTOR mỗi component; recorder/extractor
  test qua fake process + fake FS, không mock trực tiếp ffmpeg bằng cách giả.

## 10. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| ffmpeg version lệch trên box | Docker pin `jrottenberg/ffmpeg` hoặc apt pin + healthcheck |
| Đồng hồ agent lệch → clip sai mốc | Agent sync NTP + kèm `serverTime` trong heartbeat; cloud dùng giờ server |
| Storage đầy | Janitor cap + alert qua heartbeat telemetry |
| RTSP mất ổn định Wi-Fi | Khuyến nghị camera wired; retry backoff trong recorder |
| Presigned URL lộ | TTL 10', PUT-only, scope đúng key |

## 11. RV PROD (2026-12-04) — API LAYER PASS

Deploy `74e850c9`+`73ef4f70` (compose `Delivery__EvidenceEnabled` wired). Flag bật tạm qua `.env.gateway` → revert OFF sau RV. Owner JWT mint on-box (HS256, `Jwt__Secret` env — script fixed 2 lỗi: bytes repr `b'...'` trong token + HMAC ký trên repr thay vì bytes — `header + b"." + payload`).

**Tenant test:** `a5b6c7d8-1234-5678-9abc-def012345678` (27 DELIVERY orders) — lab tenant `87ab8074` 0 orders. Seed `ParkingCameras` row Purpose=Packing → reverted DELETE sau RV.

| Check | Kết quả |
|---|---|
| `GET packing-camera` no-auth | 302 cookie challenge ✓ |
| `GET packing-camera` +JWT (no cam) | 200 `{available:false}` ✓ |
| `GET packing-camera` +JWT (cam seeded) | 200 `{available:true, cameraId}` ✓ |
| `POST evidence/capture` (cam, no agent) | 200 `missing:true CAM_AGENT_OFFLINE` ✓ dispatcher path live |
| `POST evidence/clip` 30s (cam, no agent) | 200 `missing:true CAM_AGENT_OFFLINE` ✓ presigned PUT gen OK trước dispatch (R2 creds prod OK) |
| `POST evidence/clip` 300s > cap | 400 `EVID_CLIP_TOO_LONG` ✓ cap 90s live |
| `POST evidence/clip` to≤from | 400 `EVID_CLIP_RANGE_INVALID` ✓ |
| `GET evidence` list | 200 `[]` ✓ |

**Deferred:** clip end-to-end (cần edge box + ffmpeg + `record:true`), capture success (cần camera thật), shipper upload + QR `/d/{token}` (cần evidence record), metering emit (chỉ sau persist success).

## 12. RV PROD — END-TO-END PASS (2026-12-04, edge lab trên VPS)

Edge lab container stack trên `vanan_vanan-network` (dir `/opt/vanan/edge-lab/`):
`lab-mediamtx` (bluenviron/mediamtx:1.9.3) ← `lab-rtsp-src` (ffmpeg testsrc2 640x360@10fps 300k loop, entrypoint ffmpeg của `vanan-parking-edge:lab`) + `lab-snap` (busybox httpd serve snap.jpg) + `lab-edge` (agent, cameras.json mount ro, segments volume, MaxStorageMb=150, RetentionHours=6).

Image `vanan-parking-edge:lab` build LOCAL (Dockerfile += `apt-get install ffmpeg` + `COPY VanAn.Accounting/` cho transitive restore) → `docker save` 274MB → scp → `docker load` VPS. ⚠️ KHÔNG build trên VPS — lần trước làm sập prod 15'.

Seeds (tenant `a5b6c7d8-1234-5678-9abc-def012345678`): `ParkingEdgeAgents` (Id=`ec94e163-…`, KeyHash=hex SHA256, TenantId varchar) + `ParkingCameras` (Id=`e49ade4f-…`, GateCode=LAB1, Transport=0 EdgeAgent, Purpose=Packing). ⚠️ psql seed cần `docker exec -i` (không `-i` → stdin rỗng → insert mất tích).

| Check | Kết quả |
|---|---|
| Agent connect hub | `Edge agent connected` + LastSeenAt update ✓ (connect race pre-seed → reject 1 lần, retry OK) |
| Recorder | `ffmpeg recorder started` → segments `yyyyMMdd-HHmmss.mp4` 30s ghi liên tục ✓ |
| `POST evidence/clip` 60s | **201** + mediaKey `.mp4` — extract+concat+PUT R2 ✓ |
| `POST evidence/capture` | **201** + `.jpg` — http-snapshot provider → R2 ✓ |
| Presigned GET (Range 0-15) | **206** cả jpg + mp4 — object thật trong `vanan-guard-photos` ✓ |
| `GET /d/{token}` | **302** → presigned R2 URL ✓ |

**Finds:** `CAM_SSRF_BLOCKED` — `CameraEndpointValidator` chặn `edge://lab` scheme (chỉ http/https) + docker-net 172.18/16 không trong `Parking:AllowedPrivateCidrs` → fix Endpoint=`http://lab-snap:8080` + env `Parking__AllowedPrivateCidrs__0=172.18.0.0/16`. Guard hoạt động đúng design.

**Lab artifacts on VPS:** `/opt/vanan/edge-lab/{compose.lab.yml,cameras.json,agent.env,seed.sql,www/,segments/}` — xoá khi hết RV (`docker compose -f compose.lab.yml down` + DELETE 2 seed rows). Flag `DELIVERY_EVIDENCE_ENABLED=true` trong `.env.gateway` — **đang ON**.
