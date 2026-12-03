# Task Card — A1: Camera provider contract + registry + factory + DI

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §5, §7.1, §11
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §4
- **Wave:** A1 / 6 · **Mode:** IMPLEMENT (TDD) · **Gate 5:** **CÓ** — chỉ `enum CameraTransport` (duyệt cùng A4)
- **Phụ thuộc:** A0 + Gate 5 enum approved (A4 bước 0)
- **Chặn:** A2, A3, A4, A5
- **Trạng thái:** ✅ DONE (2025-12) — 13/13 test xanh · full Core.Tests 3386 pass / 0 fail · build 0 error
- **Ghi chú Gate 5:** `enum CameraTransport` đã thêm vào `1_Shared/Domain.cs` theo spec SRS §9.2 (duyệt cùng A4 per card); `ParkingCamera` entity vẫn chờ ở A4

---

## 1. Mục tiêu

Dựng hợp đồng provider camera **stateless** + registry auto-discovery + factory resolve qua DI — copy đúng khuôn e-invoice nhưng tách `Provider` khỏi `Transport`.

**Không** implement provider cụ thể ở card này (A2/A3 làm). Card này dùng `FakeCameraProvider` trong test.

---

## 2. Scope

### Trong scope
- `CameraTransport` enum — **Domain** (`1_Shared/Domain.cs`), xin duyệt Gate 5 cùng A4 (G5-1). A1 không tự khai báo enum ở CoreHub để tránh 2 nguồn sự thật.
- `ICameraProvider`, `CameraCapabilities`, `CameraTarget`, `CameraCaptureResult`, `CameraTestResult`.
- `ICameraProviderRegistry` + `CameraProviderRegistry` (auto-discovery).
- `ICameraProviderFactory` + `CameraProviderFactory` + `CameraProviderInfo`.
- DI: provider singleton, registry singleton, factory singleton; đăng ký ở `3_CoreHub/Program.cs` + `2_Gateway/Program.cs`.
- Error code constants `CameraErrorCodes`.

### Ngoài scope
- Không gọi mạng thật.
- Không lưu DB.
- Không UI.

---

## 3. Files dự kiến

| Layer | File |
|---|---|
| Domain | `1_Shared/Domain.cs` — `enum CameraTransport` (Gate 5, dùng chung A4) |
| CoreHub | `Services/Providers/Camera/ICameraProvider.cs` (contract + records + error codes) |
| CoreHub | `Services/Providers/Camera/ICameraProviderRegistry.cs` |
| CoreHub | `Services/Providers/Camera/CameraProviderRegistry.cs` |
| CoreHub | `Services/Providers/Camera/ICameraProviderFactory.cs` |
| CoreHub | `Services/Providers/Camera/CameraProviderFactory.cs` |
| CoreHub | `Program.cs` — DI |
| Gateway | `Program.cs` — resolve factory (nếu controller ở Gateway) |
| Tests | `6_Tests/VanAn.Core.Tests/Services/CameraProviderRegistryTests.cs` |
| Tests | `6_Tests/VanAn.Core.Tests/Services/CameraProviderFactoryTests.cs` |
| Tests | `6_Tests/VanAn.Core.Tests/Services/Fakes/FakeCameraProvider.cs` |

---

## 4. Contract (chốt trước khi code)

```csharp
namespace VanAn.CoreHub.Services.Providers.Camera;

public record CameraCapabilities(
    bool SupportsSnapshot,
    bool SupportsRtsp,
    bool SupportsOnvif,
    bool SupportsPtz,
    bool SupportsEventPush,
    bool RequiresCloudAccount,
    int  MaxConcurrentStreams,
    int  SnapshotLatencyMs,
    CameraTransport Transport);

public record CameraTarget(
    Guid TenantId,
    Guid CameraId,
    string Endpoint,
    string? SnapshotUrlTemplate,
    int? ChannelId,
    string? Username,
    string? Password);

public record CameraCaptureResult(
    bool Success,
    byte[]? JpegBytes,
    string? ErrorCode,
    string? ErrorMessage,
    int LatencyMs,
    string ProviderId)
{
    public static CameraCaptureResult Ok(byte[] jpeg, int latencyMs, string providerId);
    public static CameraCaptureResult Fail(string code, string message, int latencyMs, string providerId);
}

public record CameraTestResult(
    bool Reachable,
    bool SnapshotOk,
    int LatencyMs,
    string? ErrorCode,
    string? ErrorMessage);

public interface ICameraProvider
{
    string ProviderId { get; }
    string ProviderName { get; }
    CameraCapabilities Capabilities { get; }
    Task<CameraCaptureResult> CaptureAsync(CameraTarget target, CancellationToken ct = default);
    Task<CameraTestResult> TestAsync(CameraTarget target, CancellationToken ct = default);
}

public static class CameraErrorCodes
{
    public const string Disabled = "CAM_DISABLED";
    public const string NotFound = "CAM_NOT_FOUND";
    public const string Timeout = "CAM_TIMEOUT";
    public const string AuthFailed = "CAM_AUTH_FAILED";
    public const string Unreachable = "CAM_UNREACHABLE";
    public const string InvalidResponse = "CAM_INVALID_RESPONSE";
    public const string TooLarge = "CAM_TOO_LARGE";
    public const string SsrfBlocked = "CAM_SSRF_BLOCKED";
    public const string Unsupported = "CAM_UNSUPPORTED";
    // Sprint B (edge agent) — khai báo sớm để contract không phải sửa lần 2
    public const string AgentOffline = "CAM_AGENT_OFFLINE";
    public const string AgentTimeout = "CAM_AGENT_TIMEOUT";
}
```

