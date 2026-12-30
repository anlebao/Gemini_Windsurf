# Task Card #4: Reseller thiếu ProductCostPrice — chống margin phình im lặng

> **Status:** ✅ DONE — merged PR #232 (Lane A, commit 7dcce8d6)
>   ResellerPricingException + missing-cost block; margin<0 flag
> **Priority:** P1 — High (sai sổ kế toán âm thầm, phát hiện muộn)
> **Created:** 2026-10-30
> **Master plan:** `docs/AI/tasks/cod_risk_control/master_plan.md`
> **Prerequisite:** None
> **Effort:** 0.5 ngày
> **Gap ref:** G4 (audit 2026-10-30)

## Problem

`SnapshotCommerceModeAsync` (`3_CoreHub/Services/OrderService.cs:~1687`):

```csharp
foreach (var item in items)
{
    if (costPriceLookup.TryGetValue(item.ProductId, out var cp))
        totalCostPrice += item.Quantity * cp;
}
```

Product không có row trong `ProductCostPrice` → **đóng góp 0đ vào CostPrice** → `PlatformMargin = SellPrice − 0` bị phình → PlatformFee + CommunityFund tính trên margin ảo → kế toán sai, và **không warning nào** (chỉ warning cho trường hợp `_dbContext` null, không warning cho missing-per-product).

Hệ quả pháp lý: Supplier VAT trên costPrice = 0 → sổ supplier ghi sai doanh thu.

## Solution

Hai lớp, đặt sau setting toggle:

```csharp
var missingProductIds = productIds.Where(id => !costPriceLookup.ContainsKey(id)).ToList();
if (missingProductIds.Count > 0)
{
    _logger.LogWarning(
        "SnapshotCommerceModeAsync: Order {OrderId} Reseller — {Count} products missing ProductCostPrice: {Ids}. CostPrice understated → margin overstated.",
        order.Id, missingProductIds.Count, string.Join(',', missingProductIds));

    if (await _commerceModeService.IsResellerRequireCostPriceAsync())
        throw new InvalidOperationException(
            $"Reseller order requires ProductCostPrice for all items — missing: {missingProductIds.Count} products.");
}
```

**Plus sanity check margin:**
```csharp
if (platformMargin < 0m)
{
    _logger.LogWarning("...negative margin — flag for review");
    // + FraudFlag hoặc admin notification (reuse fraud-flags channel)
}
```

**Quyết định:**
- Setting `Reseller_RequireCostPrice` (bool): `false` = warn-only (backward compat, admin theo dõi); `true` = block checkout (strict). Default `false`, bật `true` khi pilot ổn định.
- Khi block: checkout trả lỗi rõ → customer thấy "sản phẩm chưa thể đặt qua kênh này" + admin được log productIds để bổ sung giá vốn.
- Margin < 0 luôn flag (không cần setting) — đây là anomaly, không phải config.

## Scope Checklist

### Phase A — Detection (Day 1)
- [ ] A1: Thu thập `missingProductIds` trong loop hiện tại → log warning rõ ràng (không im lặng)
- [ ] A2: Setting `Reseller_RequireCostPrice` trong `CommerceModeService` (thêm method `IsResellerRequireCostPriceAsync`)
- [ ] A3: Strict mode → `InvalidOperationException` → checkout endpoint map → 400 message phù hợp
- [ ] A4: Negative-margin check → log + FraudFlag (reuse `HighRiskScore=7` / hoặc channel admin notify có sẵn)

### Phase B — Ops + tests (Day 1)
- [ ] B1: Verify `/api/admin/product-cost-price` UI (admin set cost per product) — đảm bảo đường fix cho operator sau khi nhận warn
- [ ] B2: Unit tests: thiếu 1 product → warn + (strict) throw; đủ cost → pass; margin<0 → flag
- [ ] B3: RV: tạo đơn Reseller có product chưa set cost → check log/behavior cả 2 chế độ toggle

## Verification

1. Reseller order, 1/3 products thiếu cost → warn log liệt kê đúng productId; strict → order không tạo (400)
2. CostPrice đầy đủ → đơn tạo bình thường, margin đúng
3. CostPrice set lỗi > SellPrice → margin âm → flag/log
4. Marketplace mode → không ảnh hưởng (path riêng)

## Files to modify

| File | Change | Lines |
|---|---|---|
| `3_CoreHub/Services/OrderService.cs` | Missing-cost detection + strict throw + margin check | ~30 |
| `3_CoreHub/Services/CommerceModeService.cs` + `ICommerceModeService.cs` | Setting `Reseller_RequireCostPrice` | ~20 |
| `2_Gateway/Controllers/PublicOrdersController.cs` | Map InvalidOperation → 400 (nếu chưa map) | ~5 |
| `6_Tests/*` | Coverage | ~80 |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Strict mode block checkout khi admin quên set cost → mất đơn | Default warn-only; strict chỉ bật khi quy trình set-cost ổn định |
| R2 | CostPrice=0 hợp lệ (quà tặng) bị coi là thiếu | Missing = không có row; row tồn tại với CostPrice=0 vẫn hợp lệ |
| R3 | POS/legacy path không qua snapshot → vẫn sót | Scope card này chỉ cho checkout/community path; note trong doc |

## Related

- `SnapshotCommerceModeAsync` — `3_CoreHub/Services/OrderService.cs:1639-1740`
- `ProductCostPrice` — `1_Shared/Domain/Aggregates/ProductCostPriceAggregate/ProductCostPrice.cs`
- Admin set cost — `POST /api/admin/product-cost-price`
- `ComputeMarginSplit` rate invariant — `3_CoreHub/Services/WalletService.cs:~560`
