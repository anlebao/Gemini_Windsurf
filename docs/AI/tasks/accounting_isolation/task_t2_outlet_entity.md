# TASK T2 — OUTLET ENTITY + ORDER.OUTLETID (Gate 5)

> **Status:** ✅ CODE DONE 2026-12-02 (`3bc5c3dc` — chưa deploy) — Gate 5 approved · build 0 err · tests 9/9 outlet + full suite 3301/3301 · guard PASSED · migrations PG+SQLite tạo sẵn, apply khi deploy

> **Acceptance verify:** [x] Outlet single-identity (không VO — pattern AssistantLink) [x] `Order.OutletId` nullable, migrations clean đúng 3 thay đổi [x] regression order creation: pass-through chỉ khi command có giá trị, mặc định null [x] không UI nào bị buộc chọn outlet [x] guard + build + Core.Tests PASS
> **Ops note:** migration apply tự động khi deploy qua `MigrateAsync` (Program.cs) — không cần manual step. CD + RV chạy ở lần deploy kế.
> Master plan: `docs/AI/plans/track-a-accounting-isolation-master-plan.md` · Spec: `docs/design/cell-based-regional-scale.md` v1.8 §16.10 (minimal Outlet spec)
> Độc lập T1 — song song được. Gate 5: Domain entity mới → cần approve trước khi implement

## MỤC TIÊU
Tạo minimal `Outlet` entity + `Order.OutletId` snapshot — prerequisite cho báo cáo thuế đa-tỉnh (§16.4). Minimal = KHÔNG multi-outlet inventory/catalog/POS/quyền staff — những thứ đó deferred tường minh.

## SCOPE — SPEC §16.10
1. **Entity `Outlet`** trong `1_Shared/Domain.cs` (tenant-owned):
   - Fields tối thiểu: `Name` · `ProvinceCode` · `Address` · `IsActive`
   - Single-identity pattern (HARD STOP): constructor sync `Id`, EF config Ignore business key VO nếu có — theo audit checklist trong governance
2. **`Order.OutletId : Guid?`** — snapshot lúc order creation:
   - `null` ≡ single-outlet tenant (backward compatible — KHÔNG backfill)
   - Tenant nào chưa có Outlet nào → null hết, zero behavior change
3. **EF migration** PG Gateway (`Order.OutletId` nullable column + `Outlets` table)
4. **Catalog/inventory:** share theo tenant (KHÔNG per-outlet) — ghi rõ trong entity comment/doc
5. **Tax reporting readiness:** `Order.OutletId` → `Outlet.ProvinceCode` join được cho báo cáo §16.4

## EXPLICIT NON-SCOPE (deferred — ghi vào để chống scope creep)
- UI chọn outlet ở POS/checkout
- Multi-outlet inventory/catalog
- Staff permission per outlet
- Kitchen routing per outlet
- Backfill orders cũ
- Outlet management UI (CRUD) — có thể thêm sau nhưng không bắt buộc T2

## FILES DỰ KIẾN
- `1_Shared/Domain.cs` — Outlet entity + Order.OutletId property
- `3_CoreHub/Infrastructure/Configurations/` — OutletConfiguration + OrderConfiguration update
- `3_CoreHub/Infrastructure/Migrations/` — migration mới (PG)
- Order creation path: `OrderService.CreateOrderAsync` — capture OutletId nếu request có (nullable pass-through, không force)
- Tests: entity construction + EF mapping + migration apply + regression order creation

## ACCEPTANCE
- [ ] Outlet entity đúng single-identity checklist (constructor sync · Ignore VO · không LINQ by VO)
- [ ] `Order.OutletId` nullable, migration apply sạch trên PG dev
- [ ] Order creation không đổi behavior khi OutletId null (regression test)
- [ ] Không UI nào bị buộc phải chọn outlet
- [ ] guard-check + build + Core.Tests PASS
- [ ] Commit local-only (docs) / normal flow (code — khi được approve implement)

## QUYẾT ĐỊNH
| Q | Vấn đề | Quyết định |
|---|---|---|
| Q1 | OutletId có bắt buộc khi tenant có nhiều outlet? | ❌ Không — nullable mãi, null nghĩa "không xác định/mặc định"; tax report group null vào "chưa phân bổ" |
| Q2 | Có cần `OutletId` trên entities khác (StockMovement, Payment)? | ❌ Deferred — Order là đủ cho tax reporting prerequisite; các entity khác thêm sau khi có nhu cầu thật |
| Q3 | ProvinceCode format? | Theo mã tỉnh TCTN/ Thuế VN (2 chữ số) — validate ở application layer, không constraint DB |
