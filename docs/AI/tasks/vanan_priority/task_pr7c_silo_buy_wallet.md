# TASK CARD PR7C — VIP SILO: buy flow + credit scoping + wallet/plans API deltas

> Status: ✅ DONE — merged develop (PR7A–F `4be414c6`…`97f56694`, docs `494302e5`) + **RV demo PASS 2026-12-27**: full lifecycle mint→opt-in→buy `rv-silo-tuan` 45k→Tingee paid→sub active+ScopedTenantId→check-in burn silo lot (45k→35k, platform untouched)→order→paid→accounting reconcile. Browser RV: CTA shop page→picker 2 nhóm ĐỀ XUẤT→Mua→Tingee checkout 45.000đ live→wallet scopedBalance đúng. Depends: PR7B (silo plans đã tồn tại trong PG catalog).
> Phạm vi: Gateway/CoreHub services + API contracts. KHÔNG razor UI (PR7E), KHÔNG burn ordering (PR7D — nhưng PR7C phải stamp đúng để PR7D đọc được).
>
> **TDD bắt buộc:** viết test trước. Money path — test coverage mua + stamp lot là bắt buộc.
> **Contract drift guard (F18 lesson):** mọi field enum trong response MỚI/ĐỔI phải có bUnit deserialize test phía KhachLink với payload thật dạng string.

---

## 1. SCOPE — `PrioritySubscriptionService.SubscribePlanAsync` (3_CoreHub/Services/Priority/)

Luồng hiện tại (SRS v2.2): resolve plan → mechanism gate → 1-open-sub check → Tingee PaymentLink → pending sub → webhook grants lot.

Thêm nhánh silo (SRS v2.3 §5.1):

```csharp
if (plan.TenantId != TenantId.Empty) // silo plan
{
    var mode = await _salesModeResolver.GetEffectiveModeAsync(plan.TenantId, ct);
    if (mode != PrioritySalesMode.Silo)
        return SubscribePlanResult.Fail("silo_not_enabled");
}
// mechanism gate giữ nguyên — áp dụng cả 2 mode
// 1-open-sub check giữ nguyên semantics hiện tại (SRS §5.1: giữ nguyên, KHÔNG "fix" thành per-tenant — pilot limitation)
```

- `PrioritySubscription.Create` ghi `ScopedTenantId = plan.TenantId == Empty ? null : plan.TenantId.Value`
- Pending sub `ScopedTenantId` lưu trong payload Tingee `metadata` (đã có pattern planCode trong metadata — thêm `scopedTenantId`) để webhook khôi phục

### 1.2 `PriorityCreditWalletService` — stamp lot attribution

- `GrantPurchaseCreditAsync` (webhook path): `lot.AttributedTenantId = subscription.ScopedTenantId` (null → platform như cũ)
- `GrantFreeCreditAsync` (tặng): tham số optional `attributedTenantId` — admin tặng credit platform → null; tương lai tenant tặng silo credit → shop id. Task này chỉ thêm tham số + truyền, chưa có caller silo
- `ApplyGiftAsync`: gift của silo plan → lot AttributedTenantId = gift.Plan.TenantId (gift đã có PlanCode → resolve plan)

## 2. API DELTAS

### 2.1 `GET /api/priority/plans`

Response DTO thêm field (additive, backward compatible):

```jsonc
{ "code": "CAFEX_VIP_TUAN", ..., "issuingTenant": { "id": "guid", "name": "Cafe X" } | null }
```

- `issuingTenant = null` → platform plan (hiển thị như cũ)
- Resolver tên tenant từ `Tenants` PG — join/lookup (verify tên cột/bảng tenants thật trong gateway DbContext)
- Filter rule: silo plans chỉ trả khi tenant đang `VipSiloEnabled` (check qua resolver hoặc config replica — chọn đường nhẹ hơn trong code review, document quyết định)
- **KHÔNG filter theo context** ở API — trả hết, UI group (SRS §6: picker group theo tenant là việc của PR7E)

### 2.2 `GET /api/priority/wallet`

Thêm additive field:

```jsonc
{ "balanceVnd": 90000,
  "scopedBalance": { "platform": 50000,
    "byTenant": [ { "tenantId": "guid", "tenantName": "Cafe X", "balanceVnd": 40000 } ] } }
```

- Tính từ open lots group theo `AttributedTenantId` — BalanceVnd tổng giữ nguyên

## 3. TESTS

- `SubscribePlanAsync`: silo plan + tenant silo-on → pending sub ScopedTenantId=shop; silo plan + tenant silo-off → `silo_not_enabled`; platform plan regression → ScopedTenantId=null
- Webhook → `GrantPurchaseCreditAsync`: lot.AttributedTenantId=shop cho silo sub; null cho platform sub
- Wallet view: customer có 1 platform lot + 1 silo lot → scopedBalance đúng 2 nhóm; customer chỉ platform → `byTenant: []`
- KhachLink model deserialize test: payload `issuingTenant` + `scopedBalance` thật (string enum nếu có)

## 4. ACCEPTANCE (RV)

- [ ] Tạo silo plan (PR7B endpoint) → `GET /plans` trả plan với `issuingTenant.name` đúng
- [ ] Mua silo plan → webhook → PG `PriorityCreditLots` row `AttributedTenantId=shop` + subscription `ScopedTenantId=shop`
- [ ] `GET /wallet` scopedBalance: `platform` + `byTenant` khớp lots thật (positive-data — query DB đối chiếu, không chỉ đọc response)
- [ ] Regression: mua platform plan → lot NULL + wallet như cũ

## 5. NON-GOALS

- KHÔNG đổi burn ordering (PR7D), check-in resolution (PR7D), picker UI (PR7E)
- KHÔNG refund/cancel silo sub — policy giữ nguyên v2.2
