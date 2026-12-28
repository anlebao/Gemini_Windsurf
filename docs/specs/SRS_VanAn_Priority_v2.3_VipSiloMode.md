# SRS — VanAn Priority v2.3: VIP Silo Mode (per-tenant VIP packages)

**Status:** DRAFT — cần user decisions ở §1 trước khi implement
**Supersedes:** không — additive lên SRS v2.2 (prepaid wallet giữ nguyên)
**Template:** mirror `LoyaltyMode { Silo, Alliance }` (1_Shared/Domain.cs:3661) + `LoyaltyModeResolver` resolution order
**Nguồn nhu cầu:** audit QC 2026-12-26 — user hỏi "gói VIP của tenant nào hay cả platform?" → hiện tại chỉ có platform mode; cần mode tenant bán gói riêng

---

## 1. Quyết định cần user chốt (OPEN — block implementation)

| # | Câu hỏi | Option A (khuyến nghị) | Option B |
|---|---|---|---|
| D1 | **Silo sale có phải "tenant bán" thật?** | Platform vẫn là bên bán pháp lý (closed-loop §2.3 v2.2), tenant chỉ là *branding + beneficiary* — tiền vào platform Tingee, settle B2B cho tenant theo attribution | Tenant là bên bán → vi phạm constraint NĐ 52/2013 "không thu hộ" — CẦN review pháp chế, không khuyến nghị |
| D2 | Mode granularity | Per-tenant opt-in (tenant tự chọn có bán gói riêng hay không — mirror `IsAllianceMember`) | Global switch cho cả hệ |
| D3 | Hybrid hay thuần | **Hybrid**: platform plans vẫn tồn tại + silo plans bổ sung (khách có thể có cả 2 loại credit) | Thuần Silo — platform ngừng bán |
| D4 | Silo membership hay chỉ credit? | Chỉ credit scope (membership platform giữ global — identity/level vẫn 1) | Membership cũng per-tenant (phức tạp UX: nhiều membership song song) |
| D5 | Burn order khi khách có cả silo + platform credit | **Silo lot của tenant đó trước → platform lots sau** (khuyến khích tenant, đúng semantic "gói của quán xài ở quán") | FEFO thuần bất kể scope |

## 2. Mô hình kinh tế Silo (draft theo Option A)

| Khía cạnh | Platform mode (hiện tại) | Silo mode (mới) |
|---|---|---|
| Plan catalog | `PriorityPlanCatalog` TenantId.Empty — SystemAdmin CRUD | Catalog rows `TenantId = shop` — **tenant owner CRUD** qua ShopERP, sync PG (pattern TenantPriorityConfig SQLite→PG) |
| Tiền nạp | Platform Tingee (single merchant) | **Vẫn platform Tingee** (D1-A) — settlement B2B theo `AttributedTenantId` từ lúc mua |
| Credit scope | Dùng mọi tenant | **Chỉ tenant phát hành** — lot khóa `AttributedTenantId` ngay lúc purchase |
| Phí check-in | `VipCheckinFeeVnd` tenant config (đã có) | Giữ nguyên — burn đã ghi attribution đúng |
| Settlement | Ledger Burn.AttributedTenantId (đã có sẵn) | Thêm Purchase attribution → settlement biết tenant được bao nhiêu phần trăm doanh thu gói |
| Membership | Global 1/customer | Giữ global (D4-A); silo "membership" = subscription scoped tenant |

## 3. Ràng buộc pháp lý (kế thừa v2.2 §2 + Silo-specific)

1. Kế thừa nguyên v2.2 §2 (không "ký quỹ/tiền gửi", closed-loop, VAT 1 lần lúc nạp, settlement B2B)
2. **Silo-specific**: nếu D1-A — tenant KHÔNG phải bên bán → UI/plan copy KHÔNG được viết "Cafe X bán thẻ" mà là **"Gói VIP dành riêng cho Cafe X"** (platform vẫn là bên cung cấp dịch vụ, tenant là nơi áp dụng). Quan trọng cho NĐ 52/2013.
3. Silo credit expiry giữ semantic plan (`ExpiryPolicy`) — không thêm rule mới
4. Settlement Silo: tenant xuất HĐ cho Vạn An theo phần attribution — giống v2.2 §2.5, chỉ khác attribution bắt đầu từ Purchase thay vì chỉ Burn

