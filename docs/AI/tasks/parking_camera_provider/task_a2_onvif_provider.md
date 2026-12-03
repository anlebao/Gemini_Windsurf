# Task Card — A2: ONVIF camera provider

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §7.4 (FR-CAM-18), §12 (T3)
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §4
- **Wave:** A2 / 6 · **Mode:** IMPLEMENT (TDD) · **Gate 5:** KHÔNG
- **Phụ thuộc:** A1
- **Trạng thái:** ✅ DONE (2025-12) — 16/16 test xanh · build 0 error
- **Deviations:** fixture XML inline trong `OnvifFixtureXml.cs` (không file IO); `ICameraEndpointValidator`/`CameraEndpointValidator` implement sớm ở A2 (card dự kiến A4 — cần cho SSRF test 16)

---

## 1. Mục tiêu

Provider `onvif` — phủ Tapo, Imou, Ezviz, Hikvision, Dahua, Reolink, UNV… theo chuẩn ONVIF Profile S:

```
POST {endpoint}/onvif/device_service   GetCapabilities
  → Media XAddr
POST {mediaXAddr}                      GetProfiles
  → profileToken
POST {mediaXAddr}                      GetSnapshotUri(profileToken)
  → snapshotUri
GET  {snapshotUri}                     → JPEG bytes
```

Không cần SDK hãng, không cần NuGet mới (SOAP = `HttpClient` + `XDocument`).

---

## 2. Scope

### Trong scope
- `[Provider("onvif")] OnvifCameraProvider : ICameraProvider`.
- SOAP 1.2 envelope builder + parser (`XDocument`).
- Auth 2 lớp: HTTP Digest/Basic (handler) → nếu SOAP Fault `NotAuthorized` thì thêm **WS-Security UsernameToken**.
- Cache `MediaXAddr` + `profileToken` theo `cameraId` trong `IMemoryCache` (TTL 10 phút) — cache là service ngoài, provider vẫn stateless.
- Timeout 5s (linked CTS).
- Map lỗi → `CameraErrorCodes`.
- Validate JPEG (magic bytes + size) — dùng chung helper `JpegValidator`.
- `TestAsync` = `CaptureAsync` + map reachable/snapshotOk.

### Ngoài scope
- PTZ, events/subscribe, RTSP stream, recording.
- WS-Discovery (không cần — shop nhập IP tay).
- ONVIF Profile T/M.

---

## 3. Files dự kiến

| Layer | File |
|---|---|
| CoreHub | `Services/Providers/Camera/Onvif/OnvifCameraProvider.cs` |
| CoreHub | `Services/Providers/Camera/Onvif/OnvifSoapClient.cs` (build/parse SOAP) |
| CoreHub | `Services/Providers/Camera/Onvif/OnvifModels.cs` (`MediaCapabilities`, `Profile`, `SnapshotUri`) |
| CoreHub | `Services/Providers/Camera/JpegValidator.cs` (dùng chung A3) |
| Tests | `6_Tests/VanAn.Core.Tests/Services/OnvifCameraProviderTests.cs` |
| Fixtures | `6_Tests/VanAn.Core.Tests/Fixtures/Onvif/*.xml` (6 file) |

**Fixtures:**
- `GetCapabilities_ok.xml` (Media XAddr = `http://192.168.1.64/onvif/media_service`)
- `GetProfiles_ok.xml` (1 profile token `Profile_1`)
- `GetSnapshotUri_ok.xml` (`http://192.168.1.64/onvif-http/snapshot?auth=...`)
- `GetSnapshotUri_fault_notauthorized.xml`
- `GetProfiles_empty.xml`
- `GetCapabilities_no_media.xml`

---

## 4. TDD plan (viết test trước)

| # | Test | Assert |
|---|---|---|
| 1 | `Onvif_BuildGetCapabilities_ContainsCorrectAction` | SOAPAction/body đúng namespace `http://www.onvif.org/ver10/device/wsdl` |
| 2 | `Onvif_ParseCapabilities_ExtractsMediaXAddr` | `MediaXAddr == fixture` |
| 3 | `Onvif_ParseProfiles_ExtractsFirstToken` | `ProfileToken == "Profile_1"` |
| 4 | `Onvif_ParseSnapshotUri_ExtractsUri` | URI đúng |
| 5 | `Onvif_Capture_HappyPath_ReturnsJpeg` | `Success`, bytes bắt đầu `FF D8 FF`, latency ≥ 0 |
| 6 | `Onvif_HttpAuthFails_RetriesWithWsSecurity_Succeeds` | lần 2 gửi `UsernameToken`, **không** gửi HTTP credentials |
| 7 | `Onvif_Capture_401BothWays_ReturnsAuthFailed` | `ErrorCode == CAM_AUTH_FAILED` |
| 8 | `Onvif_Capture_HttpTimeout_ReturnsTimeout_NoThrow` | `CAM_TIMEOUT`, không exception |
| 9 | `Onvif_Capture_ConnectionRefused_ReturnsUnreachable` | `CAM_UNREACHABLE` |
| 10 | `Onvif_Capture_NonJpeg_ReturnsInvalidResponse` | `CAM_INVALID_RESPONSE` |
| 11 | `Onvif_Capture_TooLarge_ReturnsTooLarge` | `CAM_TOO_LARGE` (mock 3 MB) |
| 12 | `Onvif_Capture_EmptyProfiles_ReturnsUnsupported` | `CAM_UNSUPPORTED` |
| 13 | `Onvif_Capabilities_AreCorrect` | Snapshot=true, Onvif=true, Rtsp=true, MaxConcurrentStreams=1, Transport từ target |
| 14 | `Onvif_SecondCapture_UsesCachedProfile` | chỉ 1 lần GetCapabilities/GetProfiles cho 2 capture |
| 15 | `Onvif_Password_NeverAppearsInExceptionMessage` | assert chuỗi password không có trong `ErrorMessage`/log |
| 16 | `Onvif_SnapshotUriPublicIp_ReturnsSsrfBlocked` | `CAM_SSRF_BLOCKED` — validate lại URI do camera trả |

