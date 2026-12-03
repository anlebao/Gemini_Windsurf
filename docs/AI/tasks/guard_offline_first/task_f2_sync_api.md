# Task Card — F2: Pairing + token reserve + batch sync API

- **SRS:** §4.1–4.4, §8
- **Phụ thuộc:** F1 · **Chặn:** F3
- **Mode:** IMPLEMENT (TDD) · **Gate 5:** không (chỉ service/controller)
- **Trạng thái:** 📝 PLANNED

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