## 4. Data model — deltas so với v2.2

### 4.1 `PrioritySalesMode` (enum mới — mirror LoyaltyMode)

```csharp
public enum PrioritySalesMode { Platform = 0, Silo = 1 }
```

### 4.2 `TenantPriorityConfig` — bổ sung additive (KHÔNG entity mới)

Entity đã versioned + có precedent `IsAllianceMember` (LoyaltyTenantConfig). Thêm:

```
VipSiloEnabled: bool (default false — opt-in như IsAllianceMember)
VipSiloSettlementPercent: decimal? — % doanh thu gói silo settle cho tenant
   (null = dùng global default từ config platform)
```

### 4.3 `IPrioritySalesModeResolver` (service mới — mirror LoyaltyModeResolver)

```
GetEffectiveModeAsync(tenantId) →
  tenantCfg.VipSiloEnabled == true → Silo
  else → Platform   (không có global opt-out; Platform là default an toàn)
```
Đơn giản hơn LoyaltyModeResolver (không cần global config row riêng — TenantPriorityConfig đã là per-tenant source).

### 4.4 `PriorityPlanCatalog` — TenantId từ Empty → scoped

- `TenantId.Empty` = platform plan (hiện có, giữ nguyên — backward compatible)
- `TenantId = {shop}` = silo plan — tenant owner CRUD qua ShopERP API → DataSync `vanan.shoperp.priority.plan.synced` → PG replica (pattern giống TenantPriorityConfig sync)
- Validation: silo plan PriceVnd/DurationDays trong range tenant được phép (global cap — SystemAdmin đặt, vd giá ≤ 500k, duration ≤ 90 ngày)

### 4.5 `PriorityCreditLot` — bổ sung `AttributedTenantId`

```
AttributedTenantId: Guid? — NULL = platform credit (dùng mọi tenant);
  {tenant} = silo credit (chỉ burn tại tenant đó)
```
- Stamp lúc purchase theo plan.TenantId — KHÔNG thay đổi sau (immutable)
- Migration: lots hiện có → NULL (platform) — backward compatible tự nhiên

### 4.6 `PrioritySubscription` — bổ sung `ScopedTenantId`

```
ScopedTenantId: Guid? — NULL = platform subscription; {tenant} = silo sub
```
- Burn/check-in resolution: sub scoped chỉ effect tại tenant đó
- Membership giữ global — Level/Status không per-tenant (D4-A)

### 4.7 Ledger — KHÔNG đổi schema

`AttributedTenantId` đã có sẵn và đã hoạt động đúng (burn ghi tenant check-in). Silo chỉ thêm Purchase entries với AttributedTenantId = shop bán → settlement report có đủ 2 chiều: tiền vào (purchase) + tiền ra (burn) theo tenant.

## 5. Luồng nghiệp vụ — deltas

### 5.1 Buy silo plan

```
Khách (trên shop page hoặc picker có group tenant) → POST /subscribe-plan {planCode}
→ SubscribePlanAsync resolve plan → plan.TenantId != Empty → SILO FLOW:
   1. Check silo mode active: resolver.GetEffectiveModeAsync(plan.TenantId) == Silo
      → không thì Fail("silo_not_enabled") (không phải mechanism_disabled)
   2. Mechanism gate vẫn áp dụng (VipTicket/Subscription theo plan.Mechanism)
   3. Open-sub check giữ nguyên rule "1 open sub" — nhưng scope theo ScopedTenantId:
      platform sub + silo sub tenant khác → vẫn chặn (pilot limitation giữ nguyên)
   4. Payment link → platform Tingee (D1-A) — returnUrl giữ nguyên
   5. Webhook confirm → lot.AttributedTenantId = plan.TenantId + subscription.ScopedTenantId
```

### 5.2 Check-in burn (thay đổi duy nhất về ordering)

