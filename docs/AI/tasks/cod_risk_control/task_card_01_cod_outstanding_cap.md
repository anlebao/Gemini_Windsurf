# Task Card #1: COD Outstanding Cap — chặn shipper ôm tiền vô hạn

> **Status:** ✅ DONE — merged PR #231 (Lane B, commit 5aa8b972)
> **Priority:** P0 — Critical, gate trước pilot COD thật
> **Created:** 2026-10-30
> **Master plan:** `docs/AI/tasks/cod_risk_control/master_plan.md`
> **Prerequisite:** None
> **Effort:** 0.5 ngày
> **Gap ref:** G1 (audit 2026-10-30)

## Problem

`AcceptOrderAsync` (`3_CoreHub/Services/CommunityOrderService.cs:102`) chỉ check:
- Order status ∈ {confirmed, ready}
- Không có DeliveryTask active trùng

→ **Không check shipper đang giữ bao nhiêu COD chưa nộp.** Shipper ôm 50tr chưa remit vẫn nhận đơn COD mới bình thường. Tracking (`GetPendingRemittancesAsync`) chỉ là read-only — không có enforcement.

**Evidence:**
- `CommunityOrderService.AcceptOrderAsync` — không tham chiếu remittance
- `WalletService.GetPendingRemittancesAsync(shipperId)` (line ~989) đã trả list COD-collected-chưa-remit — chỉ cần sum
- `RemitCodAsync` idempotent per-order → outstanding = Σ pending remittances (chính xác, không double-count)

## Solution

Gate trong `AcceptOrderAsync`, TRƯỚC khi tạo DeliveryTask:

```csharp
// CC-RC-1: COD outstanding cap — shipper ôm quá ngưỡng không nhận đơn COD mới.
// Chỉ áp cho đơn COD (order.PaymentMethod == "cod" hoặc CodAmount > 0);
// đơn prepaid (external payment) không bị chặn — shipper không ôm tiền.
if (order.CodAmount > 0 || order.PaymentMethod == "cod")
{
    var outstanding = await _walletService.GetPendingRemittancesAsync(shipperId);
    var maxCod = await GetMaxCodOutstandingAsync(); // SystemSetting Community_MaxCodOutstanding, default 3tr
    if (outstanding.Sum(r => r.Amount) >= maxCod) return null; // → 409
}
```

**Quyết định cần chốt trong implement:**
- Điều kiện "đơn COD": verify field phân biệt COD vs prepaid trên `Order` (PaymentMethod string hay CodAmount) — đọc `ConfirmCodAsync` caller để xác định.
- Inject `IWalletService` vào `CommunityOrderService` — check ctor hiện tại, thêm param (DI auto-wire).
- Response: `AcceptOrderAsync` trả `null` → controller trả 409. Để phân biệt lý do, cân nhắc đổi signature thành result type hoặc throw `InvalidOperationException` với message rõ (xem controller `accept-order` đang map null→409 như thế nào).

## Scope Checklist

### Phase A — Enforcement (Day 1)
- [ ] A1: `SystemSetting` key `Community_MaxCodOutstanding` (decimal, default 3_000_000) — theo pattern `CommerceModeService` settings
- [ ] A2: Inject `IWalletService` + settings reader vào `CommunityOrderService`
- [ ] A3: Gate trong `AcceptOrderAsync` — chỉ cho đơn COD, sum pending-remittances ≥ cap → reject + log
- [ ] A4: Controller trả message rõ ("Bạn đang giữ {outstanding:N0}đ COD chưa nộp — nộp trước khi nhận đơn mới")

### Phase B — Tests + UX (Day 1)
- [ ] B1: Unit test `CommunityOrderServiceTests` — mock pending > cap → accept fail; < cap → pass; đơn non-COD → không bị chặn
- [ ] B2: KhachLink `NearbyOrders` — hiển thị lý do reject cho shipper (check error handling hiện tại của page)
- [ ] B3: Admin có thể chỉnh cap qua settings (reuse admin settings page hoặc thêm vào `/admin/community-fund`/`/admin/order-flow`)

## Verification

1. Seed shipper có 1 order COD 2tr collected-chưa-remit + cap=1.5tr → accept đơn COD mới → 409 kèm outstanding
2. Cùng shipper, đơn prepaid (external payment) → accept OK
3. Shipper remit xong → accept OK lại
4. Cap=0 hoặc setting missing → behavior? (quyết: missing → default 3tr; cap=0 → vô hạn? Khuyến nghị: 0 = tắt gate)

## Files to modify

| File | Change | Lines |
|---|---|---|
| `3_CoreHub/Services/CommunityOrderService.cs` | Inject IWalletService + gate trong AcceptOrderAsync | ~25 |
| `2_Gateway/Controllers/CommunityController.cs` | Map reject → 409 message (nếu cần phân biệt) | ~10 |
| `6_Tests/*` CommunityOrderService tests | Cap cases | ~60 |
| `1_Shared/Domain.cs` hoặc settings consts | Key `Community_MaxCodOutstanding` | ~3 |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Đơn prepaid bị chặn nhầm | Gate chỉ khi COD — verify điều kiện phân biệt trước khi code |
| R2 | Shipper không nhận đơn nào được → delivery đứng | Cap đủ cao (3tr) + nút remit đã có sẵn trên `/community/wallet` |
| R3 | `GetPendingRemittancesAsync` per-accept = 1 query thêm | Indexed trên RelatedOrderId/Type — chấp nhận được ở tần suất accept |
| R4 | Cap=0 ambiguous | Document: 0 = gate off |

## Related

- `WalletService.GetPendingRemittancesAsync` — `3_CoreHub/Services/WalletService.cs:989`
- `RemitCodAsync` — `3_CoreHub/Services/WalletService.cs:897`
- `AcceptOrderAsync` — `3_CoreHub/Services/CommunityOrderService.cs:102`
- Settings pattern — `3_CoreHub/Services/CommerceModeService.cs:24`
