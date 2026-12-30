# Task Card #2: Remit SLA Job — auto-flag shipper trễ hạn nộp COD

> **Status:** ✅ DONE — merged PR #231 (Lane B, commit 5aa8b972)
>   `FraudFlagType.RemittanceOverdue=8` (Option A), RemittanceSlaJob hourly, keys Community_MaxCodOutstanding + Community_RemitSlaHours
> **Priority:** P0 — Critical, gate trước pilot COD thật
> **Created:** 2026-10-30
> **Master plan:** `docs/AI/tasks/cod_risk_control/master_plan.md`
> **Prerequisite:** Card #1 khuyến nghị cùng sprint (cap + SLA bổ sung nhau)
> **Effort:** 0.5–1 ngày
> **Gap ref:** G2 (audit 2026-10-30)
> **⚠ Gate 5:** nếu chọn option thêm `FraudFlagType` enum → Domain change, cần tech-lead approval

## Problem

`RemitCodAsync` là **voluntary** — shipper tự bấm "Nộp tiền". Không có cơ chế nào phát hiện shipper thu COD xong rồi không nộp:
- `HeldTimeoutJob` chỉ xử lý `SalesReferral` Held-quá-48h
- Không job nào quét orders `CodCollectedAt` đã lâu nhưng chưa có leg `Remittance`
- Không auto-suspend shipper CommunityRole

→ Shipper gian ý có thể ôm tiền vô thời hạn; admin chỉ phát hiện khi tự vào xem `pending-remittances`.

**Evidence:**
- `Orders.CodCollectedAt` (Domain.cs:3098) — timestamp thu tiền
- `WalletTransaction` có `Type=Remittance, RelatedOrderId` — query "chưa remit" = LEFT JOIN pattern đã dùng trong `GetPendingRemittancesAsync`
- `CommunityRole.Deactivate()` (Domain.cs:5495) + `IsActive=false` — cơ chế suspend sẵn có
- `FraudFlag` entity + `FraudEntityType.Customer` + `FraudFlagType` — reuse hoặc mở rộng

## Solution

`RemittanceSlaJob : BackgroundService` — pattern `CoolingPeriodJob`:

```
Mỗi giờ (hourly, toggle-gated):
  1. cutoff = now − Community_RemitSlaHours (default 48h)
  2. Orders: CodCollectedAt < cutoff AND Status != cancelled
     AND NOT EXISTS WalletTransaction(Type=Remittance, RelatedOrderId=order.Id)
  3. Resolve shipperId = DeliveryTask.ShipperId của order
  4. Per overdue order:
     a. FraudFlag(entityType=Customer, entityId=shipperId, flagType, riskFactors=json{orderId, codAmount, overdueHours})
        — idempotent: skip nếu đã có flag cùng order
     b. Nếu shipper có ≥1 overdue → CommunityRole(Shipper).Deactivate()
        (re-activate thủ công qua admin sau khi remit đủ)
  5. Log tổng + admin nhìn qua /admin/community-fraud-flags + my-fraud-flags
```

**FraudFlagType — 2 options (chọn trong implement):**
- **Option A (đổi Domain — Gate 5):** thêm `RemittanceOverdue = 8` — rõ nghĩa, dễ report. Cần approval.
- **Option B (không đổi Domain):** dùng `HighRiskScore = 7` + riskFactors JSON chứa `"reason":"remittance_overdue"` — backward compat, không cần approval nhưng flag ít rõ.
- Khuyến nghị **A** nếu được duyệt; **B** làm fallback không-block.

**Deactivate vs cap:** Card #1 chặn nhận đơn MỚI bằng outstanding; card này suspend role khi QUA HẠN — 2 lớp bổ sung (cap = ngăn tích lũy, SLA = phạt trễ hạn).

## Scope Checklist

### Phase A — Job + query (Day 1)
- [ ] A1: `RemittanceSlaJob` trong `3_CoreHub/Services/` — clone structure `CoolingPeriodJob.cs` (Interval 1h, `IBackgroundServiceToggleService` gate, try/catch per cycle)
- [ ] A2: Settings `Community_RemitSlaHours` (int, default 48)
- [ ] A3: Query overdue = orders `CodCollectedAt < cutoff` ∧ `Status != cancelled` ∧ `!EXISTS(Remittance leg)` — reuse pattern `GetPendingRemittancesAsync` nhưng group theo shipper
- [ ] A4: Đăng ký `AddHostedService` trong `2_Gateway/Program.cs` (~line 2127, ngay sau HeldTimeoutJob)

### Phase B — Flag + suspend (Day 1)
- [ ] B1: Quyết định FraudFlagType (Option A cần tech-lead OK trước; Option B không block)
- [ ] B2: FraudFlag create idempotent (check exists per order trước khi add)
- [ ] B3: `CommunityRole.Deactivate()` cho shipper overdue — verify `accept-order` flow check `IsActive` (đọc lại path authorize; nếu role-active không được check khi accept thì thêm check — liên quan card #1)
- [ ] B4: Re-activate flow: admin endpoint hoặc manual — document trong guide

### Phase C — Tests + verify (Day 2)
- [ ] C1: Unit test job — seed order overdue không-remit → flag + role deactivated; đã remit → skip; chưa quá hạn → skip
- [ ] C2: Toggle off → job no-op (pattern có sẵn)
- [ ] C3: Idempotent — chạy 2 lần không duplicate flag

## Verification

1. Seed order COD collected 49h trước, không remit → sau 1 cycle: FraudFlag tồn tại + shipper `IsActive=false`
2. Shipper remit đủ → admin re-activate → nhận đơn lại được
3. Order cancelled hoặc đã remit → không flag
4. Log cycle: "RemittanceSlaJob: {n} overdue orders, {m} shippers flagged"

## Files to modify

| File | Change | Lines |
|---|---|---|
| `3_CoreHub/Services/RemittanceSlaJob.cs` | NEW — hourly job | ~120 |
| `2_Gateway/Program.cs` | `AddHostedService<RemittanceSlaJob>()` | +1 |
| `1_Shared/Domain.cs` | (Option A) `FraudFlagType.RemittanceOverdue=8` | +2 — **Gate 5** |
| `6_Tests/*` | Job tests | ~100 |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | False-positive: shipper đã nộp tiền mặt nhưng quên bấm remit → bị suspend oan | Remit là nút 1-chạm đã có; SLA 48h đủ dài; admin re-activate nhanh |
| R2 | Deactivate role → đơn đang giao dở không hoàn tất được | Chỉ chặn accept MỚI (verify accept-path check IsActive); đơn in-flight vẫn confirm/remit được — verify khi implement |
| R3 | Job scan toàn bảng Orders mỗi giờ | Filter `CodCollectedAt` + index; volume thấp giai đoạn đầu |
| R4 | Domain enum change bị từ chối | Option B dùng `HighRiskScore=7` + reason trong riskFactors |

## Related

- `CoolingPeriodJob` / `HeldTimeoutJob` — `3_CoreHub/Services/CoolingPeriodJob.cs:200`
- `CommunityRole.Deactivate` — `1_Shared/Domain.cs:5495`
- `FraudFlag` enums — `1_Shared/Domain.cs:5437-5455`
- Job registration — `2_Gateway/Program.cs:2127`
