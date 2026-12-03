# Task Card — B1: Edge agent (LAN capture) — DESIGN FIRST

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §5.1, §15 (Sprint B), Q1
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §2.4, §4
- **Wave:** B1 (gộp B1–B3: agent + transport + fallback + telemetry) · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** **CÓ** (`ParkingEdgeAgent`)
- **Phụ thuộc:** A6 (Sprint A xong, sweep L0–L3 sạch)
- **Trạng thái:** ✅ IMPLEMENTED (19/19 test xanh — entity 3, repo 2, dispatcher 8, agent executor 4, capture path 2)
- Ngày hoàn thành: 2026-12-03 · commit trên `feature/guard-offline-first`
- Entity `ParkingEdgeAgent` + migration `AddParkingEdgeAgents` (CREATE TABLE + unique (TenantId,Name), 0 drop)
- `ParkingEdgeHub` `/hubs/parking-edge` (auth `?agentId=&key=` → SHA256 vs KeyHash, Touch LastSeenAt)
- `EdgeCaptureDispatcher` singleton: correlation→TCS, timeout 8s→CAM_AGENT_TIMEOUT, offline→CAM_AGENT_OFFLINE, >2MB→CAM_TOO_LARGE; request chỉ chứa correlationId+cameraId (KHÔNG password/endpoint)
- `CameraCaptureService`: transport EdgeAgent → dispatcher, bypass decrypt+provider+circuit breaker; capture fail → evidenceMissing (không block issue)
- Agent `12_ParkingEdge/vanan-parking-edge` (Worker, net8, ref CoreHub tái dùng providers — B1-D2): CameraMap local config, EdgeCameraExecutor, EdgeWorker (reconnect tự động, heartbeat 30s), Dockerfile + docker-compose (restart unless-stopped, log rotate 10m×3, EDGE__KEY env)
- Còn lại: sweep L4 với camera thật (RV — cần deploy + box), hub auth unit test trực tiếp (cover gián tiếp qua repo bypass test + SHA256 trong hub chưa có test riêng)

---

## 1. Vì sao bắt buộc phải có edge agent

| Phương án | Kết luận |
|---|---|
| Gateway/ShopERP cloud gọi thẳng `192.168.x.x` | ❌ Không reach được (NAT) |
| Browser HTTPS gọi `http://camera` | ❌ Mixed content bị chặn |
| Port-forward camera ra internet | ❌ Bảo mật kém, không scale |
| VPN site-to-site mỗi shop | ❌ Vận hành nặng |
| Vendor cloud (Imou/Ezviz/Tuya) | ⚠️ Chỉ phủ một số hãng — Sprint C |
| **Edge agent trong LAN** | ✅ Phủ mọi camera ONVIF/HTTP, outbound-only |

**Kết luận:** muốn dùng camera rẻ phổ thông (Tapo/Hikvision/Dahua/Reolink) thì edge agent là mảnh ghép bắt buộc.

---

## 2. Kiến trúc

```
┌ Shop LAN ────────────────────────────────┐        ┌ Cloud ──────────────────┐
│  Camera ──ONVIF/HTTP──► Edge Agent        │        │  Gateway                │
│                         (Docker/mini PC)  │◄──────►│   ParkingEdgeHub        │
│                         local config      │ SignalR│   EdgeCaptureDispatcher │
│                         (credentials)     │ outbound│  CameraCaptureService  │
└──────────────────────────────────────────┘        └─────────────────────────┘
```

**Nguyên tắc bảo mật quan trọng:** credential camera **ở lại edge**. Cloud chỉ gửi `cameraId` + `correlationId`, không bao giờ gửi username/password xuống agent hay ngược lên cloud.

---

## 3. Scope

### Trong scope
- Project mới `12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj` (console worker, .NET 8).
- Dockerfile + `docker-compose.parking-edge.yml`.
- `ParkingEdgeHub` (Gateway, `/hubs/parking-edge`).
- `IEdgeCaptureDispatcher` + impl (correlation → `TaskCompletionSource`).
- Entity `ParkingEdgeAgent` (Gate 5): `AgentId`, `TenantId`, `KeyHash`, `LastSeenAt`, `IsEnabled`.
- `CameraTransport.EdgeAgent` path trong `CameraCaptureService`.
- Agent: local camera map, reconnect/backoff, heartbeat 30s, capture qua provider (reference `3_CoreHub`).
- Error codes mới: `CAM_AGENT_OFFLINE`, `CAM_AGENT_TIMEOUT`.
- Tests: hub auth, dispatcher timeout/offline, payload không chứa password, agent capture.

