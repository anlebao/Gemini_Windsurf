# Task Card — A3: HTTP snapshot camera provider

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §7.4 (FR-CAM-19), §12 (T3, T9)
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §4
- **Wave:** A3 / 6 · **Mode:** IMPLEMENT (TDD) · **Gate 5:** KHÔNG
- **Phụ thuộc:** A1
- **Trạng thái:** ✅ DONE (2025-12) — 16/16 test xanh · build 0 error

---

## 1. Mục tiêu

Provider `http-snapshot` — lấy 1 ảnh JPEG bằng 1 HTTP GET, dùng cho camera có CGI/ISAPI hoặc URL snapshot tùy biến. Đây là **fallback vạn năng** khi camera không chuẩn ONVIF.

Preset hỗ trợ v1:

| Hãng | URL |
|---|---|
| Hikvision (ISAPI) | `http://{host}/ISAPI/Streaming/channels/{channel}01/picture` |
| Dahua (CGI) | `http://{host}/cgi-bin/snapshot.cgi?channel={channel}` |
| Generic | `{snapshotUrlTemplate}` (người dùng nhập đầy đủ, trừ password) |

---

## 2. Scope

### Trong scope
- `[Provider("http-snapshot")] HttpSnapshotCameraProvider : ICameraProvider`.
- Template engine: thay `{host}`, `{port}`, `{channel}` — **không** thay password vào URL.
- Auth: Digest/Basic qua `HttpClientHandler.Credentials`.
- `AllowAutoRedirect=false`.
- Validate: content-type `image/jpeg` **hoặc** magic bytes `FF D8 FF`; size ≤ 2 MB.
- Timeout 5s.
- Map lỗi chuẩn.
- `TestAsync` = capture + map.

### Ngoài scope
- Reolink token flow (cần `cmd=Login` + token) → P1.
- MJPEG stream, RTSP frame extraction.
- HTTPS self-signed (sẽ fail — ghi rõ trong UI hint).

---

## 3. Files dự kiến

| Layer | File |
|---|---|
| CoreHub | `Services/Providers/Camera/HttpSnapshot/HttpSnapshotCameraProvider.cs` |
| CoreHub | `Services/Providers/Camera/HttpSnapshot/SnapshotUrlBuilder.cs` |
| CoreHub | `Services/Providers/Camera/HttpSnapshot/SnapshotPresets.cs` (Hikvision/Dahua) |
| Tests | `6_Tests/VanAn.Core.Tests/Services/HttpSnapshotCameraProviderTests.cs` |

---

## 4. TDD plan (viết test trước)

| # | Test | Assert |
|---|---|---|
| 1 | `Builder_GenericTemplate_SubstitutesHostAndChannel` | URL đúng, không còn `{...}` |
| 2 | `Builder_HikvisionPreset_ProducesIsapiPath` | `/ISAPI/Streaming/channels/101/picture` |
| 3 | `Builder_DahuaPreset_ProducesCgiPath` | `/cgi-bin/snapshot.cgi?channel=1` |
| 4 | `Builder_TemplateWithPassword_IsRejected` | throw/`CAM_SSRF_BLOCKED`? → `ArgumentException` khi tạo preset; test ở service |
| 5 | `Capture_HappyPath_ReturnsJpeg` | `Success`, magic bytes |
| 6 | `Capture_DigestChallenge_RetriesWithCredentials` | 2 request, lần 2 có `Authorization` |
| 7 | `Capture_401_ReturnsAuthFailed` | `CAM_AUTH_FAILED` |
| 8 | `Capture_403_ReturnsAuthFailed` | `CAM_AUTH_FAILED` |
| 9 | `Capture_Timeout_ReturnsTimeout_NoThrow` | `CAM_TIMEOUT` |
| 10 | `Capture_DnsFailure_ReturnsUnreachable` | `CAM_UNREACHABLE` |
| 11 | `Capture_HtmlErrorPage_ReturnsInvalidResponse` | `CAM_INVALID_RESPONSE` (content-type text/html) |
| 12 | `Capture_PngBytes_ReturnsInvalidResponse` | magic bytes sai |
| 13 | `Capture_3Mb_ReturnsTooLarge` | `CAM_TOO_LARGE` |
| 14 | `Capture_302Redirect_IsNotFollowed` | `CAM_INVALID_RESPONSE` hoặc `CAM_SSRF_BLOCKED`; không follow |
| 15 | `Capabilities_AreCorrect` | Snapshot=true, Onvif=false, Rtsp=false, MaxConcurrentStreams=2 |
| 16 | `Capture_Password_NotInUrl_NotInLog` | URL gửi đi không chứa password; log không chứa |

