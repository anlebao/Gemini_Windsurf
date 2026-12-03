# Task Card — A5: Admin UI quản lý camera

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §6.1, §7.5 (FR-CAM-21..23)
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §4
- **Wave:** A5 / 6 · **Mode:** IMPLEMENT (TDD + bUnit) · **Gate 5:** KHÔNG
- **Phụ thuộc:** A1, A4
- **Chặn:** A6
- **Trạng thái:** ✅ DONE — **12/12 bUnit xanh** · suite 458/459 (1 fail flaky `UserManagementPageTests` WaitFor timeout — pass khi chạy riêng, không liên quan). `IParkingCameraApiClient` + `/parking/cameras` + `/parking/cameras/{new|id}` + `CameraCapabilityMatrix` + link Sitemap/menu (Owner only).

---

## 1. Mục tiêu

Shop owner tự cấu hình camera trong 3 phút, không cần VanAn can thiệp:

```
/parking/cameras            → danh sách + trạng thái + capability matrix
/parking/cameras/new        → chọn provider, nhập endpoint/credential, Test kết nối
/parking/cameras/{id}       → sửa, test lại, xem preview, tắt camera
```

---

## 2. Scope

### Trong scope
- `ParkingCameraApiClient` (mint token giữ role thật, giống `GuardApiClient`).
- `CameraList.razor` + `CameraEdit.razor` (+ `.razor.cs`).
- Provider selector + capability matrix (đọc từ `GET /api/parking/providers`).
- Form: GateCode, DisplayName, ProviderId (chỉ khi tạo), Endpoint, SnapshotUrlTemplate, ChannelId, Username, Password, Transport.
- Nút **Test kết nối** → latency + preview ảnh + error code.
- Nút **Tắt/Bật**, **Xóa mềm** (disable).
- Link trong `Sitemap.razor` (nhóm "Cài đặt"/"Tiện ích") + `ShopErpMenuService`.
- bUnit tests.

### Ngoài scope
- Live view/stream.
- ANPR config.
- Multi-camera drag/drop sơ đồ bãi.

---

## 3. Files dự kiến

| Layer | File |
|---|---|
| Client | `5_WebApps/ShopERP/Services/ParkingCameraApiClient.cs` |
| Client | `5_WebApps/ShopERP/Services/Dtos/ParkingCameraDtos.cs` |
| UI | `5_WebApps/ShopERP/Components/Pages/Parking/CameraList.razor` |
| UI | `5_WebApps/ShopERP/Components/Pages/Parking/CameraList.razor.cs` |
| UI | `5_WebApps/ShopERP/Components/Pages/Parking/CameraEdit.razor` |
| UI | `5_WebApps/ShopERP/Components/Pages/Parking/CameraEdit.razor.cs` |
| UI | `5_WebApps/ShopERP/Components/Pages/Parking/CameraCapabilityMatrix.razor` |
| Nav | `5_WebApps/ShopERP/Components/Pages/Sitemap.razor` |
| Nav | `5_WebApps/ShopERP/Services/ShopErpMenuService.cs` |
| DI | `5_WebApps/ShopERP/Program.cs` |
| Tests | `6_Tests/VanAn.ShopERP.Tests/Components/Parking/CameraListTests.cs` |
| Tests | `6_Tests/VanAn.ShopERP.Tests/Components/Parking/CameraEditTests.cs` |

---

## 4. UI Platform — component mapping

| Nhu cầu | Component | Ghi chú |
|---|---|---|
| Khung trang | `VanACard` | Header + body |
| Nút | `VanAButton` | Variant primary/secondary/outline/success |
| Cảnh báo | `VanAAlert` | error/success/warning |
| Input text | `VanAInput` | `Label`, `Type`, `Value`, `ValueChanged`, `Placeholder`, `Disabled`, `Required` |
| Select provider | `VanASelect` | `Options` là `IReadOnlyList<SelectOption>` (`UI.Platform/Models/ComponentModels.cs:85`) |
| Bảng danh sách | **`VanATable` KHÔNG tồn tại** | Dùng `<table class="table table-striped">` theo precedent `ProviderManagement.razor:46-80` — không tự viết CSS mới |

**Hard stop:** không tạo CSS/HTML thay thế component đã có.

---

## 5. Màn hình

### 5.1 `/parking/cameras`

```
┌ Cấu hình Camera giữ xe ────────────────────────────────┐
│ [ + Thêm camera ]                                      │
│ ┌ Cổng   │ Tên        │ Provider      │ Trạng thái      │
│ │ IN-1   │ Cổng vào   │ onvif         │ ● OK 2s trước  │
│ │ OUT-1  │ Cổng ra    │ http-snapshot │ ● Lỗi auth      │
│ └──────────────────────────────────────────────────────┘
│ Capability matrix (provider đang dùng)                  │
│  Snapshot ✓  ONVIF ✓  RTSP ✓  PTZ ✗  Cloud ✗           │
└────────────────────────────────────────────────────────┘
```

- Cột trạng thái: `LastHealthOk`, `LastHealthAt`, `LastErrorCode` → map sang text tiếng Việt.
- Không hiển thị username/password.
- Empty state: hướng dẫn chọn camera (link tới danh mục verified P1).

### 5.2 `/parking/cameras/new` và `/{id}`

