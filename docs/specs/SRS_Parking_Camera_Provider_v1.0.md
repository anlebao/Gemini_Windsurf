# SRS — Parking Camera Provider (tích hợp camera cho module giữ xe)

- **Mã:** SRS_Parking_Camera_Provider_v1.0
- **Trạng thái:** DRAFT 2026-12-03 — **phạm vi thu hẹp còn Tier 3 (box + IP camera)**
- **Tier 2 (BrowserDirect) đã chuyển sang:** `docs/specs/SRS_Guard_Offline_First_v1.0.md` (APPROVED 2026-12-03)
- **Nguồn:** directive user 2026-12-03 — *"bảo vệ không phải chụp hình bằng điện thoại… tích hợp camera… provider giống e-invoice để shop owner có nhiều lựa chọn khi mua camera"*
- **Nguyên tắc chi phối:** *camera là sensor, không phải tool của bảo vệ* · *provider registry* (đã có ở e-invoice/POS) · *degrade, không chặn cổng*
- **Phạm vi:** `2_Gateway` (API) · `3_CoreHub` (provider + service) · `5_WebApps/ShopERP` (UI) · `1_Shared` (Domain — Gate 5) · `6_Tests` · `6_Testing/rv-scripts`

---

## 0. Document control

| Mục | Nội dung |
|---|---|
| Thay thế | không (spec mới) |
| Liên quan | `docs/AI/tasks/guard_qr_verify/master_plan.md` (#126/#130/#147) · `docs/AI/tasks/ocr_hub/master_plan.md` (OCR biển) · `3_CoreHub/Services/Providers/EInvoice/*` (pattern nguồn) · `docs/AI/plans/parking-camera-provider-master-plan.md` |
| Mode implement | ANALYZE → IMPLEMENT theo từng sprint; Gate 5 cho `ParkingCamera` |
| Điều kiện DONE | TDD xanh · `guard-check.ps1` PASS · `dotnet build VanAn.sln` PASS · RV sweep 0 FAIL · `dotnet test` Core.Tests PASS |
| Doc commit policy | Tài liệu kiến trúc → **commit LOCAL, không push** (governance 2026-12-01) |

---

## 1. Bối cảnh & Mục tiêu

### 1.1 Vấn đề

Luồng giữ xe hiện tại buộc bảo vệ **cầm điện thoại, ngắm, bấm chụp** ảnh biển số cho từng lượt xe:

| # | Vấn đề | Evidence |
|---|---|---|
| P1 | Ảnh biển là **bắt buộc** ở API | `GuardController.Issue` trả 400 khi thiếu `PlatePhotoKey` (`2_Gateway/Controllers/GuardController.cs:168-169`) |
| P2 | Ảnh biển là **bắt buộc** ở Domain | `VehicleSession` ctor ném `ArgumentException` khi `platePhotoKey` rỗng (`1_Shared/Domain.cs:6153-6154`) |
| P3 | Guard phải thao tác 4–6 nút cho 1 lượt | `5_WebApps/ShopERP/Components/Pages/Guard/Scan.razor:45-53` |
| P4 | Camera sau điện thoại + `getUserMedia` — phụ thuộc tay người | `5_WebApps/ShopERP/wwwroot/js/guard-camera.js:95-118` |
| P5 | Không có cấu hình camera theo tenant — không thể dùng camera cố định | `grep ParkingCamera` → 0 kết quả |
| P6 | Không có lớp trừu tượng thiết bị → mỗi hãng sẽ phải hardcode | e-invoice đã có pattern, camera chưa |
| P7 | Ảnh khách (khuôn mặt) là dữ liệu cá nhân nhạy cảm, đang được khuyến khích chụp | `Scan.razor:86-97` (`details` "Ảnh khách") |

**Hệ quả nghiệp vụ:** chính bước chụp ảnh làm bảo vệ **rời mắt khỏi cổng** — tạo ra rủi ro mất xe mà bước đó định phòng ngừa. Ảnh chỉ là *bằng chứng sau sự việc*, không phải *biện pháp ngăn chặn*.

### 1.2 Mục tiêu đo được

| # | Mục tiêu | Chỉ số | Baseline | Target |
|---|---|---|---|---|
| G1 | Bảo vệ không thao tác camera khi cấp vé | Số thao tác/lượt | 4–6 | 1 |
| G2 | Thời gian cấp vé | p95 (giây) | 30–60 | ≤ 10 |
| G3 | Bằng chứng tự động | % lượt có ảnh do hệ thống chụp | 0% | ≥ 90% |
| G4 | Không chặn cổng khi camera lỗi | % lượt issue thành công khi camera offline | n/a | 100% |
| G5 | Shop owner tự chọn thiết bị | Số provider khả dụng | 0 | ≥ 2 (A) → ≥ 4 (C) |
| G6 | Giảm dữ liệu nhạy cảm | % lượt lưu ảnh khuôn mặt | ~100% | 0% (mặc định) |

### 1.3 Non-goals (v1)

- **Không** nhận dạng khuôn mặt / sinh trắc học.
- **Không** ANPR (nhận dạng biển tự động) — thuộc Sprint D, chỉ mở khi KPI chứng minh cần.
- **Không** điều khiển barrier/cổng tự động.
- **Không** ghi hình liên tục / VOD.
- **Không** thu phí giữ xe (module hiện miễn phí cho khách).
- **Không** bán hoặc phân phối hardware; không ràng buộc thương hiệu camera.
- **Không** thay đổi `VehicleSession` state machine trong v1 (dùng lại `PlatePhotoKey`).

---

## 2. Findings — hiện trạng có evidence

| Năng lực | Trạng thái | Evidence |
|---|---|---|
| Provider contract + capabilities | ✅ có (e-invoice) | `IEInvoiceProvider.cs:9-15,146-206` |
| Registry auto-discovery theo attribute | ✅ có | `EInvoiceProviderRegistry.cs:43-57` · `ProviderAttribute` (`POSProviderRegistry.cs:8-17`) |
| Factory resolve qua DI | ✅ có | `EInvoiceProviderFactory.cs:22-29` |
| Named `HttpClient` + config riêng từng hãng | ✅ có | `3_CoreHub/Program.cs:190-216` |
| UI quản lý/cấu hình provider | ✅ có | `ProviderManagement.razor:37-79` · `ProviderConfiguration.razor:46-55` |
| Guard issue/verify/checkout | ✅ có | `GuardController.cs` · `GuardService.cs:59-98` |
| Lưu ảnh R2 (presigned + server-side upload) | ✅ có | `IR2StorageService.cs:16-42` |
| OCR biển client-side (Tesseract/Paddle) | ✅ có | `guard-camera.js:18-35` · `docs/AI/tasks/ocr_hub/master_plan.md` |
| DataProtection (mã hóa secret) | ✅ có ở Gateway | `2_Gateway/Program.cs:171-181` |
| MediaMTX (RTSP/HLS) | ⚠️ có nhưng **tắt RTSP** | `config/mediamtx.yml:40-52` |
| **Cấu hình camera theo tenant** | ❌ thiếu | không có entity/DbSet |
| **Provider camera** | ❌ thiếu | không có `ICameraProvider` |
| **Edge agent tại shop** | ❌ thiếu | không có tiến trình chạy trong LAN shop |
| **ANPR server** | ❌ thiếu | OCR Hub R2 (EasyOCR) đang DEFERRED |

---

## 3. Personas & Journey

| Persona | Nhu cầu chính |
|---|---|
| **P1 Bảo vệ** | Cấp vé 1 chạm, không ngắm camera, không bị phân tâm khỏi cổng |
| **P2 Chủ shop** | Tự mua camera rẻ ở địa phương, tự cấu hình, không phụ thuộc VanAn |
| **P3 Khách gửi xe** | Vào/ra nhanh, không bị chụp mặt, có vé QR khi cần |
| **P4 Kỹ thuật/ops** | Một lỗi camera không làm sập luồng giữ xe; có log/health để xử lý |

```
Khách tới cổng
  → [Camera cố định] chụp frame (không ai bấm)
  → [Hệ thống] tạo VehicleSession + ảnh bằng chứng (nếu bật)
  → [Bảo vệ] 1 chạm "Cấp vé" / in vé
  → [Lúc ra] quét QR + đối chiếu biển → Checkout
  → [Nếu camera lỗi] vẫn cấp vé, đánh dấu "thiếu bằng chứng"
```

---

## 4. Nguyên tắc thiết kế

1. **Camera là sensor, không phải tool** — bảo vệ không thao tác thiết bị.
2. **Provider theo giao thức, không theo hãng** — ONVIF/HTTP snapshot phủ 90% camera rẻ.
3. **Tách 2 trục: Provider × Transport** — tránh bùng nổ tổ hợp (6 hãng × 3 topology).
4. **Degrade, không chặn** — camera lỗi ⇒ vẫn cấp vé, gắn cờ thiếu bằng chứng.
5. **Không lưu khuôn mặt mặc định** — chỉ ảnh biển/toàn cảnh cổng.
6. **Secret không rời DB dưới dạng plaintext** — mã hóa, mask UI, không log.
7. **Bring your own camera** — không bán hardware, không khóa hãng.
8. **Provider stateless** — test được 100% bằng `HttpMessageHandler` giả, không cần camera thật trong CI.
9. **Một cửa vào** — `ICameraProviderFactory`; module khác không `new` provider trực tiếp.
10. **Tenant isolation tuyệt đối** — mọi truy vấn có `TenantId`.

---

## 5. Kiến trúc

### 5.1 Hai trục tách biệt

```
                    ┌──────────────────────────────┐
                    │  ICameraProvider (giao thức) │
                    │  onvif · http-snapshot · ... │
                    └──────────────┬───────────────┘
                                   │ CaptureAsync(target)
        ┌──────────────────────────┼──────────────────────────┐
        │                          │                          │
  EdgeAgent                  VendorCloud                 GatewayDirect
  (LAN shop)                 (Imou/Ezviz/Tuya)           (public IP / RV mock)
        │                          │                          │
   Camera thật                Cloud API                   Camera thật
```

- **Provider** = cách nói chuyện với thiết bị (ONVIF SOAP, HTTP CGI/ISAPI, cloud REST).
- **Transport** = ai thực hiện lời gọi mạng (agent trong LAN, cloud, hay Gateway).
- v1 ship `EdgeAgent` (Sprint B) + `GatewayDirect` (chỉ cho lab/mock, có SSRF guard). `VendorCloud` ở Sprint C.

### 5.2 Vị trí trong code

```
3_CoreHub/Services/Providers/
  ProviderAttribute.cs                    ← A0: tách dùng chung
  Camera/
    ICameraProvider.cs                    ← A1
    CameraProviderRegistry.cs             ← A1
    ICameraProviderRegistry.cs            ← A1
    CameraProviderFactory.cs              ← A1
    ICameraProviderFactory.cs             ← A1
    Onvif/OnvifCameraProvider.cs          ← A2
    HttpSnapshot/HttpSnapshotCameraProvider.cs ← A3
3_CoreHub/Services/
  ICameraCaptureService.cs / CameraCaptureService.cs   ← A4
  ICameraCredentialProtector.cs / CameraCredentialProtector.cs ← A4
  ICameraEndpointValidator.cs / CameraEndpointValidator.cs     ← A4
3_CoreHub/Repositories/
  IParkingCameraRepository.cs / ParkingCameraRepository.cs     ← A4
2_Gateway/Controllers/
  ParkingCameraController.cs              ← A4
5_WebApps/ShopERP/
  Services/ParkingCameraApiClient.cs      ← A5
  Components/Pages/Parking/CameraList.razor    ← A5
  Components/Pages/Parking/CameraEdit.razor    ← A5
1_Shared/Domain.cs                        ← A4 (Gate 5)
```

### 5.3 Ràng buộc kiến trúc

- **Không** tạo `.csproj` mới trong Sprint A. Edge agent (Sprint B) là ngoại lệ **cần duyệt riêng**.
- Không business logic trong controller — controller chỉ map DTO → service.
- Domain thuần: không EF Core, không DataAnnotations, không `HttpClient`.
- Multi-tenant bắt buộc ở repository + service + controller.
- UI dùng UI Platform (`VanACard`, `VanAButton`, `VanAAlert`, `VanAInput`), không HTML thô.

---

## 6. Luồng nghiệp vụ

### 6.1 Cấu hình camera (Owner)

1. Owner mở `/parking/cameras` → thấy danh sách provider + capability matrix.
2. Chọn provider (vd `onvif`), nhập endpoint `http://192.168.1.64`, username/password, gate code.
3. Bấm **"Test kết nối"** → hệ thống gọi `HealthCheckAsync` + `CaptureAsync`, trả latency + error code + ảnh preview (presigned URL 5 phút).
4. Lưu → credential được mã hóa; response **không** trả password.
5. Có thể tắt (`IsEnabled=false`) mà không xóa lịch sử.

### 6.2 Cấp vé có snapshot tự động (Guard)

1. Guard mở `/guard/scan`, chọn cổng (nếu nhiều camera).
2. Bấm **"Cấp vé"** → `POST /api/guard/issue` với `cameraId` (optional).
3. Gateway gọi `ICameraCaptureService.CaptureForIssueAsync(tenantId, cameraId)`.
4. Ảnh JPEG → validate → upload R2 → trả `PlatePhotoKey`.
5. `VehicleSession` tạo với `PlatePhotoKey` (hoặc rỗng nếu capture fail).
6. Nếu capture fail: `Issue` **vẫn thành công**, response kèm `evidenceMissing=true` + `errorCode`.

### 6.3 Camera lỗi (fallback chain)

```
Camera cấu hình → ONVIF/HTTP snapshot
      │ fail (timeout/auth/unreachable)
      ▼
Tablet camera (Phase 0.5) — nếu guard bật
      │ fail / không bật
      ▼
Không ảnh — issue vẫn thành công, gắn cờ EvidenceMissing
```

### 6.4 Đổi provider

- `ProviderId` **bất biến** sau khi tạo (INV-CAM-07). Muốn đổi → tạo camera mới, tắt camera cũ.
- Lý do: capability khác nhau (PTZ/stream), tránh cấu hình nửa vời.

### 6.5 Test kết nối

- `POST /api/parking/cameras/{id}/test` → `CameraTestResult`:
  `{ reachable, snapshotOk, latencyMs, errorCode, previewUrl, previewKey }`.
- Preview key TTL 5 phút, **không** lưu DB.
- Test không ghi đè `LastHealthOk` nếu đang trong giờ cao điểm? → v1: có ghi, kèm `Source=ManualTest`.

---

## 7. Requirements — Functional

### 7.1 Provider framework

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-CAM-01 | Registry tự phát hiện provider qua `[Provider(id)]` + `AutoRegisterFromAssembly` | P0 |
| FR-CAM-02 | `GET /api/parking/providers` trả danh sách `{id, name, capabilities, transport}` | P0 |
| FR-CAM-03 | Factory resolve provider theo `providerId`; ID lạ → lỗi rõ ràng, không `NullReference` | P0 |
| FR-CAM-04 | Provider **stateless** — không giữ state per-camera trong field instance | P0 |

### 7.2 Cấu hình camera

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-CAM-05 | CRUD `ParkingCamera` theo tenant; Owner-only | P0 |
| FR-CAM-06 | Nhiều camera/tenant, phân biệt bằng `GateCode` (`IN-1`, `OUT-1`) | P0 |
| FR-CAM-07 | Credential mã hóa at-rest; response luôn mask (`••••`) | P0 |
| FR-CAM-08 | `ProviderId` bất biến sau create | P0 |
| FR-CAM-09 | Tắt camera (`IsEnabled=false`) không xóa bản ghi/lịch sử | P0 |
| FR-CAM-10 | Validate endpoint: scheme http/https, host hợp lệ, không chứa userinfo | P0 |

### 7.3 Capture

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-CAM-11 | `POST /api/parking/cameras/{id}/capture` → JPEG → R2 → `{key, previewUrl, latencyMs}` | P0 |
| FR-CAM-12 | Capture-on-issue: `IssueRequest.CameraId?`; thành công ⇒ `PlatePhotoKey` non-empty | P0 |
| FR-CAM-13 | Capture fail **không** làm fail issue; trả `evidenceMissing=true` + `errorCode` | P0 |
| FR-CAM-14 | Validate ảnh: `image/jpeg`, magic bytes `FF D8 FF`, ≤ 2 MB | P0 |
| FR-CAM-15 | Timeout mặc định 5s; circuit breaker dùng `ICircuitBreakerService` sẵn có (5 fail/60s → mở 60s) | P0 |
| FR-CAM-16 | `POST /api/parking/cameras/{id}/test` trả reachable/snapshotOk/latency/errorCode/preview | P0 |
| FR-CAM-17 | Ghi `LastHealthAt`, `LastHealthOk`, `LastErrorCode` sau mỗi capture/test | P0 |

### 7.4 Provider implementations

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-CAM-18 | `onvif`: GetCapabilities → GetProfiles → GetSnapshotUri → GET ảnh; hỗ trợ Digest + Basic | P0 |
| FR-CAM-19 | `http-snapshot`: URL template + preset Hikvision ISAPI / Dahua CGI (Reolink P1 — cần token flow) | P0 |
| FR-CAM-20 | Cả 2 provider trả `CameraCaptureResult` thống nhất, không ném exception ra ngoài | P0 |

### 7.5 UI & vận hành

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| FR-CAM-21 | `/parking/cameras`: danh sách + trạng thái health + capability matrix provider | P0 |
| FR-CAM-22 | `/parking/cameras/{id}`: form cấu hình + Test kết nối + preview ảnh | P0 |
| FR-CAM-23 | NavMenu nhóm "Cài đặt" → "Camera giữ xe" | P0 |
| FR-CAM-24 | Feature flag `Parking:CameraProviderEnabled` (default **false**) | P0 |
| FR-CAM-25 | Audit: log mọi thay đổi cấu hình (ai, khi nào, field nào) — **không** log credential | P0 |
| FR-CAM-26 | Danh mục "camera đã kiểm chứng" (static JSON, không bán hardware) | P1 |

---

## 8. Requirements — Non-functional

| ID | Yêu cầu | Ngưỡng |
|---|---|---|
| NFR-CAM-01 | Snapshot latency p95 | ≤ 3s (EdgeAgent/LAN) · ≤ 8s (VendorCloud) |
| NFR-CAM-02 | Capture failure rate (không tính camera offline) | < 2% |
| NFR-CAM-03 | Issue success khi camera offline | 100% |
| NFR-CAM-04 | Không secret trong log/response/telemetry | 0 occurrence (test assert) |
| NFR-CAM-05 | Unit test provider không cần camera thật | 100% qua `HttpMessageHandler` giả |
| NFR-CAM-06 | Multi-tenant isolation | Test cross-tenant trả 404/403 |
| NFR-CAM-07 | Không thêm NuGet mới | trừ khi được duyệt |
| NFR-CAM-08 | UI Platform compliance | 0 HTML/CSS thô cho control có sẵn |
| NFR-CAM-09 | Build + guard-check | PASS trước mọi PR |
| NFR-CAM-10 | Coverage provider core | ≥ 85% dòng cho `Onvif` + `HttpSnapshot` |

---

## 9. Mô hình dữ liệu

### 9.1 `ParkingCamera` (Gate 5 — PG, `VanAnDbContext`)

```
ParkingCamera : BaseEntity, IMustHaveTenant
- ParkingCameraId (VO)            // Ignore ở EF — Single-Identity
- GateCode (string, 32)           // "IN-1" | "OUT-1"
- DisplayName (string, 128)
- ProviderId (string, 32)         // "onvif" | "http-snapshot" | ...
- Transport (CameraTransport)     // EdgeAgent | VendorCloud | GatewayDirect
- Endpoint (string, 512)          // http(s)://host[:port]
- SnapshotUrlTemplate (string?)   // chỉ http-snapshot
- ChannelId (int?)                // ONVIF profile / camera channel
- UsernameCipher (string?)        // DataProtection
- PasswordCipher (string?)        // DataProtection
- IsEnabled (bool)
- LastHealthAt (DateTime?)
- LastHealthOk (bool?)
- LastErrorCode (string?)
- CapabilitiesJson (string?)      // cache capability snapshot
```

**Quy tắc:**
- Constructor set `Id = ParkingCameraId.Value` (Single-Identity).
- EF: `builder.Ignore(c => c.ParkingCameraId)`; index `(TenantId, GateCode)` unique filtered.
- `ProviderId` có `protected set` — không có method đổi.
- Không lưu credential plaintext ở bất kỳ cột nào.

### 9.2 `CameraTransport` (enum, Domain)

```
EdgeAgent = 0      // agent trong LAN shop (Sprint B)
VendorCloud = 1    // Imou/Ezviz/Tuya (Sprint C)
GatewayDirect = 2  // Gateway gọi trực tiếp — chỉ lab/RV
```

### 9.3 Không đổi `VehicleSession` trong v1

- Dùng lại `PlatePhotoKey` (string, NOT NULL) — khi không có ảnh lưu `""`.
- `PlateNumber` vẫn optional.
- Nếu sau này cần `ExitSnapshotKey`/`PlateSource` → sprint riêng (Gate 5).

### 9.4 Migration

- `3_CoreHub/Infrastructure/Migrations/*_AddParkingCameras.cs` — 1 CREATE TABLE + 1 unique index.
- Không DROP cột nào. Verify script trước khi apply: `grep -c "DROP" == 0`.

---

## 10. API surface

| Method | Route | Auth | Mô tả |
|---|---|---|---|
| GET | `/api/parking/providers` | Owner | Danh sách provider + capabilities |
| GET | `/api/parking/cameras` | Owner | Danh sách camera của tenant |
| POST | `/api/parking/cameras` | Owner | Tạo camera |
| GET | `/api/parking/cameras/{id}` | Owner | Chi tiết (credential masked) |
| PUT | `/api/parking/cameras/{id}` | Owner | Cập nhật (trừ `ProviderId`) |
| POST | `/api/parking/cameras/{id}/disable` | Owner | Tắt (không xóa) |
| DELETE | `/api/parking/cameras/{id}` | Owner | Xóa cấu hình (hard delete, có audit; không xóa `VehicleSession`/ảnh) |
| POST | `/api/parking/cameras/{id}/test` | Owner | Test kết nối + preview |
| POST | `/api/parking/cameras/{id}/capture` | Guard | Chụp + upload R2 |
| POST | `/api/guard/issue` (mở rộng) | Guard | Thêm `cameraId?` → capture-on-issue |

**Error codes chuẩn:**

| Code | HTTP | Nghĩa |
|---|---|---|
| `CAM_DISABLED` | 409 (camera tắt) / 503 (feature flag off) | Không chụp được |
| `CAM_NOT_FOUND` | 404 | Không tồn tại / khác tenant |
| `CAM_TIMEOUT` | 504 | Quá timeout |
| `CAM_AUTH_FAILED` | 502 | 401/403 từ camera |
| `CAM_UNREACHABLE` | 502 | DNS/TCP fail |
| `CAM_INVALID_RESPONSE` | 502 | Không phải JPEG hợp lệ |
| `CAM_TOO_LARGE` | 413 | > 2 MB |
| `CAM_SSRF_BLOCKED` | 400 | Endpoint vi phạm allowlist |
| `CAM_UNSUPPORTED` | 422 | Provider không hỗ trợ snapshot |
| `CAM_AGENT_OFFLINE` | 502 | Edge agent (Sprint B) không kết nối |
| `CAM_AGENT_TIMEOUT` | 504 | Edge agent (Sprint B) không phản hồi trong 8s |

---

## 11. Invariants

| ID | Invariant |
|---|---|
| INV-CAM-01 | `ParkingCamera.Id == ParkingCameraId.Value` ngay sau construct |
| INV-CAM-02 | Mọi truy vấn `ParkingCamera` có `TenantId`; không endpoint nào trả dữ liệu tenant khác |
| INV-CAM-03 | Credential không bao giờ xuất hiện plaintext trong response/log/exception message |
| INV-CAM-04 | `CaptureAsync` không ném exception ra caller — luôn trả `CameraCaptureResult` |
| INV-CAM-05 | Capture fail không làm fail `Issue` (issue vẫn 201/200) |
| INV-CAM-06 | Provider instance không giữ state per-camera (thread-safe) |
| INV-CAM-07 | `ProviderId` không đổi được sau create |
| INV-CAM-08 | DB chỉ lưu R2 key, không lưu bytes ảnh |
| INV-CAM-09 | Ảnh lưu phải là JPEG ≤ 2 MB |
| INV-CAM-10 | Endpoint phải qua `ICameraEndpointValidator` trước mọi lời gọi mạng |
| INV-CAM-11 | Disable không xóa bản ghi; lịch sử session giữ nguyên |
| INV-CAM-12 | Provider camera không chụp/lưu khuôn mặt — chỉ ảnh biển/toàn cảnh cổng |

---

## 12. Threat model

| # | Threat | Tác động | Giảm thiểu |
|---|---|---|---|
| T1 | Credential camera bị đọc từ DB | Chiếm camera | Mã hóa DataProtection; key ring quyền hạn chế; không backup plaintext |
| T2 | Credential rò trong log/exception | Chiếm camera | Redaction + test assert `password` không xuất hiện trong log |
| T3 | **SSRF**: endpoint trỏ `169.254.169.254` / `localhost` / IP public | Truy cập metadata cloud, quét nội bộ | Allowlist RFC1918; chặn link-local/loopback/metadata; resolve DNS rồi kiểm tra IP; chặn redirect |
| T4 | Tenant A đọc camera tenant B | Lộ cấu hình | Tenant filter + test cross-tenant 404 |
| T5 | Ảnh bị thay thế/phát lại | Sai bằng chứng | Gắn `capturedAt` + `sessionId`; lưu `imageHash` trong `GuardScanLog` (P1) |
| T6 | Camera chậm làm treo request | DoS nội bộ | Timeout 5s + circuit breaker + capture async không chặn UI |
| T7 | Vendor cloud gửi dữ liệu ra nước ngoài | Tuân thủ NĐ 13 | Ghi rõ region trong capability; shop chọn; mặc định tắt |
| T8 | Nhân viên đổi cấu hình trái phép | Mất kiểm soát | OwnerOnly + audit log |
| T9 | URL chứa `user:pass@host` bị log | Lộ secret | Validator từ chối userinfo trong URL |

---

## 13. KPIs

| KPI | Cách đo | Target |
|---|---|---|
| K1 Thời gian cấp vé | `Issue` duration histogram | p95 ≤ 10s |
| K2 Tỷ lệ ảnh tự động | `capture_success / issue_total` | ≥ 90% |
| K3 Capture success rate | `capture_success / capture_attempt` | ≥ 98% |
| K4 Camera offline | thời gian `LastHealthOk=false` | < 1h/tháng/camera |
| K5 Evidence missing | `issue_total - capture_success` | < 10% |
| K6 Thao tác/lượt | UI telemetry | 1 |

---

## 14. Acceptance & RV (sweep-first)

### 14.1 Điều kiện acceptance

- [ ] Tất cả test trong task card xanh **trước** khi viết implementation (TDD).
- [ ] `guard-check.ps1` PASS.
- [ ] `dotnet build VanAn.sln` 0 error.
- [ ] `dotnet test 6_Tests/VanAn.Core.Tests` PASS (không regression e-invoice/POS provider).
- [ ] RV sweep `parking-camera-rv-sweep.mjs` 0 FAIL.
- [ ] Không credential nào xuất hiện trong report/log.

### 14.2 RV sweep-first (bắt buộc)

> Không fix case-by-case. Viết sweep toàn diện **trước**, chạy 1 lần thu toàn bộ FAIL, phân tích theo cụm, fix 1 lần, deploy 1 lần, re-sweep toàn bộ.

Script: `6_Testing/rv-scripts/parking-camera-rv-sweep.mjs` (~40 checks)

| Lớp | Nội dung | Số check |
|---|---|---|
| L0 Registry | `GET /api/parking/providers` trả `onvif` + `http-snapshot`; capabilities đúng; `[Provider]` attribute được discovery | 6 |
| L1 API | 401 không token · 403 sai role · CRUD · validate endpoint (scheme, userinfo) · SSRF block · disable không xóa · cross-tenant 404 | 14 |
| L2 Static/DB | migration `AddParkingCameras` đã apply · bảng tồn tại · response không chứa password · log không chứa password · static asset marker | 8 |
| L3 UI | `/parking/cameras` render · capability matrix · form tạo · Test kết nối với mock camera · preview ảnh · alert lỗi | 8 |
| L4 Flow | Issue có camera → `PlatePhotoKey` non-empty · Issue khi camera offline → vẫn thành công + `evidenceMissing=true` · verify hiện ảnh | 4 |

**Mock camera:** container node trên `vanan-shop-a`, phục vụ `GET /snapshot` trả JPEG 1×1 + `GET /onvif/...` trả SOAP fixture. Gateway gọi qua VPC internal IP (`10.x`) → hợp lệ với allowlist RFC1918. Không dùng camera thật trong sweep.

**Self-clean:** sweep tạo camera với `GateCode=RV-{timestamp}`, cuối run disable + xóa bản ghi; assert `count=0` sau cleanup.

**Report:** `.devin/parking-camera-rv-report.json` — mỗi check `[PASS]/[FAIL]` + response detail.

---

## 15. Phasing

| Sprint | Nội dung | Điều kiện DONE |
|---|---|---|
| **A** | Provider contract + registry + factory + ONVIF + HTTP snapshot + `ParkingCamera` + API + Admin UI + mock-based RV | Sweep L0–L3 0 FAIL (L4 một phần) |
| **B** | Edge agent trong LAN shop + transport `EdgeAgent` + capture-on-issue thật | Sweep L4 0 FAIL với camera thật (Tapo/Hikvision) |
| **C** | `imou-cloud` + `ezviz-cloud` (VendorCloud) | 2 provider cloud test được end-to-end |
| **D** | ANPR + barrier + 4-eyes override | Chỉ mở khi KPI G3/G4 đạt và có yêu cầu |

**Lưu ý quan trọng:** Sprint A **chưa** chụp được camera trong LAN shop thật (Gateway cloud không reach được `192.168.x.x`). Sprint A chứng minh contract + UI + provider bằng mock/VPC; Sprint B mới là "bật production".

---

## 16. Tái sử dụng — không rebuild

| Thành phần | Dùng lại |
|---|---|
| Provider registry/factory/attribute | `EInvoiceProviderRegistry`, `EInvoiceProviderFactory`, `ProviderAttribute` |
| UI pattern | `ProviderManagement.razor`, `ProviderConfiguration.razor` |
| Lưu ảnh | `IR2StorageService.GenerateKey/UploadObjectAsync/GetPresignedDownloadUrl` |
| Mã hóa | `IDataProtectionProvider` (đã đăng ký ở Gateway) |
| Guard flow | `GuardController.Issue`, `GuardService.IssueAsync`, `VehicleSession` |
| OCR biển | `guard-camera.js` scan loop + `PlateNormalizer` (fallback khi không camera) |
| RV | `6_Testing/rv-scripts/*.mjs` pattern + `.devin/rules/runtime-verification.md` |

---

## 17. Rủi ro

| # | Rủi ro | Xác suất | Tác động | Giảm thiểu |
|---|---|---|---|---|
| R1 | Shop owner mua camera không hỗ trợ ONVIF/HTTP | Cao | Không dùng được | Danh mục "đã kiểm chứng" + hướng dẫn chọn |
| R2 | Camera rẻ thiếu WDR → biển cháy sáng | Cao | Ảnh vô dụng | Hướng dẫn đặt điểm dừng + chỉnh exposure; không hứa ANPR |
| R3 | Sprint A tưởng là "đã xong" nhưng chưa chụp được LAN | Trung bình | Kỳ vọng sai | Ghi rõ trong SRS §15 + master plan |
| R4 | Credential bị lộ qua log | Trung bình | Bảo mật | Redaction + test assert |
| R5 | SSRF qua endpoint tùy biến | Trung bình | Bảo mật cloud | Allowlist + DNS re-check |
| R6 | Camera chết giữa giờ cao điểm | Cao | Mất bằng chứng | Fallback + cờ EvidenceMissing |
| R7 | Edge agent (Sprint B) cần csproj mới | Chắc chắn | Governance | Xin duyệt riêng trước khi code |
| R8 | Vendor cloud thay đổi API | Trung bình | Provider hỏng | Contract test + health check + version pin |

---

## 18. Decision log

| ID | Quyết định | Lý do | Trạng thái |
|---|---|---|---|
| D1 | Copy pattern e-invoice (stateless interface + registry + factory + attribute) | Đã chứng minh, giảm học phí | Đề xuất |
| D2 | Tách `Provider` × `Transport` | 6 hãng × 3 topology nếu gộp = bùng nổ | Đề xuất |
| D3 | v1 chỉ `onvif` + `http-snapshot` | Phủ 90% camera rẻ, không phụ thuộc hãng | Đề xuất |
| D4 | Ảnh không bắt buộc; camera lỗi không chặn cổng | Mục tiêu G4, tránh sự cố vận hành | Đề xuất |
| D5 | Credential mã hóa DataProtection | Đã có hạ tầng ở Gateway | Đề xuất |
| D6 | Không lưu ảnh khuôn mặt mặc định | NĐ 13/2023/NĐ-CP + không cần cho mục tiêu | Đề xuất |
| D7 | Không bán hardware | Giữ lợi thế "bring your own camera" | Đề xuất |
| D8 | `ProviderId` bất biến | Tránh cấu hình nửa vời | Đề xuất |
| D9 | Feature flag default off | An toàn rollout | Đề xuất |
| D10 | Sprint A dùng mock/VPC, Sprint B mới bật LAN | Trung thực về giới hạn topology | Đề xuất |
| D11 | Tách `ProviderAttribute` ra namespace dùng chung trước khi thêm registry thứ 3 | Tránh import chéo POS↔EInvoice↔Camera | Đề xuất |

---

## 19. Open questions

| ID | Câu hỏi | Ảnh hưởng | Đề xuất mặc định |
|---|---|---|---|
| Q1 | Edge agent đóng gói thế nào (Docker box / Android / mini PC)? | Sprint B, csproj mới | Docker trên mini PC/Android box; xin duyệt |
| Q2 | Có cần live view trên tablet không? | ONVIF/RTSP, băng thông | Không ở v1; chỉ snapshot |
| Q3 | Retention ảnh bao lâu? | R2 cost + NĐ 13 | 30 ngày, cấu hình per tenant |
| Q4 | Có thu phí giữ xe trong tương lai? | Thiết kế session/vé | Không — ngoài scope |
| Q5 | Có mở ANPR khi nào? | Sprint D | Khi K2 < 90% hoặc shop yêu cầu ticketless |
| Q6 | Có cần camera cho cả làn xe máy và ô tô? | Số camera/cổng | 1 camera góc rộng/cổng là đủ v1 |