**Ghi chú thiết kế:**
- `CameraTarget.Password` là plaintext **trong bộ nhớ** sau khi giải mã — không được log, không đưa vào `ToString()` (dùng record nhưng override `ToString` để redact? → thêm `sealed record` + `PrintMembers` redaction).
- `CameraCaptureResult` chứa bytes → không log bytes.

---

## 5. TDD plan (viết test trước)

| # | Test | Invariant |
|---|---|---|
| 1 | `Registry_Register_WrongType_ThrowsArgumentException` | — |
| 2 | `Registry_Register_DuplicateId_LastWins` | — |
| 3 | `Registry_AutoRegisterFromAssembly_DiscoversFakeProvider` | FR-CAM-01 |
| 4 | `Registry_GetUnknown_ThrowsWithProviderIdInMessage` | FR-CAM-03 |
| 5 | `Factory_UnknownProvider_ThrowsArgumentException` | FR-CAM-03 |
| 6 | `Factory_KnownProvider_ReturnsSameSingletonInstance` | INV-CAM-06 |
| 7 | `Factory_GetProviders_ReturnsIdNameCapabilities` | FR-CAM-02 |
| 8 | `Provider_ConcurrentCaptures_DoNotShareState` (50 task song song) | INV-CAM-06 |
| 9 | `CaptureResult_Fail_DoesNotThrow` | INV-CAM-04 |
| 10 | `CameraTarget_ToString_RedactsPassword` | INV-CAM-03 |
| 11 | `CameraCapabilities_Transport_IsDomainEnum` | — |
| 12 | `DI_ResolvesFactory_AndBothFakeProviders` | FR-CAM-01 |

**Baseline:** 1–11 đỏ (type chưa có). 12 đỏ sau khi có DI.

---

## 6. Implementation steps

1. Gate 5: xin duyệt `CameraTransport` (đi cùng A4).
2. Viết tests 1–11 → đỏ.
3. Tạo contract + registry + factory → 1–11 xanh.
4. Đăng ký DI ở CoreHub (`AddSingleton<ICameraProviderRegistry>` + `AddSingleton<ICameraProviderFactory>`); đăng ký `FakeCameraProvider` chỉ trong test assembly.
5. Test 12 với `ServiceCollection` thật.
6. `guard-check.ps1` + build.

---

## 7. Acceptance

- [ ] Không provider nào giữ field mutable per-camera.
- [ ] `Factory` trả **cùng instance** cho cùng providerId (singleton) — test 6.
- [ ] `CameraTarget.ToString()` không chứa password — test 10.
- [ ] Registry không phụ thuộc `System.Reflection` ngoài `AutoRegisterFromAssembly`.
- [ ] Không thêm NuGet.
- [ ] Build 0 error · guard-check PASS.

---

## 8. RV (gộp A6)

| Check | Kỳ vọng |
|---|---|
| `GET /api/parking/providers` | 200, JSON array ≥ 2 (sau A2/A3) |
| Mỗi item có `providerId/name/capabilities/transport` | đúng schema |
| Provider ID trùng lặp | không có |

---

## 9. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Provider singleton nhưng giữ state → race | Test 8 + review field |
| `CameraTarget` record log ra password | Override `ToString` + test 10 |
| DI đăng ký scoped → factory giữ DbContext | Singleton cho provider/registry/factory; service scoped |
| Enum Domain bị chặn Gate 5 | Làm A4 bước 0 trước A1 |