```
BurnForCheckinAsync(customerId, TENANT_A, sessionId, fee):
  lots = open lots của account, ưu tiên:
    1. AttributedTenantId == TENANT_A (silo của quán này — D5-A)
    2. AttributedTenantId == null (platform credit)
  → KHÔNG bao giờ burn lot AttributedTenantId == tenant khác
  FEFO (ExpiresAt) trong từng nhóm giữ nguyên
```

### 5.3 Gift — scope mở rộng nhẹ

Gift code của silo plan → lot AttributedTenantId khi redeem. Gift của platform plan giữ nguyên. Không đổi mechanics.

### 5.4 Check-in resolution — membership

`IsEffectiveAt` + subscription query cần filter: sub `ScopedTenantId == session.Tenant || ScopedTenantId == null`. Silo sub của tenant B KHÔNG tạo quyền check-in VIP tại tenant A (trừ khi tenant A chấp nhận — config per tenant, default không).

## 6. API surface — deltas

| Endpoint | Thay đổi |
|---|---|
| `GET /plans` | Thêm `tenantId` filter/field trong response — picker group theo tenant. Backward compatible: field mới `issuingTenant` (null = platform) |
| `POST /subscribe-plan` | Resolve silo theo §5.1 — không đổi contract |
| `GET /wallet` | Response thêm `scopedBalance` breakdown: `{ platform: X, byTenant: [{tenantId, name, balance}] }` — additive field |
| ShopERP: `GET/POST /api/tenant-priority-config` | Thêm `vipSiloEnabled` + `vipSiloSettlementPercent` (cùng versioning pattern) |
| ShopERP: `/api/priority/plans` (mới) | Tenant owner CRUD silo plans — mirror shape SystemAdmin catalog API |
| SystemAdmin `/admin/priority-mechanisms` | Thêm view silo plans cross-tenant (read-only audit) |

## 7. UI deltas (đã audit — xem task PR7E)

- **KhachLink**: plan picker group theo tenant + tenant badge trên card; wallet breakdown per-tenant; shop page CTA "Gói VIP dành riêng cho quán này"; membership card giữ global + silo subs hiển thị như "gói quán X"
- **ShopERP**: trang `Owner → VIP Silo`: enable toggle, plan CRUD, sales/burn report
- **SystemAdmin**: silo plans oversight read-only
- Check-in theater giữ nguyên (đã per-tenant naturally)

## 8. Non-goals (scope control)

- KHÔNG build settlement payout flow (v2.2 đã note là phase sau — Silo chỉ đảm bảo attribution đầy đủ)
- KHÔNG per-tenant Tingee account (D1-A — platform giữ tiền)
- KHÔNG multi-membership per-tenant (D4-A)
- KHÔNG cross-tenant credit transfer/swap

## 9. Acceptance criteria (tổng quát — chi tiết ở task cards)

1. Tenant bật `VipSiloEnabled` → owner tạo plan → plan xuất hiện trong picker của khách (khi context tenant đó) sau sync PG
2. Khách mua silo plan → lot.AttributedTenantId = tenant → wallet hiện breakdown
3. Check-in tại tenant A với silo lot A + platform lot → trừ lot A trước (D5-A), ledger Burn.AttributedTenantId = A
4. Check-in tại tenant B (không có silo) → silo lot A KHÔNG bị đụng, chỉ trừ platform
5. Disable `VipSiloEnabled` → plans ẩn khỏi picker, credit đã bán vẫn burn được (đã trả tiền không mất)
6. Audit: query settlement report → purchase + burn theo tenant đầy đủ

## 10. Rủi ro đã biết (từ QC 2026-12-26)

- **F20 debt**: outbox→NATS silent loss vừa fix — Silo plan sync đi cùng pipe này, PHẢI có verify sync (positive-data assert) trong task
- **F18 pattern**: mọi model mới client-side phải mirror enum string + contract test
- **Settlement thật chưa build**: platform ôm float cả silo lẫn platform — cần legal sign-off trước khi mở silo bán thật (tương tự v2.2 §2.6)