---

## 5. Implementation notes

### 5.1 Template

```csharp
// SnapshotUrlBuilder.Build(endpoint, template, channelId)
// endpoint = "http://192.168.1.64" (đã validate scheme/host)
// template = "/ISAPI/Streaming/channels/{channel}01/picture"
```

- Nếu `template` null/empty → dùng `endpoint` như URL đầy đủ (generic).
- Placeholder chỉ: `{host}`, `{port}`, `{channel}`.
- Nếu template chứa `{password}` hoặc `password=` → reject ở **service** (A4) với `CAM_SSRF_BLOCKED` + message hướng dẫn dùng username/password field.

### 5.2 Auth

```csharp
var handler = new HttpClientHandler
{
    Credentials = new NetworkCredential(user, pass),
    PreAuthenticate = false,
    AllowAutoRedirect = false
};
```

- Dahua/Hikvision dùng Digest → `HttpClient` tự challenge/response.
- Một số firmware cũ chỉ Basic → vẫn hoạt động với `Credentials`.

### 5.3 Validate ảnh

```csharp
static bool IsJpeg(byte[] b) => b.Length > 3 && b[0]==0xFF && b[1]==0xD8 && b[2]==0xFF;
```

- Không tin `Content-Type` một mình (nhiều camera trả `application/octet-stream`).
- Đọc tối đa `MaxImageBytes + 1` để phát hiện vượt ngưỡng mà không tải hết.

### 5.4 Vì sao không đưa password vào URL

- URL bị log bởi reverse proxy, HttpClient, camera, trình duyệt.
- Hikvision/Dahua hỗ trợ Digest header → không cần.
- Reolink cần password trong query → **không hỗ trợ v1**; ghi rõ trong UI hint + backlog P1.

---

## 6. Acceptance

- [ ] 16 test xanh.
- [ ] Coverage `HttpSnapshot*` ≥ 85%.
- [ ] URL gửi đi không chứa password (test 16).
- [ ] Redirect không được follow.
- [ ] Build 0 error · guard-check PASS.

---

## 7. RV (A6)

| Check | Kỳ vọng |
|---|---|
| `GET /api/parking/providers` có `http-snapshot` | 200 |
| Test kết nối mock `/snapshot` | PASS + preview |
| Mock `/auth` (401) | `CAM_AUTH_FAILED` |
| Mock `/big` (3 MB) | `CAM_TOO_LARGE` |
| Mock `/slow` (10s) | `CAM_TIMEOUT` |
| Mock `/html` | `CAM_INVALID_RESPONSE` |
| Mock `/redirect` | không follow; trả lỗi |

---

## 8. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Camera chỉ hỗ trợ HTTPS self-signed | UI hint: dùng HTTP trong LAN hoặc cài cert |
| Firmware yêu cầu session token (Dahua một số bản) | P1: thêm preset session-based |
| Reolink cần password trong URL | Không hỗ trợ v1; ghi rõ |
| Camera trả `application/octet-stream` | Validate bằng magic bytes |
| Ảnh quá lớn làm tốn RAM | Đọc streaming, dừng khi vượt ngưỡng |
