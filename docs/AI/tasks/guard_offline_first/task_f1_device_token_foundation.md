# Task Card — F1: GuardDevice + GuardToken foundation

- **SRS:** `SRS_Guard_Offline_First_v1.0` §7, §9
- **Plan:** `guard-offline-first-master-plan.md` §3.1
- **Mode:** IMPLEMENT (TDD) · **Gate 5:** APPROVED 2026-12-03
- **Phụ thuộc:** không · **Chặn:** F2, F3, F4
- **Trạng thái:** ✅ DONE 2026-12-03 (domain + EF + migration + 18/18 tests) — merged main `976f0d1e` + deployed (migration auto-apply qua CD; chưa verify psql trên prod)

---

## 0. Kết quả implement

| Hạng mục | Kết quả |
|---|---|
| Domain | `GuardDevice` + `GuardDeviceId` + `GuardToken` + `GuardTokenId` + `GuardTokenStatus` trong `1_Shared/Domain.cs` |
| EF | `GuardDeviceConfiguration` + `GuardTokenConfiguration` (Ignore VO, unique indexes) |
| DbContext | `VanAnDbContext` + `IVanAnDbContext` + `ShopERPDbContext` (Ignore PG-only) |
| Migration | `20261202231523_AddGuardDeviceAndTokens` — 2 CREATE TABLE + 4 index, **0 DROP** |
| Tests | `GuardDeviceTests` 8/8 + `GuardTokenTests` 10/10 = **18/18 PASS** |
| Build | `VanAn.CoreHub` 0 error |
| Guard-check | untracked/SQL/encoding/windsurf/architecture/build PASS |

---

## 1. Scope

- `GuardDevice` + `GuardDeviceId` + methods `Touch/MarkSynced/Disable/Enable`.
- `GuardToken` + `GuardTokenId` + `GuardTokenStatus` + `Consume/Expire/Revoke`.
- EF configs + DbSet + `IVanAnDbContext`.
- Migration `AddGuardDeviceAndTokens` (PG, 0 DROP).

Ngoài scope: API, PWA, token generation service.

---

## 2. Files

| Layer | File |
|---|---|
| Domain | `1_Shared/Domain.cs` |
| Infra | `3_CoreHub/Infrastructure/Configurations/GuardDeviceConfiguration.cs` |
| Infra | `3_CoreHub/Infrastructure/Configurations/GuardTokenConfiguration.cs` |
| Infra | `3_CoreHub/Infrastructure/VanAnDbContext.cs` |
| Infra | `3_CoreHub/Infrastructure/IVanAnDbContext.cs` |
| Infra | `3_CoreHub/Infrastructure/Migrations/*_AddGuardDeviceAndTokens.cs` |
| Tests | `6_Tests/VanAn.Core.Tests/Guard/GuardDeviceTests.cs` |
| Tests | `6_Tests/VanAn.Core.Tests/Guard/GuardTokenTests.cs` |

---

## 3. TDD plan (viết test trước)

### GuardDevice (8)

| # | Test |
|---|---|
| 1 | `Ctor_SetsIdEqualsBusinessKey` |
| 2 | `Ctor_RequiresName` |
| 3 | `Ctor_RequiresKeyHash` |
| 4 | `Ctor_SetsEnabledAndPairedAt` |
| 5 | `Touch_UpdatesLastSeenAt` |
| 6 | `MarkSynced_UpdatesLastSyncAt` |
| 7 | `Disable_SetsIsEnabledFalse` |
| 8 | `Enable_SetsIsEnabledTrue` |

### GuardToken (10)

| # | Test |
|---|---|
| 9 | `Ctor_SetsIdEqualsBusinessKey` |
| 10 | `Ctor_StatusReserved` |
| 11 | `Ctor_RequiresTokenHash` |
| 12 | `Ctor_RequiresShortCode` |
| 13 | `Consume_FromReserved_SetsConsumed` |
| 14 | `Consume_Twice_Throws` |
| 15 | `Consume_Expired_Throws` |
| 16 | `Expire_FromReserved_SetsExpired` |
| 17 | `Revoke_FromReserved_SetsRevoked` |
| 18 | `Consume_AfterRevoked_Throws` |

---

## 4. Acceptance

- [ ] 18 test xanh.
- [ ] Migration 1 CREATE TABLE ×2 + index; 0 DROP.
- [ ] `dotnet build VanAn.sln` 0 error.
- [ ] `guard-check.ps1` PASS.
- [ ] Single-Identity: `Id == VO.Value`; EF `Ignore(VO)`.

---

## 5. RV

Gộp vào `task_rv_sweep.md` L2 (migration applied, bảng tồn tại).
