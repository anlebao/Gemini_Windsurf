# Task Card — T2: BrowserDirect capture (ưu tiên)

- **SRS:** §4.5, §5.2 · **Phụ thuộc:** F4 · **Mode:** IMPLEMENT (TDD)
- **Gate 5:** không · **Trạng thái:** 📝 PLANNED — ưu tiên sau F4

---

## 1. Scope

- `ICaptureSource` (foundation) + `BrowserSnapshotSource`.
- URL builder: `{host}`, `{port}`, `{channel}` + query-token (`?user=&password=`) hoặc anonymous.
- **Không** dùng header auth (tránh preflight); **không** ONVIF/Digest.
- Probe phân loại lỗi:
  - `Image()` load OK + `fetch` fail → `CORS_MISSING`
  - `Image()` fail + host LAN → `CERT_UNTRUSTED` / `LNA_DENIED` / `UNREACHABLE`
  - 200 nhưng không phải JPEG → `INVALID_RESPONSE`
- Credential vault: WebCrypto AES-GCM, key PBKDF2(PIN + device secret); **không gửi Gateway**.
- Verified list JSON: model, firmware, https, auth mode, android/ios.
- iOS: feature detect → ẩn T2.
- Fallback: T1 / không ảnh.

Ngoài scope: ONVIF, RTSP, Digest, live view.

---

## 2. Files

| Layer | File |
|---|---|
| App | `Services/Capture/ICaptureSource.cs` |
| App | `Services/Capture/BrowserSnapshotSource.cs` |
| App | `Services/Capture/SnapshotUrlBuilder.cs` |
| App | `Services/Capture/CameraProbe.cs` |
| App | `Services/Capture/CredentialVault.cs` |
| App | `wwwroot/js/guard-camera-net.js` (fetch/img probe) |
| App | `Components/Pages/CameraSetup.razor` |
| App | `wwwroot/data/verified-cameras.json` |
| Tests | `SnapshotUrlBuilderTests.cs`, `CameraProbeTests.cs`, `CredentialVaultTests.cs`, `BrowserSnapshotSourceTests.cs` |

---

## 3. TDD plan

### URL builder (6)
- `Build_GenericTemplate_Substitutes`
- `Build_HikvisionPreset`
- `Build_DahuaPreset`
- `Build_QueryToken_AppendsUserPass`
- `Build_TemplateWithPasswordPlaceholder_Rejected`
- `Build_MissingChannel_Throws`

### Probe (7)
- `Probe_ImageOkFetchFail_ReturnsCorsMissing`
- `Probe_ImageFail_FetchFail_ReturnsUnreachable`
- `Probe_HttpsSelfSigned_ReturnsCertUntrusted`
- `Probe_HttpOnHttpsPage_ReturnsMixedContentBlocked` (iOS)
- `Probe_NonJpeg_ReturnsInvalidResponse`
- `Probe_Timeout_ReturnsTimeout`
- `Probe_Ok_ReturnsOkWithLatency`

### Vault (4)
- `Vault_RoundTrip`
- `Vault_WrongPin_Fails`
- `Vault_TamperedCipher_Fails`
- `Vault_DoesNotPersistPlaintext`

### Source (4)
- `Capture_Ok_ReturnsJpeg`
- `Capture_ProbeFail_ReturnsErrorCode`
- `Capture_DoesNotSendCredentialToGateway`
- `Capture_Fallback_WhenDisabled`

---

## 4. Acceptance

- [ ] 21 test xanh + Playwright mock CORS camera.
- [ ] Credential không rời thiết bị (assert network).
- [ ] iOS ẩn T2.
- [ ] Verified list hiển thị; test connection trả đúng mã lỗi.
- [ ] Build + guard-check PASS.

---

## 5. RV

`task_rv_sweep.md` L4 (mock CORS camera, fail modes).
