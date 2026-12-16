# TASK CARD VS2 — VENUESLOT REGISTRY + STATUS BOARD + VIP TIER (P2)

> Status: 🟦 IMPLEMENTING — entity + EF config + SQLite migration (`AddVenueSlots`) + `VenueSlotService` + UI (admin `/settings/slots`, board `/pos/tables`, POS/OrderQr picker, kitchen label map, menu item) DONE · 13/13 `VenueSlotServiceTests` PASS. Còn: bUnit board tests (T6) + E2E + RV. Gate 5 `VenueSlot` đã duyệt 2026-12-15.
> Phạm vi: entity `VenueSlot` (SQLite-only ShopERP) + service CRUD + status derivation + admin CRUD page + status board + POS slot picker + OrderQr picker.
>
> **Quyết định đã chốt:**
> - **D1: `VenueSlot` SQLite-only ở ShopERP** — edge-local operational state, KHÔNG lên PG (precedent: `PickupCodeStoreService`, `StaffPushSubscription`). Gateway không cần biết registry — SlotCode free-form đã chốt ở VS1.
> - **D2: Trạng thái DERIVE, không lưu.** Trống/Đang dùng/Chưa TT tính từ `Order.SlotCode` + `Order.Status` + `Order.PaymentStatus` — zero lifecycle hook, zero stale-state bug.
> - **D3: `Tier` (Normal|VIP) chỉ là attribute + display.** Phụ thu VIP vào bill → DEFER (scope khác).
> - **D4: P3 deferred** — sơ đồ bàn drag-drop, gộp/tách bàn, split bill, karaoke tính giờ (metered session = product khác). Nail/barber: module Booking đã có resource pattern — không duplicate track.

## 1. DOMAIN (1_Shared/Domain.cs)
```
VenueSlot : BaseEntity
  VenueSlotId (VO — Ignore, ctor sync Id — Single-Identity checklist)
  Code        string, required, max 16, upper — unique (TenantId, Code) kèm !IsDeleted
  Label       string? — tên hiển thị ("Bàn sân thượng 1"), fallback = Code
  Tier        enum VenueSlotTier { Normal=0, VIP=1 }
  SortOrder   int = 0
  IsActive    bool = true — slot tạm đóng (hỏng/quét dọn) vẫn giữ code
  Methods: Create(tenantId, code, label?, tier, sortOrder), Update(label?, tier, sortOrder), Deactivate/Activate
```
- Soft-delete qua `BaseEntity.IsDeleted` (đã có query filter convention) — đơn cũ giữ SlotCode vẫn tra được.

## 2. EF + MIGRATION (SQLite only)
- `ShopERPDbContext`: DbSet + config — unique index `(TenantId, Code)` filtered IsDeleted=0 · index `(TenantId, IsActive, SortOrder)`.
- Migration SQLite AddTable. PG KHÔNG có bảng này → check `SharedSchemaParityTests` có cho phép entity SQLite-only (precedent: PickupCode store / StaffPushSubscription) — nếu guard đòi Ignore phía PG thì `modelBuilder.Ignore<VenueSlot>()` ở VanAnDbContext.

## 3. SERVICE
- `IVenueSlotService` (ShopERP in-proc):
  - `ListAsync(tenantId)` — active slots, order SortOrder→Code
  - `CreateAsync/UpdateAsync/SetActiveAsync` — validate Code unique (race: unique index + catch → friendly error)
  - `GetStatusBoardAsync(tenantId)` → `VenueSlotStatusDto { Slot, IsOccupied, OpenOrderCount, OpenOrderTotal, HasUnpaidOrder, OldestOpenOrderAt }`
  - Derivation: `Orders.Where(o => o.SlotCode != null && open-status).GroupBy(o.SlotCode)` — open = Status ∉ {Completed, Cancelled} (dùng whitelist OrderStatusId hiện có); `HasUnpaidOrder = PaymentStatus != "Paid"`.
  - SlotCode không match slot nào (free-text chưa đăng ký) → nhóm "Chưa gán slot" trên board — KHÔNG drop.

## 4. UI (UI Platform components)
- **Admin `/settings/slots`** (hoặc mục trong ShopFeatures): VanAnDataGrid CRUD — Code/Label/Tier/SortOrder/Active. Slot đang có đơn mở → cho Deactivate nhưng cảnh báo.
- **Status board `/pos/tables`**: grid card mỗi slot — `B1 · VIP ★` · Trống (xanh) / Đang dùng: `2 đơn · 150k · Chưa TT · 25 phút`. Click slot → order list của slot đó (link `/orders`). NavMenu item sau POS.
- **POS `Create.razor`:** input "Số bàn" → dropdown `ListAsync` (hiển thị `B1 — đang dùng` nhưng vẫn chọn được — đơn thêm vào bàn đang ngồi là use-case hợp lệ) + giữ free-text cho slot chưa đăng ký.
- **`OrderQr.razor`:** ô nhập table free-text → slot picker; URL `?mode=dinein&table=CODE` GIỮ NGUYÊN → QR cũ in rồi vẫn hoạt động.
- **Kitchen badge:** hiển thị `slot.Label ?? SlotCode` (lookup map từ ListAsync, fail-open → SlotCode).

## 5. TESTS — TDD
| # | Test |
|---|---|
| T1 | VenueSlot.Create: Code required/normalize/unique-per-tenant (duplicate → throw); IsDeleted cho phép reuse Code |
| T2 | Tier/SortOrder persist; Deactivate → slot ẩn khỏi picker, board vẫn show nếu có đơn mở |
| T3 | `GetStatusBoardAsync`: slot có đơn mở unpaid → Occupied+Unpaid+total+elapsed; đơn Paid → occupied không unpaid; đơn Completed → Trống |
| T4 | SlotCode không match registry → nhóm "Chưa gán slot" |
| T5 | Isolation: slot/đơn tenant A không lộ sang tenant B |
| T6 | bUnit: board render badge đúng 3 trạng thái; POS picker list active + free-text; OrderQr picker sinh URL đúng format cũ |

## 6. E2E (Gate 4) + RV
- `venue-slots.spec.ts`: tạo slot B1 VIP → POS đơn bàn B1 → board B1 "Đang dùng · Chưa TT" → thanh toán → badge TT → hoàn tất đơn → Trống.
- RV prod: full round-trip + QR in từ picker quét ra `?table=B1` → order.SlotCode=B1 → board occupied.

## 7. ACCEPTANCE
- [ ] CRUD slot + unique code per tenant + VIP tier + sort
- [ ] Board hiển thị Trống/Đang dùng/Chưa TT/tổng tiền/elapsed — derive đúng, không cần hook payment
- [ ] POS/OrderQr dùng picker; free-text vẫn được; QR cũ không hỏng
- [ ] Kitchen badge hiển thị Label slot
- [ ] Tests T1–T6 PASS · build PASS · guard-check PASS · E2E PASS
