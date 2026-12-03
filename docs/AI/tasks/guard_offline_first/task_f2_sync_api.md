# Task Card — F2: Pairing + token reserve + batch sync API

- **SRS:** §4.1–4.4, §8
- **Phụ thuộc:** F1 · **Chặn:** F3
- **Mode:** IMPLEMENT (TDD) · **Gate 5:** không (chỉ service/controller)
- **Trạng thái:** ✅ DONE 2026-12-03 (services + repos + controllers + 26/26 tests) — merged main `976f0d1e` (PR #201) + deployed CD `47045340619`; flag `Guard:OfflineFirstEnabled` default OFF → API 503

---

## 0. Kết quả implement

| Hạng mục | Kết quả |
|---|---|
| Repos | `IGuardDeviceRepository`/`GuardDeviceRepository` · `IGuardTokenRepository`/`GuardTokenRepository` (tenant-scoped) |
| Services | `GuardDeviceService` (create/pair/revoke/heartbeat) · `GuardTokenService` (reserve/remaining/consume) · `GuardSyncService` (batch ≤50, idempotent theo token) |
| Crypto | `GuardCrypto` (key 256-bit base64url, SHA256 hash, constant-time compare) |
| JWT | `IJwtTokenService` thêm `lifetime` optional; device token role `GuardDevice`, 30 ngày, claim `device_id` |
| Controllers | `GuardDeviceController` (owner CRUD + pair anonymous + heartbeat) · `GuardTokenController` (reserve/remaining) · `GuardSyncController` (sync) |
| Auth | Policy `GuardDevice` (role + tenant_id) trong Gateway |
| DI | Gateway `Program.cs` — repos + 3 services |
| Tests | Device 8/8 · Token 8/8 · Sync 10/10 = **26/26 PASS** |
| Build | Gateway + CoreHub + ShopERP: **0 error** |

**Ghi chú thiết kế:** idempotency neo theo `GuardToken` (mỗi phiên offline tiêu thụ đúng 1 token) — duplicate sync cùng token trả `Duplicate` + `sessionId` cũ. `clientSessionId` chỉ là correlation ID. Ảnh sync upload qua `IR2StorageService`; không có ảnh dùng sentinel `offline/no-photo` (sẽ bỏ khi F4 nới Domain cho phép ảnh rỗng).

---

## 1. Scope

- `IGuardDeviceService`: create (pairing key), revoke, pair, heartbeat.
- `IGuardTokenService`: reserve batch, remaining.
- `IGuardSyncService`: batch sync (idempotent).
- `GuardDeviceController`, `GuardTokenController`, `GuardSyncController`.
- Device token JWT (30 ngày, claim `device_id` + `tenant_id`).
- Feature flag `Guard:OfflineFirstEnabled`.

Ngoài scope: PWA.

---

## 2. Files

| Layer | File |
|---|---|
| CoreHub | `Services/Guard/IGuardDeviceService.cs` + impl |
| CoreHub | `Services/Guard/IGuardTokenService.cs` + impl |
| CoreHub | `Services/Guard/IGuardSyncService.cs` + impl |
| CoreHub | `Repositories/IGuardDeviceRepository.cs` + impl |
| CoreHub | `Repositories/IGuardTokenRepository.cs` + impl |
| Gateway | `Controllers/GuardDeviceController.cs` |
| Gateway | `Controllers/GuardTokenController.cs` |
| Gateway | `Controllers/GuardSyncController.cs` |
| Gateway | `Program.cs` (DI + policy `GuardDevice`) |
| Tests | `6_Tests/VanAn.Core.Tests/Guard/GuardDeviceServiceTests.cs` |
| Tests | `6_Tests/VanAn.Core.Tests/Guard/GuardTokenServiceTests.cs` |
| Tests | `6_Tests/VanAn.Core.Tests/Guard/GuardSyncServiceTests.cs` |

---

## 3. TDD plan

### Device service (8)
- `Create_ReturnsPairingKeyOnce_StoresHashOnly`
- `Create_DuplicateName_Throws`
- `Pair_ValidKey_ReturnsDeviceToken`
- `Pair_InvalidKey_Throws`
- `Pair_DisabledDevice_Throws`
- `Revoke_DisablesDevice`
- `Heartbeat_UpdatesLastSeen`
- `CrossTenant_Device_NotFound`

### Token service (8)
- `Reserve_CreatesCountTokens_StatusReserved`
- `Reserve_ShortCodes_UniquePerTenantDate`
- `Reserve_ReturnsPlaintextOnce_StoresHashOnly`
- `Reserve_ExceedDailyCap_Throws`
- `Remaining_CountsReservedOnly`
- `Consume_ValidToken_MarksConsumed`
- `Consume_ExpiredToken_Throws`
- `Consume_DoubleSpend_Throws`

### Sync service (10)
- `Sync_HappyPath_CreatesVehicleSession`
- `Sync_SameClientSessionId_IsIdempotent`
- `Sync_InvalidToken_ReturnsInvalidToken`
- `Sync_TokenAlreadyConsumed_ReturnsConflict`
- `Sync_ExpiredToken_ReturnsExpired`
- `Sync_PartialBatch_ReturnsPerItemResults`
- `Sync_CrossTenantToken_Rejected`
- `Sync_ClockOffset_AppliedToIssuedAt`
- `Sync_Photos_UploadedAfterSession`
- `Sync_FeatureFlagOff_Returns503`

---

## 4. Acceptance

- [ ] 26 test xanh.
- [ ] Pairing key/token không bao giờ trong log/response sau lần đầu.
- [ ] Sync idempotent (chạy 2 lần → 1 session).
- [ ] Cross-tenant 404.
- [ ] Build + guard-check PASS.

---

## 5. RV

`task_rv_sweep.md` L0 (12) + L1 (14).
