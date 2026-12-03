# Task Card — A4: `ParkingCamera` entity + API + capture service

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §6, §7.2–7.3, §9, §10, §11, §12
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §4
- **Wave:** A4 / 6 · **Mode:** IMPLEMENT (TDD) · **Gate 5:** **CÓ** (bắt buộc duyệt)
- **Phụ thuộc:** A1 (contract)
- **Chặn:** A5, A6
- **Trạng thái:** ✅ DONE — Gate 5 đã duyệt (2026-12-03, user). **44/44 test xanh · full suite 3441/0 fail · build 0 error.** Endpoint validator nâng async + DNS + userinfo; `ParkingCameraController` (providers/cameras CRUD/test/capture); capture-on-issue qua `IssueRequest.CameraId` + `Parking:CameraCaptureEnabled` (default OFF); `Parking:CameraEnabled` gate toàn bộ endpoint.

---

## 1. Gate 5 — Domain change xin duyệt

| # | Thay đổi | Lý do | Rủi ro |
|---|---|---|---|
| G5-1 | Thêm `enum CameraTransport { EdgeAgent, VendorCloud, GatewayDirect }` | Provider cần biết topology | Thấp — enum mới |
| G5-2 | Thêm `ParkingCamera : BaseEntity, IMustHaveTenant` + `ParkingCameraId` VO | Cấu hình camera theo tenant | Thấp — bảng mới |
| G5-3 | `VehicleSession` **cho phép** `platePhotoKey` rỗng | Nếu không, camera lỗi sẽ chặn cấp vé (vi phạm INV-CAM-05) | Trung bình — đổi business rule #126; đã có tiền lệ #130 (ảnh khách optional) |

**Không đổi:** `AccountingEntry`, state machine `VehicleSession`, `GuardScanLog`.

**Migration:** chỉ CREATE TABLE + index; **0 DROP**.

---

## 2. Scope

### Trong scope
- Domain: `CameraTransport`, `ParkingCamera`, `ParkingCameraId`, sửa `VehicleSession` ctor.
- EF: `ParkingCameraConfiguration` + `DbSet` + `IVanAnDbContext` + migration `AddParkingCameras`.
- Repository: `IParkingCameraRepository` + impl.
- `ICameraCredentialProtector` (DataProtection).
- `ICameraEndpointValidator` (SSRF guard).
- `ICameraCaptureService` + impl (orchestrate).
- `ParkingCameraController` (Gateway).
- Mở rộng `IssueRequest` + `GuardService.IssueAsync` (capture-on-issue, fallback).
- Feature flags.

### Ngoài scope
- UI (A5).
- Edge agent (B1).
- Vendor cloud (C).
- Exit snapshot / ANPR.

---

## 3. Files dự kiến

| Layer | File |
|---|---|
| Domain | `1_Shared/Domain.cs` — enum + entity + VO + sửa `VehicleSession` ctor |
| Infra | `3_CoreHub/Infrastructure/Configurations/ParkingCameraConfiguration.cs` |
| Infra | `3_CoreHub/Infrastructure/VanAnDbContext.cs` — `DbSet<ParkingCamera>` |
| Infra | `3_CoreHub/Infrastructure/IVanAnDbContext.cs` |
| Infra | `3_CoreHub/Infrastructure/Migrations/*_AddParkingCameras.cs` |
| Repo | `3_CoreHub/Repositories/IParkingCameraRepository.cs` + impl |
| Service | `3_CoreHub/Services/ICameraCredentialProtector.cs` + impl |
| Service | `3_CoreHub/Services/ICameraEndpointValidator.cs` + impl |
| Service | `3_CoreHub/Services/ICameraCaptureService.cs` + impl |
| Service | `3_CoreHub/Services/IGuardService.cs` — `IssueRequest` + `IssueResult` (additive) |
| Service | `3_CoreHub/Services/GuardService.cs` — capture-on-issue |
| API | `2_Gateway/Controllers/ParkingCameraController.cs` |
| API | `2_Gateway/Controllers/GuardController.cs` — bỏ reject khi thiếu ảnh |
| DI | `3_CoreHub/Program.cs`, `2_Gateway/Program.cs` |
| Config | `2_Gateway/appsettings*.json` — `Parking:*` |

---

## 4. Domain model (chốt)

