# TASK CARD PR7B — VIP SILO: tenant plan CRUD API + config fields + SQLite→PG sync

> Status: ✅ DONE — merged develop (PR7A–F `4be414c6`…`97f56694`, docs `494302e5`) + **RV demo PASS 2026-12-27**: full lifecycle mint→opt-in→buy `rv-silo-tuan` 45k→Tingee paid→sub active+ScopedTenantId→check-in burn silo lot (45k→35k, platform untouched)→order→paid→accounting reconcile. Browser RV: CTA shop page→picker 2 nhóm ĐỀ XUẤT→Mua→Tingee checkout 45.000đ live→wallet scopedBalance đúng. Depends: PR7A (entities + resolver đã merge).
> Phạm vi: backend only — ShopERP controllers/services + DataSync path để silo plans + config fields đến được PG (gateway serve buy). KHÔNG UI razor (đó là PR7F), KHÔNG buy-flow changes (PR7C).
>
> **TDD bắt buộc:** viết test trước (controller/service tests), xem fail, mới implement.
> **RV positive-data bắt buộc (T4):** tạo silo plan trên ShopERP → assert row tồn tại trong PG `PriorityPlanCatalogs` với đúng `TenantId=shop` (cùng pipe F20 vừa sửa — phải chứng minh delivery).

---

## 1. CONTEXT ĐÃ AUDIT (không tranh luận lại)

| Fact | Evidence |
|---|---|
| `TenantPriorityConfig` sống ở **ShopERP SQLite**, versioned, owner-editable, sync sang PG replica cho gateway dùng | DataSyncSubscriber + TenantPriorityConfigController |
| `PriorityPlanCatalog` sống ở **PG**, TenantId.Empty, SystemAdmin CRUD qua `/admin/priority-mechanisms` | `PriorityMechanismsAdminController` |
| Sync SQLite→PG hoạt động qua `NatsSyncWorker` outbox → `vanan.shoperp.priority.*` subjects → gateway `DataSyncSubscriber` upsert | F20 investigation 2026-12-26 — pipe vừa được sửa silent-loss |
| `IPriorityMechanismGate` check mechanism per tenant — mechanisms đã có Tenant-scoped precedent (StaffAssistedOnboarding=3, CheckinBooking=4, NfcEntry=5) | `IPriorityMechanismGate.cs` + `PriorityMechanism` enum |

**Design decision:** silo plan source-of-truth ở **PG trực tiếp** (KHÔNG SQLite→sync cho plans). Lý do: catalog là buy-path entity — gateway cần authoritative row ngay lúc customer bấm mua; SQLite→PG replication có lag + đã từng mất event (F20). ShopERP controller gọi **internal endpoint phía gateway** để write PG (pattern `InternalPriorityOnboardingController` — tenant-facing API trong ShopERP forward qua gateway, giống các forward `priority.` hiện có trong ShopERP Controllers).

**Lựa chọn bị loại** (ghi rõ để không tranh luận lại): plans-in-SQLite-sync-PG — replication lag vào money path không chấp nhận được; plan tạo xong customer mua ngay mà replica chưa kịp sync = 404 buy.

## 2. SCOPE — IMPLEMENTATION

### 2.1 Gateway: tenant plan CRUD endpoints (mới — dưới `PriorityMechanismsAdminController` hoặc controller riêng `TenantPriorityPlansController`)

```
GET    /api/tenants/{tenantId}/priority/plans            → list silo plans của tenant (owner)
POST   /api/tenants/{tenantId}/priority/plans            → tạo silo plan (validate cap PR7A + VipSiloEnabled==true)
PATCH  /api/tenants/{tenantId}/priority/plans/{code}     → update giá/name/benefits (audit fields)
POST   /api/tenants/{tenantId}/priority/plans/{code}/deactivate → IsActive=false (không xóa — precedent SRS v2.1)
```

- Auth: tenant owner/staff-manager role (mirror guard của `TenantPriorityConfigController` — đọc role check thật ở đó trước khi viết)
- Gate POST: `IPrioritySalesModeResolver.GetEffectiveModeAsync(tenantId) == Silo` → else `403 silo_not_enabled`
- Response DTO reuse shape SystemAdmin plan DTO + `issuingTenant` field

### 2.2 ShopERP: forward endpoints (mirror forward pattern hiện có)

- `GET/POST/PATCH /api/priority/plans*` trong ShopERP controller → forward gateway `/api/tenants/{ownTenantId}/priority/plans*` với staff JWT — mirror các `forward GET|POST priority.` call sites hiện có trong `5_WebApps/ShopERP/Controllers/`
- Kiểm tra base address + auth-forward helper đang dùng cho priority forwards → reuse

### 2.3 `TenantPriorityConfig` API mở rộng

- `GET/POST /api/tenant-priority-config`: thêm `vipSiloEnabled` + `vipSiloSettlementPercent` vào DTO request/response + `SetVipSilo` call (PR7A method)
- Config vẫn SQLite→PG sync theo pipe hiện có (không đổi — resolver phía PG đọc replica)

## 3. TESTS

- Controller tests: owner tạo plan trong cap → 201 + row TenantId=shop; staff (non-owner) → 403; tenant chưa bật silo → 403 `silo_not_enabled`; giá quá cap → 400
- `TenantPriorityConfigController`: PATCH vipSiloEnabled → version bump + response chứa field
- Service test: `VipSiloSettlementPercent` null → lưu null; ngoài [0,100] → reject

## 4. ACCEPTANCE (RV sau deploy)

- [ ] Trên demo: owner ShopERP bật `vipSiloEnabled` qua API → config PG replica có row mới version+1
- [ ] Tạo silo plan qua ShopERP endpoint → **PG `PriorityPlanCatalogs` có row TenantId=shop ngay** (positive-data assert, không chỉ 201 response)
- [ ] `GET /api/tenants/{id}/priority/plans` trả plan vừa tạo
- [ ] Deactivate → plan biến mất khỏi customer `/plans` (verify qua PR7C filter; tối thiểu IsActive=false trong DB)
- [ ] SystemAdmin `/admin/priority-mechanisms` list vẫn thấy được silo plans (read — tenant column hiện trong admin list)

## 5. NON-GOALS

- KHÔNG razor UI (PR7F) — test bằng API/Swagger
- KHÔNG đổi customer `/plans` response (PR7C) — silo plans tồn tại trong DB là đủ ở task này
- KHÔNG settlement percent enforcement ở đâu khác ngoài validate lưu — settle phase sau dùng
