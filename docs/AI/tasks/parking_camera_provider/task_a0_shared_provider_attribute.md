# Task Card — A0: Tách `ProviderAttribute` dùng chung (retrofit)

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §5.3, D11
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §4
- **Wave:** A0 / 6 · **Mode:** IMPLEMENT (retrofit TDD) · **Gate 5:** KHÔNG
- **Phụ thuộc:** không
- **Chặn:** A1 (registry camera thứ 3)
- **Trạng thái:** 📝 PLANNED

---

## 1. Vấn đề

`ProviderAttribute` đang nằm trong namespace `VanAn.CoreHub.Services.Providers.POS` (khai báo trong `POSProviderRegistry.cs:5-17`). `EInvoiceProviderRegistry` phải `using ...Providers.POS` để dùng attribute (`EInvoiceProviderRegistry.cs:2`), và 2 provider e-invoice cũng vậy (`MisaEInvoiceProvider.cs:5`, `ViettelEInvoiceProvider.cs:7`).

Thêm registry thứ 3 (Camera) sẽ thành import chéo 3 chiều POS ↔ EInvoice ↔ Camera. Phải tách trước khi thêm.

**Không đổi hành vi** — chỉ di chuyển type + dọn using.

---

## 2. Scope

### Trong scope
- Tạo `3_CoreHub/Services/Providers/ProviderAttribute.cs`, namespace `VanAn.CoreHub.Services.Providers`.
- Xóa class khỏi `POSProviderRegistry.cs`.
- Dọn `using VanAn.CoreHub.Services.Providers.POS;` ở 3 file e-invoice (chỉ dùng cho attribute).
- Thêm `using VanAn.CoreHub.Services.Providers;` nếu compiler yêu cầu.
- Test retrofit: attribute ID + discovery cho cả 2 registry hiện có.

### Ngoài scope
- Không đổi interface/registry/factory hiện có.
- Không đổi `ProviderId` string.
- Không thêm provider mới.

---

## 3. Files dự kiến

| Layer | File | Thay đổi |
|---|---|---|
| CoreHub | `Services/Providers/ProviderAttribute.cs` | **MỚI** — class + `[AttributeUsage(AttributeTargets.Class)]` |
| CoreHub | `Services/Providers/POS/POSProviderRegistry.cs` | Xóa class attribute, thêm `using` parent nếu cần |
| CoreHub | `Services/Providers/EInvoice/EInvoiceProviderRegistry.cs` | Bỏ `using ...POS` |
| CoreHub | `Services/Providers/EInvoice/MisaEInvoiceProvider.cs` | Bỏ `using ...POS` |
| CoreHub | `Services/Providers/EInvoice/ViettelEInvoiceProvider.cs` | Bỏ `using ...POS` |
| Tests | `6_Tests/VanAn.Core.Tests/Services/ProviderAttributeTests.cs` | **MỚI** |

---

## 4. TDD plan (viết test trước)

| # | Test | Assert |
|---|---|---|
| 1 | `ProviderAttribute_StoresProviderId` | `new ProviderAttribute("onvif").ProviderId == "onvif"` |
| 2 | `ProviderAttribute_IsClassOnly` | `GetCustomAttribute<AttributeUsageAttribute>()` có `AttributeTargets.Class`, `AllowMultiple=false` |
| 3 | `EInvoiceRegistry_AutoRegister_StillFindsViettelAndMisa` | 2 provider ID, không regression |
| 4 | `POSRegistry_AutoRegister_StillFindsSapoAndKiotViet` | 2 provider ID, không regression |
| 5 | `ProviderAttribute_LivesInSharedNamespace` | `typeof(ProviderAttribute).Namespace == "VanAn.CoreHub.Services.Providers"` |

**Chạy trước khi sửa:** 3,4 phải xanh trên code hiện tại (baseline). Sau khi sửa: 1–5 xanh.

**Regression bắt buộc:**
- `EInvoiceProviderTests` (27 tests) — PASS.
- POS provider tests — PASS.
- `dotnet build VanAn.sln` — 0 error.

---

## 5. Implementation steps

1. Viết `ProviderAttributeTests` (1,2) → đỏ (type chưa tồn tại ở namespace mới).
2. Tạo `ProviderAttribute.cs` → 1,2 xanh.
3. Xóa class khỏi `POSProviderRegistry.cs`; thêm `using VanAn.CoreHub.Services.Providers;`.
4. Dọn 3 `using ...POS` ở e-invoice; build → nếu lỗi CS0246 thì thêm `using` parent.
5. Chạy full test suite Core.Tests → 3,4 xanh.
6. `guard-check.ps1` + `dotnet build VanAn.sln`.

---

## 6. Acceptance

- [ ] `ProviderAttribute` chỉ tồn tại **1 định nghĩa** (grep `class ProviderAttribute` = 1).
- [ ] Không file nào trong `Providers/EInvoice` còn `using ...Providers.POS`.
- [ ] EInvoiceProviderTests + POS tests PASS (không regression).
- [ ] Build 0 error, guard-check PASS.
- [ ] Không đổi public API của registry/factory.

---

## 7. RV

Card này không deploy riêng — RV gộp vào A6:
- L0 check: `GET /api/parking/providers` (sau A1) chứng minh attribute discovery hoạt động.
- Regression: gửi 1 hóa đơn e-invoice ở môi trường test → provider vẫn resolve (không bắt buộc nếu CI test đã cover).

---

## 8. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Quên file nào còn dùng namespace cũ | `grep -rn "Providers.POS"` + build |
| Xóa nhầm attribute khỏi POS registry | Test 4 baseline trước khi sửa |
| `AttributeUsage` đổi hành vi | Giữ nguyên `AllowMultiple=false` như bản gốc |