```csharp
public enum CameraTransport { EdgeAgent = 0, VendorCloud = 1, GatewayDirect = 2 }

public class ParkingCamera : BaseEntity, IMustHaveTenant
{
    public ParkingCameraId ParkingCameraId { get; protected set; } = null!;
    public string GateCode { get; protected set; } = "";
    public string DisplayName { get; protected set; } = "";
    public string ProviderId { get; protected set; } = "";
    public CameraTransport Transport { get; protected set; }
    public string Endpoint { get; protected set; } = "";
    public string? SnapshotUrlTemplate { get; protected set; }
    public int? ChannelId { get; protected set; }
    public string? UsernameCipher { get; protected set; }
    public string? PasswordCipher { get; protected set; }
    public bool IsEnabled { get; protected set; }
    public DateTime? LastHealthAt { get; protected set; }
    public bool? LastHealthOk { get; protected set; }
    public string? LastErrorCode { get; protected set; }
    public string? CapabilitiesJson { get; protected set; }

    // ctor: validate GateCode/ProviderId/Endpoint non-empty; Id = ParkingCameraId.Value
    public void UpdateConnection(string displayName, string endpoint, string? snapshotUrlTemplate,
        int? channelId, string? usernameCipher, string? passwordCipher);
    public void Disable();
    public void Enable();
    public void MarkHealth(bool ok, string? errorCode, DateTime at);
}
public record ParkingCameraId(Guid Value);
```

**Ràng buộc:**
- Không có setter public cho `ProviderId`.
- Không có method trả credential plaintext.
- `MarkHealth` không throw.

---

## 5. API

| Method | Route | Policy | Ghi chú |
|---|---|---|---|
| GET | `/api/parking/providers` | `RequireOwnerRole` | registry list |
| GET | `/api/parking/cameras` | `RequireOwnerRole` | tenant-scoped |
| POST | `/api/parking/cameras` | `RequireOwnerRole` | create |
| GET | `/api/parking/cameras/{id}` | `RequireOwnerRole` | credential masked |
| PUT | `/api/parking/cameras/{id}` | `RequireOwnerRole` | không đổi `ProviderId` |
| POST | `/api/parking/cameras/{id}/disable` | `RequireOwnerRole` | |
| DELETE | `/api/parking/cameras/{id}` | `RequireOwnerRole` | hard delete + audit; không đụng session/ảnh |
| POST | `/api/parking/cameras/{id}/test` | `RequireOwnerRole` | preview TTL 5' |
| POST | `/api/parking/cameras/{id}/capture` | `Roles="Guard"` | upload R2 |
| POST | `/api/guard/issue` | `Roles="Guard"` | thêm `cameraId?` |

**DTO không bao giờ chứa `Password`**; chỉ `HasPassword: bool`.

---

## 6. SSRF guard — `CameraEndpointValidator`

```
ValidateAsync(endpoint):
  1. Uri.TryCreate absolute + scheme ∈ {http, https}
  2. UserInfo rỗng (chặn user:pass@host)
  3. Host không rỗng
  4. Nếu là IP literal → check IP
     Nếu là hostname → Dns.GetHostAddressesAsync → check TẤT CẢ IP
  5. Cho phép: CIDR trong Parking:AllowedPrivateCidrs (default 10/8, 172.16/12, 192.168/16)
  6. Chặn cứng: 127/8, 169.254/16, 0/8, multicast, IPv6 ::1 / fe80::/10
  7. Trả { IsValid, ErrorCode = CAM_SSRF_BLOCKED, Reason }
```

- Chạy **trước** mọi lời gọi mạng, gồm cả `snapshotUri` do ONVIF trả về (A2 gọi lại validator).
- `HttpClientHandler.AllowAutoRedirect = false` ở cả 2 provider.

---

## 7. TDD plan (viết test trước)

### 7.1 Domain (8)

| # | Test | Invariant |
|---|---|---|
| 1 | `ParkingCamera_Ctor_SetsIdEqualsBusinessKey` | INV-CAM-01 |
| 2 | `ParkingCamera_Ctor_RequiresGateCode` | — |
| 3 | `ParkingCamera_Ctor_RequiresProviderId` | — |
| 4 | `ParkingCamera_Ctor_RequiresEndpoint` | — |
| 5 | `ParkingCamera_ProviderId_HasNoPublicSetter` | INV-CAM-07 (reflection) |
| 6 | `ParkingCamera_Disable_KeepsRecord` | INV-CAM-11 |
| 7 | `ParkingCamera_MarkHealth_UpdatesFields` | FR-CAM-17 |
| 8 | `VehicleSession_AllowsEmptyPlatePhotoKey` | G5-3 |

### 7.2 Credential protector (4)

| # | Test |
|---|---|
| 9 | `Protector_RoundTrip_ReturnsOriginal` |
| 10 | `Protector_NullInput_ReturnsNull` |
| 11 | `Protector_TamperedCipher_ThrowsHandledException` |
| 12 | `Protector_DifferentPurpose_CannotUnprotect` |

### 7.3 Endpoint validator (10)

| # | Test | Kỳ vọng |
|---|---|---|
| 13 | `Allow_Private10` | valid |
| 14 | `Allow_Private192168` | valid |
| 15 | `Allow_Private17216` | valid |
| 16 | `Block_PublicIp` | `CAM_SSRF_BLOCKED` |
| 17 | `Block_Metadata169254` | block |
| 18 | `Block_Loopback127` | block |
| 19 | `Block_UserInfoInUrl` | block |
| 20 | `Block_NonHttpScheme` | block |
| 21 | `Block_HostnameResolvingPublic` | block |
| 22 | `Allow_HostnameResolvingPrivate` | valid |

