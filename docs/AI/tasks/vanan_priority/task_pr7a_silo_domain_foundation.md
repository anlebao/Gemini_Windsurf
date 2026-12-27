# TASK CARD PR7A — VIP SILO: domain foundation (mode enum, config fields, catalog scope, lot/subscription stamps, resolver)

> Status: ✅ DONE — merged develop (PR7A–F `4be414c6`…`97f56694`, docs `494302e5`) + **RV demo PASS 2026-12-27**: full lifecycle mint→opt-in→buy `rv-silo-tuan` 45k→Tingee paid→sub active+ScopedTenantId→check-in burn silo lot (45k→35k, platform untouched)→order→paid→accounting reconcile. Browser RV: CTA shop page→picker 2 nhóm ĐỀ XUẤT→Mua→Tingee checkout 45.000đ live→wallet scopedBalance đúng. Depends: SRS v2.3 decisions D1–D5 đã chốt (mặc định theo Option A). Additive lên prepaid wallet v2.2 — không đổi behavior hiện tại khi `VipSiloEnabled=false`.
> Phạm vi: CHỈ domain + infrastructure (entities, enum, resolver, EF configs, migration). KHÔNG UI, KHÔNG API endpoints, KHÔNG đổi logic burn/buy (đó là PR7C/PR7D).
>
> **TDD bắt buộc:** viết test trước (domain unit tests cho resolver + entity mutations), xem fail, mới implement.

---

## 1. SCOPE — ENTITIES & ENUM (1_Shared/Domain.cs)

### 1.1 `PrioritySalesMode` enum (mới — mirror LoyaltyMode)

```csharp
/// <summary>Chế độ bán gói VIP — Platform (hiện tại, platform-owned) vs Silo (tenant có gói riêng).
/// Giá trị hiệu lực qua IPrioritySalesModeResolver: tenant VipSiloEnabled → Silo, còn lại → Platform.</summary>
public enum PrioritySalesMode
{
    /// <summary>Platform bán hết — gói TenantId.Empty, credit dùng mọi tenant. Default an toàn.</summary>
    Platform = 0,
    /// <summary>Tenant có gói riêng — catalog rows TenantId=shop, credit khóa AttributedTenantId.</summary>
    Silo = 1
}
```

### 1.2 `TenantPriorityConfig` — bổ sung 2 field (giữ versioning pattern)

```csharp
/// <summary>PR7A (SRS v2.3 §4.2): tenant opt-in bán gói VIP riêng — precedent IsAllianceMember (loyalty).
/// Default false = Platform mode. Toggle đi qua versioning workflow hiện có (EffectiveFrom/Version).</summary>
public bool VipSiloEnabled { get; protected set; } = false;

/// <summary>% doanh thu gói silo settle cho tenant (D1-A: platform vẫn thu tiền, settle B2B).
/// null → dùng global default từ config platform (SystemAdmin). Range [0, 100].</summary>
public decimal? VipSiloSettlementPercent { get; protected set; }
```

Thêm method `SetVipSilo(bool enabled, decimal? settlementPercent, string? reason)` — đi qua cùng NewVersion/audit path như `SetServiceFee` hiện có (đọc `SetServiceFee` + `LoyaltyTenantConfig.IsAllianceMember` mutation để mirror đúng versioning semantics).

### 1.3 `PriorityPlanCatalog` — TenantId scope (Domain.cs ~7342+)

- Entity đã `base(tenantId)`; hiện mọi row TenantId.Empty (platform). Cho phép ctor/factory nhận tenant thật → silo plan
- Factory mới `PriorityPlanCatalog.CreateSiloPlan(TenantId tenant, ...)` hoặc mở rộng ctor — silo plan validation: `PriceVnd ≤ SiloMaxPriceVnd` + `DurationDays ≤ SiloMaxDurationDays` (consts mới trên entity — ví dụ 500k/90 ngày; giá trị cụ thể chốt lúc review, đặt const để dễ đổi)
- Comment update: "TenantId.Empty = platform plan; TenantId={shop} = silo plan"