### Ngoài scope
- Auto-discovery camera (WS-Discovery).
- Live view/stream.
- Cập nhật agent từ xa (OTA).
- Multi-agent/tenant phức tạp (v1: 1 agent/tenant; P1 mở rộng).

---

## 4. Quyết định cần duyệt

| # | Quyết định | Đề xuất | Vì sao |
|---|---|---|---|
| B1-D1 | Tạo `.csproj` mới cho agent | **CÓ** | Governance cấm csproj mới nếu chưa duyệt |
| B1-D2 | Agent reference `3_CoreHub` để tái dùng provider | **CÓ** (v1) | Tránh nhân đôi code ONVIF/HTTP; chấp nhận image nặng hơn (~120 MB) |
| B1-D3 | Tách `VanAn.Camera.Providers` shared lib | **KHÔNG v1** | Thêm csproj thứ 2; chỉ làm nếu image size thành vấn đề |
| B1-D4 | Credential lưu ở agent local config | **CÓ** | Không gửi secret qua cloud |
| B1-D5 | 1 agent/tenant | **CÓ** v1 | Đơn giản; multi-agent P1 |
| B1-D6 | Auth agent = per-agent key (hash trong DB) | **CÓ** | Không dùng chung 1 key toàn hệ thống |
| B1-D7 | Đóng gói Docker trên mini PC/Android box | **CÓ** | Chạy được trên box 2–4tr; không cần Android app |

---

## 5. Domain change (Gate 5)

```csharp
public class ParkingEdgeAgent : BaseEntity, IMustHaveTenant
{
    public ParkingEdgeAgentId ParkingEdgeAgentId { get; protected set; } = null!;
    public string Name { get; protected set; } = "";
    public string KeyHash { get; protected set; } = "";   // SHA256(key) — không lưu raw
    public DateTime? LastSeenAt { get; protected set; }
    public bool IsEnabled { get; protected set; }
    public void Touch();          // cập nhật LastSeenAt
    public void Disable();
}
public record ParkingEdgeAgentId(Guid Value);
```

- Migration `AddParkingEdgeAgents` — CREATE TABLE only.
- Không đổi `ParkingCamera` (đã có `Transport=EdgeAgent`).

---

## 6. Command flow (chi tiết)

```
POST /api/parking/cameras/{id}/capture
  → CameraCaptureService.CaptureAsync
      → camera.Transport == EdgeAgent
          → IEdgeCaptureDispatcher.RequestAsync(tenantId, cameraId, timeout=8s)
              → hub.Clients.Client(connId).SendAsync("CaptureRequest", { correlationId, cameraId })
              → await TCS (timeout 8s)
          → CameraCaptureResult
      → validate + upload R2 + MarkHealth
```

Agent:

```
CaptureRequest { correlationId, cameraId }
  → localMap[cameraId] (endpoint, providerId, credentials)
  → provider.CaptureAsync(target)
  → hub.InvokeAsync("CaptureResponse", { correlationId, success, jpegBase64?, errorCode, latencyMs })
```

**Quy tắc:**
- `correlationId` = GUID; dispatcher giữ map `Guid → TCS`, xóa sau khi xong/timeout.
- Timeout 8s (lớn hơn provider timeout 5s).
- Agent offline → `CAM_AGENT_OFFLINE`; timeout → `CAM_AGENT_TIMEOUT`.
- Response > 2 MB bị từ chối ở dispatcher (không nhận).
- Không log `jpegBase64`.

---

## 7. Agent config

```json
{
  "Gateway": { "BaseUrl": "https://api2.khachvip.online" },
  "Edge": { "AgentId": "…", "Key": "…", "HeartbeatSeconds": 30 },
  "Cameras": [
    {
      "cameraId": "…",
      "providerId": "onvif",
      "endpoint": "http://192.168.1.64",
      "username": "admin",
      "password": "…",
      "channelId": 1
    }
  ]
}
```