### 7.4 Capture service (10)

| # | Test | Invariant |
|---|---|---|
| 23 | `Capture_DisabledCamera_ReturnsDisabled` | FR-CAM-05 |
| 24 | `Capture_UnknownCamera_ReturnsNotFound` | INV-CAM-02 |
| 25 | `Capture_CrossTenant_ReturnsNotFound` | INV-CAM-02 |
| 26 | `Capture_ProviderFail_ReturnsFail_NoThrow` | INV-CAM-04 |
| 27 | `Capture_Success_UploadsR2_AndReturnsKey` | FR-CAM-11 |
| 28 | `Capture_InvalidJpeg_ReturnsInvalidResponse` | FR-CAM-14 |
| 29 | `Capture_TooLarge_ReturnsTooLarge` | FR-CAM-14 |
| 30 | `Capture_UpdatesHealthFields` | FR-CAM-17 |
| 31 | `Capture_ProviderThrows_IsCaughtAndMapped` | INV-CAM-04 |
| 32 | `Capture_PasswordNeverInLog` (capture logger) | INV-CAM-03 |

### 7.5 Controller (6)

| # | Test |
|---|---|
| 33 | `Providers_WithoutToken_Returns401` |
| 34 | `Create_WithGuardRole_Returns403` |
| 35 | `Create_Response_DoesNotContainPassword` |
| 36 | `Update_ChangingProviderId_Returns400` |
| 37 | `Disable_DoesNotDelete` |
| 38 | `Capture_WithGuardRole_Returns200` |

### 7.5b Delete (1)

| # | Test |
|---|---|
| 44 | `Delete_RemovesCamera_DoesNotTouchVehicleSessions_AndAudits` |

### 7.5c Circuit breaker (1)

| # | Test | Invariant |
|---|---|---|
| 45 | `Capture_CircuitOpen_ReturnsDisabled_WithoutCallingProvider` | FR-CAM-15 — dùng `ICircuitBreakerService` sẵn có |

### 7.6 Issue integration (5)

| # | Test | Invariant |
|---|---|---|
| 39 | `Issue_NoCamera_StillSucceeds` | INV-CAM-05 |
| 40 | `Issue_WithCamera_SetsPlatePhotoKey` | FR-CAM-12 |
| 41 | `Issue_CameraFail_StillSucceeds_EvidenceMissingTrue` | INV-CAM-05 |
| 42 | `Issue_FlagOff_IgnoresCameraId` | FR-CAM-24 |
| 43 | `Issue_Response_ContainsCaptureErrorCode` | FR-CAM-13 |

---

## 8. Implementation steps

1. **Gate 5 approval** (G5-1..G5-3) — không code Domain trước khi duyệt.
2. Viết test 1–12 → đỏ.
3. Domain + EF config + migration → 1–12 xanh; verify migration `0 DROP`.
4. Validator + tests 13–22.
5. Protector + DI + tests.
6. Repository + capture service + tests 23–32.
7. Controller + tests 33–38.
8. Issue integration + tests 39–43.
9. `guard-check.ps1` + `dotnet build VanAn.sln` + `dotnet test`.

---

## 9. Acceptance

- [ ] Gate 5 đã duyệt, ghi ngày + người duyệt vào card.
- [ ] Migration: 1 CREATE TABLE + 1 unique index `(TenantId, GateCode)`, **0 DROP**.
- [ ] Không response/log nào chứa password.
- [ ] `ProviderId` không đổi được.
- [ ] Issue không fail khi camera lỗi (test 41).
- [ ] Cross-tenant trả 404 (test 25).
- [ ] 45 test xanh · build 0 error · guard-check PASS.

---

## 10. RV (A6)

| Check | Kỳ vọng |
|---|---|
| Tạo camera mock → Test | PASS + preview |
| Tạo camera `169.254.169.254` | 400 `CAM_SSRF_BLOCKED` |
| Tenant B gọi camera tenant A | 404 |
| Capture với Guard token | 200 + key |
| Capture với Owner token | 403 |
| Issue không camera | 200, `PlatePhotoKey=""` |
| Issue camera offline | 200, `evidenceMissing=true` |
| Response JSON | không có `password` |

---

## 11. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Gate 5 bị từ chối | Dừng A4; A1/A2/A3 vẫn chạy được với enum tạm? → không; phải chốt trước |
| SSRF qua DNS rebinding | Resolve + check IP ngay trước request; không cache DNS lâu |
| Key ring mất khi redeploy | O1 trong master plan |
| Capture chậm làm request treo | Timeout 5s + `CancellationToken` từ request |
| Ảnh 0 byte vẫn được coi là success | Validate length > 0 + magic bytes |
| Đổi `IssueRequest` vỡ caller | Thêm optional param cuối record; build toàn solution |