| Field | Validate |
|---|---|
| GateCode | bắt buộc, ≤ 32, unique/tenant |
| DisplayName | bắt buộc, ≤ 128 |
| ProviderId | bắt buộc khi tạo; **readonly** khi sửa |
| Transport | mặc định theo provider capability |
| Endpoint | bắt buộc, `http(s)://host[:port]`, không userinfo |
| SnapshotUrlTemplate | chỉ hiện khi provider = `http-snapshot` |
| ChannelId | 1–64 |
| Username | optional |
| Password | optional; khi sửa để trống = giữ nguyên |
| Nút **Test kết nối** | gọi `POST /test`, hiện latency + preview + error code |
| Nút **Lưu** | tạo/cập nhật |
| Nút **Tắt camera** | disable, có confirm |

**Hint theo provider:**
- `onvif`: "Camera phải bật ONVIF (Profile S). Tapo: tạo Camera Account trong app."
- `http-snapshot`: "Hikvision: `/ISAPI/Streaming/channels/{channel}01/picture`. Dahua: `/cgi-bin/snapshot.cgi?channel={channel}`."
- Cảnh báo chung: "Không nhập mật khẩu vào URL. Nếu camera chỉ hỗ trợ HTTPS self-signed, dùng HTTP trong LAN."

---

## 6. TDD plan (bUnit — viết test trước)

| # | Test | Assert |
|---|---|---|
| 1 | `CameraList_RendersEmptyState_WhenNoCameras` | text hướng dẫn |
| 2 | `CameraList_RendersRows_WithHealthBadge` | 2 row, badge đúng |
| 3 | `CameraList_DoesNotRenderPassword` | DOM không chứa "password" value |
| 4 | `CameraEdit_ProviderSelect_LoadsFromApi` | option `onvif`, `http-snapshot` |
| 5 | `CameraEdit_ProviderId_ReadOnly_WhenEditing` | disabled/readonly |
| 6 | `CameraEdit_TestButton_ShowsLatencyAndPreview` | `img[src]` + "1.2s" |
| 7 | `CameraEdit_TestButton_ShowsErrorCode` | `CAM_AUTH_FAILED` hiển thị |
| 8 | `CameraEdit_Save_CallsApi_WithCorrectPayload` | DTO không chứa password khi để trống |
| 9 | `CameraEdit_InvalidEndpoint_ShowsValidation` | thông báo lỗi |
| 10 | `CameraEdit_Disable_RequiresConfirm` | không gọi API trước confirm |
| 11 | `Sitemap_Owner_SeesParkingCamerasLink` | link tồn tại |
| 12 | `Sitemap_Guard_DoesNotSeeParkingCamerasLink` | role guard không thấy |

**Kỹ thuật:** `Bunit.TestContext` + fake `ParkingCameraApiClient` (interface `IParkingCameraApiClient` để mock — thêm interface nhỏ, không over-engineering vì cần test).

---

## 7. API client

```csharp
public interface IParkingCameraApiClient
{
    Task<List<CameraProviderDto>> GetProvidersAsync();
    Task<List<ParkingCameraDto>> GetCamerasAsync();
    Task<ParkingCameraDto> GetCameraAsync(Guid id);
    Task<ParkingCameraDto> CreateAsync(CreateParkingCameraRequest req);
    Task<ParkingCameraDto> UpdateAsync(Guid id, UpdateParkingCameraRequest req);
    Task DisableAsync(Guid id);
    Task<CameraTestResultDto> TestAsync(Guid id);
}
```

- Base URL: `Gateway:BaseUrl` (giống `GuardApiClient`).
- Token: mint JWT giữ role thật (Owner) + `tenant_id` — copy `GuardApiClient.MintUserTokenAsync`.
- JSON: camelCase + `JsonStringEnumConverter`.

---

## 8. Acceptance

- [ ] 12 bUnit test xanh.
- [ ] Không password trong DOM/state/log.
- [ ] `ProviderId` readonly khi sửa.
- [ ] Test kết nối hiển thị latency + preview + error code.
- [ ] UI Platform: 0 CSS mới cho control có sẵn.
- [ ] Link chỉ hiện với Owner.
- [ ] Build 0 error · guard-check PASS.

---

## 9. RV (A6 — L3)

| Check | Kỳ vọng |
|---|---|
| Login Owner → `/parking/cameras` | render, không 500 |
| Tạo camera mock qua UI | row mới xuất hiện |
| Bấm Test kết nối | PASS + preview `<img>` |
| Sửa endpoint sai | alert `CAM_UNREACHABLE` |
| Tắt camera | badge "Đã tắt", row vẫn còn |
| Login Guard → `/parking/cameras` | 302/403 (không thấy link) |
| Hard refresh | dữ liệu còn (đã lưu DB) |

---

## 10. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| UI Platform thiếu table component | Dùng `<table class="table">` theo precedent ProviderManagement, không tự viết CSS |
| Blazor circuit disconnect khi Test lâu | Test timeout 5s + spinner + `StateHasChanged` |
| Password bị bind vào DOM | Dùng `InputText` type=password, không render value |
| Owner token mint sai role | Copy nguyên `GuardApiClient` pattern + test 8 |
| Preview ảnh hết hạn 5' | Ghi rõ "ảnh xem trước hết hạn sau 5 phút" |