### 1.4 `PriorityCreditLot` — `AttributedTenantId`

```csharp
/// <summary>PR7A (SRS v2.3 §4.5): tenant phát hành credit — NULL = platform (dùng mọi tenant),
/// {shop} = silo lot (chỉ burn tại tenant đó). Immutable sau purchase.</summary>
public Guid? AttributedTenantId { get; protected set; }
```

Stamp trong purchase path là PR7C — task này chỉ thêm field + EF mapping + (nếu cần) param nhận vào factory của lot.

### 1.5 `PrioritySubscription` — `ScopedTenantId`

```csharp
/// <summary>PR7A (SRS v2.3 §4.6): null = subscription platform (global); {tenant} = silo sub —
/// chỉ effect tại tenant đó trong check-in resolution.</summary>
public Guid? ScopedTenantId { get; protected set; }
```

### 1.6 `IPrioritySalesModeResolver` (service interface — mirror LoyaltyModeResolver)

```csharp
/// <summary>PR7A (SRS v2.3 §4.3): resolve chế độ bán VIP hiệu lực của tenant —
/// đơn giản hơn LoyaltyModeResolver (không cần global row: tenant VipSiloEnabled → Silo, else Platform).</summary>
public interface IPrioritySalesModeResolver
{
    Task<PrioritySalesMode> GetEffectiveModeAsync(TenantId tenantId, CancellationToken ct = default);
}
```

Impl `PrioritySalesModeResolver` trong `3_CoreHub/Services/Priority/` — đọc `TenantPriorityConfigs` (latest effective version) trên PG replica (bảng đã sync sẵn qua NatsSyncWorker/DataSync path — verify tên bảng + sync subject thật trong CoreHubDbContext trước khi viết).

## 2. EF CONFIGS + MIGRATION

- `PriorityPlanCatalogConfiguration`: TenantId đã map sẵn qua BaseEntity — chỉ thêm index mới nếu cần query theo tenant (index `(TenantId, IsActive)` composite)
- `PriorityCreditLotConfiguration` + `PrioritySubscriptionConfiguration`: map 2 field mới (nullable Guid)
- `TenantPriorityConfig` phía ShopERP SQLite: 2 field mới → migration SQLite theo pattern migration ShopERP hiện có (kiểm tra ShopERP migrations folder — ShopERP tự manage SQLite schema)
- PG migration (CoreHub/Gateway DbContext): `AddColumn AttributedTenantId`, `ScopedTenantId`, index tenant trên catalog
- Migration data: rows hiện có → NULL/Empty mặc định — backward compatible tự nhiên (không cần data migration)

## 3. TESTS (viết trước)

- `PrioritySalesModeResolverTests` (CoreHub services tests): tenant chưa có config → Platform; có config `VipSiloEnabled=true` → Silo; version mới nhất effective
- `PriorityPlanCatalog` silo factory tests: tạo silo plan trong cap → OK; quá cap → domain exception
- `TenantPriorityConfig.SetVipSilo` version bump + percent validation test (mirror SetServiceFee tests hiện có)
- T1: suite test mới vào CI cùng commit

## 4. ACCEPTANCE

- [ ] Build xanh 0 errors; migration apply sạch trên DB tồn tại (rows cũ NULL defaults)
- [ ] Resolver trả Platform cho mọi tenant hiện có (default-safe — zero behavior change)
- [ ] Catalog accept TenantId≠Empty qua factory silo; direct ctor vẫn tạo platform plan như cũ
- [ ] `AssertNoAssumptions` — docs only ngoài code entities/services/tests

## 5. NON-GOALS

- KHÔNG đổi `BurnForCheckinAsync` ordering (PR7D), KHÔNG đổi `SubscribePlanAsync` (PR7C)
- KHÔNG endpoint/UI nào
- KHÔNG global `PrioritySalesMode` config row — tenant config là đủ (SRS §4.3)