- `Key` đọc từ env `EDGE__KEY` (ưu tiên) hoặc file quyền 600.
- Không log config; mask password khi in startup summary.

---

## 8. TDD plan

### 8.1 Gateway / dispatcher (10)

| # | Test | Kỳ vọng |
|---|---|---|
| 1 | `Hub_NoKey_RejectsConnection` | 401 |
| 2 | `Hub_DisabledAgent_RejectsConnection` | 403 |
| 3 | `Hub_ValidKey_AcceptsAndTouchesLastSeen` | `LastSeenAt` cập nhật |
| 4 | `Dispatcher_AgentConnected_ReturnsCapture` | success |
| 5 | `Dispatcher_AgentOffline_ReturnsAgentOffline` | `CAM_AGENT_OFFLINE` |
| 6 | `Dispatcher_Timeout_ReturnsAgentTimeout` | `CAM_AGENT_TIMEOUT` |
| 7 | `Dispatcher_DuplicateCorrelation_FirstWins` | không treo |
| 8 | `Dispatcher_ResponseTooLarge_Rejected` | `CAM_TOO_LARGE` |
| 9 | `Dispatcher_Payload_DoesNotContainPassword` | serialize request → không có "password" |
| 10 | `Dispatcher_Cancellation_CleansPendingMap` | map rỗng sau cancel |

### 8.2 Agent (6)

| # | Test |
|---|---|
| 11 | `Agent_UnknownCameraId_ReturnsUnsupported` |
| 12 | `Agent_KnownCamera_CapturesAndResponds` |
| 13 | `Agent_ProviderFail_ReturnsErrorCode_NoThrow` |
| 14 | `Agent_Reconnect_ResubscribesHeartbeat` |
| 15 | `Agent_Startup_DoesNotLogPassword` |
| 16 | `Agent_CameraConfig_FromEnv_OverridesFile` |

### 8.3 Integration (4)

| # | Test |
|---|---|
| 17 | `Capture_TransportEdgeAgent_DispatchesToHub` |
| 18 | `Capture_AgentOffline_DoesNotBlockIssue` |
| 19 | `Issue_EdgeAgentTimeout_EvidenceMissingTrue` |
| 20 | `Health_MarksAgentOffline_AfterHeartbeatMiss` |

---

## 9. Ops

| # | Hạng mục |
|---|---|
| O1 | Box tại shop: mini PC/Android box ≥ 2GB RAM, Docker |
| O2 | Outbound HTTPS tới Gateway (443) — **không mở inbound** |
| O3 | `docker-compose.parking-edge.yml` với `restart: unless-stopped` |
| O4 | Healthcheck container gọi `GET /health` nội bộ |
| O5 | Log rotate 10 MB × 3 |
| O6 | Hướng dẫn shop: cắm LAN, nhập config, kiểm tra "Online" trên UI |

---

## 10. Acceptance

- [ ] 20 test xanh.
- [ ] Agent offline không làm fail issue (test 18/19).
- [ ] Request từ cloud → agent không chứa password (test 9).
- [ ] Agent reconnect sau mất mạng < 60s.
- [ ] Sweep L4 4/4 với camera thật (Tapo + Hikvision).
- [ ] Không mở port inbound tại shop.

---

## 11. RV (mở rộng A6)

| Check | Kỳ vọng |
|---|---|
| Agent online → UI hiện "Online" | true |
| Capture camera thật (Tapo) | ảnh JPEG thật |
| Rút mạng agent | `CAM_AGENT_OFFLINE`, issue vẫn OK |
| Rút điện camera | `CAM_UNREACHABLE`, issue vẫn OK |
| Agent restart | tự reconnect, không cần thao tác |
| Log agent | không chứa password |

---

## 12. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Box tại shop bị mất điện | `restart: unless-stopped` + fallback issue |
| Agent lỗi version | Pin image tag; healthcheck |
| Key agent lộ | Hash trong DB; rotate được; disable agent |
| Agent bị dùng để SSRF nội bộ | Agent chỉ capture cameraId có trong local config; cloud không gửi URL |
| Image nặng do reference CoreHub | Đo size; nếu > 200 MB → tách shared lib (B1-D3) |
