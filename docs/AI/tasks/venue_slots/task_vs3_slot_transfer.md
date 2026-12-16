# TASK CARD VS3 — ĐỔI BÀN (SLOT TRANSFER) + LINK FIX

> Status: ✅ IMPLEMENTED — tests 21/21 `VenueSlotServiceTests` PASS · builds ShopERP+Gateway sạch · E2E + RV pending sau merge/deploy.
> Phạm vi: bulk-move + per-order move trên `/pos/tables` + PG sync event + menu link `/settings/slots`. Không đụng Domain (Gate 5 không cần — `Order.SetSlotCode` đã có từ VS1).
>
> **Quyết định đã chốt:**
> - **D-VS3-1: Move = update `Order.SlotCode`** — board derive nên status tự đổi, không cần bảng/session riêng. "Khách đổi bàn kéo theo order" = chuyển TẤT CẢ đơn đang mở của slot.
> - **D-VS3-2: Chỉ chuyển đơn MỞ** (Status ∉ {Completed, Cancelled}) — đơn đã đóng giữ lịch sử slot cũ.
> - **D-VS3-3: UX trên `/pos/tables`** — slot đang dùng → nút "Đổi chỗ" → panel: danh sách đơn mở + input đích (datalist slot đã đăng ký, free-text được per D1) + "Chuyển tất cả" + per-order "→".
> - **D-VS3-4: PG sync qua outbox** — mỗi đơn enqueue `OrderSlotChanged` {orderId, tenantId, slotCode, fromSlotCode} → `vanan.shoperp.order.slot.changed` → `DataSyncSubscriber.SyncOrderSlotAsync` cập nhật PG. Pattern giống `OrderStatusChanged` (OrderWorkflowService → DataSyncSubscriber.SyncOrderStatusAsync).
> - **D-VS3-5: Target free-form được** — chuyển sang code chưa đăng ký hợp lệ (rơi vào nhóm "Chưa gán"), không bắt buộc slot tồn tại.

## 1. SERVICE (VenueSlotService)
- `GetSlotOrdersAsync(code)` → đơn mở của slot (Id/Total/PaymentStatus/CreatedAt)
- `MoveSlotOrdersAsync(from, to)` → số đơn đã chuyển; transaction: SetSlotCode từng đơn + EnqueueAsync per order + 1 SaveChanges
- `MoveOrderAsync(orderId, to)` → KeyNotFound (không thấy/sai tenant) · InvalidOperation (đơn đã đóng)
- `IOutboxRepository?` optional inject — thiếu → log warning, vẫn move local (PG drift rõ trong log)

## 2. GATEWAY (DataSyncSubscriber)
- case `"order.slot.changed"`/`"orderslotchanged"` → `SyncOrderSlotAsync`: set tenant từ payload → load order → SetSlotCode → SaveChanges (idempotent — cùng code → skip)

## 3. UI (board + menu)
- `/pos/tables`: slot-card occupied → toggle panel đổi chỗ (order rows + target datalist + Chuyển tất cả/→); panel auto-refresh + auto-đóng khi hết đơn
- Menu: "Chỗ ngồi (bàn/phòng)" → `/settings/slots` trong nhóm "Cấu hình & thiết lập" (Owner)

## 4. TESTS
| # | Test |
|---|---|
| T1 | MoveOrder open → SlotCode đổi + outbox OrderSlotChanged đúng payload + board derive đổi |
| T2 | MoveOrder completed → InvalidOperation; tenant khác → KeyNotFound |
| T3 | MoveSlotOrders bulk → chỉ đơn mở đi; completed giữ code cũ; outbox per-order |
| T4 | Move sang code chưa đăng ký → được, rơi nhóm "Chưa gán" |
| T5 | target rỗng → ArgumentException |

## 5. E2E / RV (sau merge+deploy)
- Board: đơn B1 → Đổi chỗ → B3 → đơn đi theo + outbox → PG `orders.SlotCode` đổi (check DB/API).
- bUnit board panel — optional, cover bằng service tests T1-T5.

## 6. ACCEPTANCE
- [ ] Khách đổi bàn: 1 thao tác trên board → toàn bộ đơn mở theo sang slot mới, kitchen badge + board đổi ngay
- [ ] Đơn lẻ chuyển được riêng; đơn đã đóng không đổi
- [ ] PG replica cập nhật qua OrderSlotChanged (không drift)
- [ ] `/settings/slots` có link trong menu Cấu hình & thiết lập
