# TASK CARD VS1 — ORDER.SLOTCODE FIRST-CLASS + VENUETYPE LABELS (P1)

> Status: ⬜ READY TO IMPLEMENT — Gate 5 Domain đã duyệt 2026-12-15 (`Order.SlotCode`, `VenueType` setting). Branch `feature/venue-slots` (worktree `Gemini_Windsurf-venue-slots`).
> Phạm vi: Domain additive (nullable) + EF config + migration ×2 + command/outbox/subscriber + POS/checkout producers + Kitchen reader + VenueType terminology. UI Platform only.
>
> **Quyết định đã chốt (không tranh luận lại):**
> - **D1: `Order.SlotCode` là string free-form** (nullable, max 32, trim + uppercase). KHÔNG FK vào VenueSlot (VS2 mới có entity — slot code phải chấp nhận giá trị chưa đăng ký, QR `?table=` cũ vẫn hợp lệ).
> - **D2: `VenueType` nằm trong `ShopFeatureSettings`** — tenant tự chỉnh ở `/settings`, KHÔNG instance-level, KHÔNG suy ra từ IndustrySector/TenantType/BusinessType (3 enum đó là chiều pháp lý/thuế).
> - **D3: Convention `[Bàn số: X]` trong CustomerNotes GIỮ NGUYÊN cho đơn cũ** — `ExtractTableNumber` thành fallback, đơn mới dùng SlotCode. Không dual-write (checkout ngừng ghép vào notes khi SlotCode đã chạy).
> - **D4: Additive-only.** Không đụng AccountingEntry, không đổi cột cũ, không backfill.

## 1. DOMAIN (1_Shared/Domain.cs)
- `public enum VenueType { Generic=0, Restaurant=1, Cafe=2, Bar=3, Karaoke=4, NailSalon=5, BarberShop=6 }`
- `Order.SlotCode` — `string?` nullable + `SetSlotCode(string?)`: trim, uppercase, max 32, null/empty → null.
- `ShopFeatureSettingsEntity.VenueType` — `VenueType` enum (default Generic), + setter `SetVenueType(VenueType)`.

## 2. EF CONFIG + MIGRATION ×2 (schema-parity guard sẽ bắt)
- `3_CoreHub/Infrastructure/Configurations/OrderConfiguration.cs` + config Order phía ShopERPDbContext: `SlotCode` HasMaxLength(32).
- `ShopFeatureSettings` config cả 2 context: `VenueType` (int).
- Migration PG (VanAnDbContext) + SQLite (ShopERPDbContext) — pure AddColumn, verify SQL script cả 2 provider (precedent: takeaway W0-1 viết tay SQLite migration do EF drift).

## 3. ĐƯỜNG TRUYỀN
- `CreateOrderCommand.SlotCode` (string?) → `OrderService.CreateOrderFromCommandAsync` → `order.SetSlotCode()`.
- Outbox payload `OrderCreated` + `SlotCode = createdOrder.SlotCode` → `OrderSyncSubscriber` `TryGetProperty("SlotCode")` → `SetSlotCode` (defensive parse — precedent OutletId).
- **Checkout chain:** `Checkout.razor` hiện ghép `[Bàn số: X]` vào notes → thêm `SlotCode` vào checkout request DTO → Gateway `PublicOrdersController` → command.SlotCode. Ngừng ghép notes khi DINEIN+table (kitchen vẫn parse notes cho đơn cũ).
- **POS `Create.razor:517`:** xóa `CustomerAddress = $"Bàn: {tableNumber}"` → `SlotCode = tableNumber`. FIX BUG hiện tại: đơn POS có số bàn nhưng kitchen không hiển thị (POS ghi "Bàn:" vào Address, kitchen parse "[Bàn số:" từ Notes).
- **Kitchen `Display.razor`:** `TableNumber = o.SlotCode ?? ExtractTableNumber(o.CustomerNotes)` — fallback đơn cũ.

## 4. VENUETYPE TERMINOLOGY
- `VenueTerminology` static class (1_Shared): `Get(VenueType)` → record `{ SlotNoun, PrepAreaLabel }`:
  | VenueType | SlotNoun | PrepAreaLabel |
  |---|---|---|
  | Generic/Restaurant | Bàn | Bếp |
  | Cafe/Bar | Bàn | Phòng pha chế |
  | Karaoke | Phòng | Phòng pha chế |
  | NailSalon/BarberShop | Ghế | Quầy làm việc |
- Áp dụng: POS `Create.razor` label "Số bàn" → "Số {SlotNoun}" · `OrderQr.razor` "In QR bàn" · `TakeawayStoreLayout` "Tại bàn" · kitchen badge "🪑 Tại {SlotNoun}" + page title "Bếp" → PrepAreaLabel · `ShopFeatures.razor` label flag `QR_TableNumber_Enabled` → "Số {SlotNoun} trong mã QR".
- `ShopFeatureSettingsDto.VenueType` — mapping 3 chỗ (entity→DTO, DTO→entity save, admin UI) như precedent Takeaway_Mode_Enabled.
- Admin `ShopFeatures.razor`: dropdown VenueType (default Generic).

## 5. TESTS — TDD
| # | Test |
|---|---|
| T1 | `SetSlotCode` trim/uppercase/max-32/null→null; >32 → ArgumentException |
| T2 | OrderService maps `command.SlotCode` → `order.SlotCode` |
| T3 | Outbox payload chứa SlotCode; OrderSyncSubscriber parse → SQLite order có SlotCode (integration, pattern OutletId test) |
| T4 | VenueTerminology.Get cho 7 loại → đúng SlotNoun/PrepAreaLabel |
| T5 | bUnit POS: VenueType=Karaoke → label "Số Phòng"; slot nhập → command.SlotCode (không còn CustomerAddress) |
| T6 | bUnit Kitchen: order có SlotCode → badge "Tại {SlotNoun}"; order cũ chỉ có notes → fallback đúng |
| T7 | Settings save/load VenueType round-trip cả 2 context |
| T8 | `SharedSchemaParityTests` PASS (auto — đụng Domain/DbContext) |

## 6. E2E (Gate 4) + RV
- Spec `venue-slot.spec.ts`: POS tạo đơn bàn 5 → kitchen badge "Bàn 5" · checkout QR `?table=7` → order.SlotCode=7 · đổi VenueType → label đổi.
- RV prod: POS order + kitchen hiển thị; QR bàn end-to-end; VenueType persist sau save.

## 7. ACCEPTANCE
- [ ] Đơn POS/checkout đều có `Order.SlotCode`; kitchen badge đúng cả đơn cũ (fallback notes)
- [ ] Đổi VenueType → label bàn/phòng/ghế + bếp/phòng pha chế đổi đúng 5 điểm hiển thị
- [ ] Migration ×2 additive, `SharedSchemaParityTests` + guard-check PASS
- [ ] Không regression: checkout anonymous (SlotCode=null) vẫn tạo đơn được