**Kỹ thuật test:** `FakeHttpMessageHandler` trả fixture theo URL + header; `IMemoryCache` thật (`new MemoryCache(...)`); `NullLogger`.

---

## 5. Implementation notes

### 5.1 SOAP tối thiểu

```xml
<s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
            xmlns:tds="http://www.onvif.org/ver10/device/wsdl"
            xmlns:trt="http://www.onvif.org/ver10/media/wsdl">
  <s:Body>
    <tds:GetCapabilities><tds:Category>Media</tds:Category></tds:GetCapabilities>
  </s:Body>
</s:Envelope>
```

- Header `Content-Type: application/soap+xml; charset=utf-8`.
- Một số camera cũ cần SOAP 1.1 (`text/xml`) → fallback 1 lần nếu 400/415.

### 5.2 Auth

1. `HttpClientHandler.Credentials = new NetworkCredential(user, pass)`; `PreAuthenticate = false` (Digest cần challenge).
2. Nếu response SOAP Fault chứa `NotAuthorized`/`Sender` → thêm header WS-Security:

```xml
<s:Header>
  <wsse:Security xmlns:wsse="...wss-wssecurity-secext-1.0.xsd">
    <wsse:UsernameToken>
      <wsse:Username>...</wsse:Username>
      <wsse:Password Type="...PasswordDigest">Base64(Nonce + Created + Password)</wsse:Password>
      <wsse:Nonce>Base64(nonce)</wsse:Nonce>
      <wsu:Created>2026-12-03T10:00:00Z</wsu:Created>
    </wsse:UsernameToken>
  </wsse:Security>
</s:Header>
```

3. PasswordDigest = `Base64(SHA1(nonceBytes + createdUtf8 + passwordUtf8))`.

### 5.3 Snapshot URI & SSRF

- `GetSnapshotUri` có thể trả host **khác** endpoint (camera trả IP LAN của nó). Trước khi GET, phải chạy lại `ICameraEndpointValidator` (A4) trên URI đó — nếu không sẽ hở SSRF.
- `HttpClientHandler.AllowAutoRedirect = false`.

### 5.4 Cache

- Key: `onvif:profile:{cameraId}` → `(mediaXAddr, profileToken)`.
- TTL 10 phút; nếu SOAP Fault `InvalidArgVal` → xóa cache + retry 1 lần.

---

## 6. Acceptance

- [ ] 16 test xanh, không test nào cần camera thật.
- [ ] Coverage `Onvif*` ≥ 85%.
- [ ] Không password trong log/exception (test 15).
- [ ] Snapshot URI do camera trả về được validate lại (test 16).
- [ ] `dotnet build` 0 error · guard-check PASS.

---

## 7. RV (A6)

| Check | Kỳ vọng |
|---|---|
| `GET /api/parking/providers` có `onvif` | 200 |
| Test kết nối tới mock ONVIF (VPC) | PASS, latency > 0, preview JPEG |
| Test kết nối tới `http://169.254.169.254` | `CAM_SSRF_BLOCKED` |
| Mock trả 401 | `CAM_AUTH_FAILED` |
| Mock delay 10s | `CAM_TIMEOUT` |
| Mock trả PNG | `CAM_INVALID_RESPONSE` |

---

## 8. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Camera không chuẩn ONVIF dù ghi "ONVIF" | Test thật ở L5; danh mục verified |
| Snapshot URI trỏ IP public → SSRF | Validate lại URI (test 16) |
| WS-Security digest sai do clock lệch | Dùng UTC now; cho phép lệch 5 phút |
| Camera giới hạn 1 kết nối | MaxConcurrentStreams=1; không prefetch |
| SOAP 1.1 vs 1.2 | Fallback 1 lần |
| Cache profile cũ sau đổi mật khẩu | Invalidate khi update camera (A4 gọi `IMemoryCache.Remove`) |
