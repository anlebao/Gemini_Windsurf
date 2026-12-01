# TASK CARD PU4 — LIVE-ONLY DEAL (delta giá trị)

> Status: ⬜ TODO · SRS: FR-PU4 · Audit: M2 · Độc lập (song song PU3)
> Bài toán: khách chỉ bấm link rời TikTok khi có **lý do tức thì** — deal chỉ có trên sân nhà trong lúc live. Hiện không có cơ chế "chỉ mua được khi live".
> Phạm vi: pin-item flag + viewer badge + checkout enforce. KHÔNG build combo/flash-sale engine (Q1: availability only v1).

---

## 1. MỤC TIÊU

Seller ghim món + đánh dấu "Chỉ bán trong live" (tuỳ chọn `LivePrice` nếu khác giá gốc). Khách trên `/live/{id}` thấy badge "⚡ Giá live". Checkout có live-item mà session không còn Live → server reject — KHÔNG tin client.

**KHÔNG làm:** engine voucher phức tạp · scheduled deal · inventory-lock riêng.

## 2. THIẾT KẾ

### 2.1 Data — pinned item snapshot mở rộng

`PinnedItems` hiện là JSON snapshot trong `LivestreamSessionEntity` (≤5). Thêm per-item:

```json
{ "productId": "...", "name": "...", "price": 30000,
  "liveOnly": true, "livePrice": 25000 }
```

- `liveOnly=false` → item ghim bình thường (giữ behavior cũ)
- `livePrice=null` → chỉ availability-only (giá gốc, nhưng chỉ mua được trong live)

### 2.2 API/UI

- Pin API (`LivestreamsController` pin endpoint): request += `liveOnly`, `livePrice?`
- `LiveControl.razor` pin list: checkbox "Chỉ trong live" + input giá live (hiện khi checked)
- KhachLink `/live/{id}` pinned card: `liveOnly` → badge "⚡ CHỈ TRONG LIVE" + hiện `livePrice` gạch giá gốc
- `?live={id}` order page: item live-only hiển thị giá live khi session đang Live

### 2.3 Enforce server-side (FR-PU4.3 — quan trọng nhất)

Gateway `CreateOrder` flow: đơn có `LiveSessionId` → load session → nếu status ≠ Live → **strip/reject các item `liveOnly`** (chốt khi implement: reject toàn đơn với message rõ, hay strip + proceed — đề xuất **reject với message** "deal chỉ còn trong lúc live" để không âm thầm đổi giỏ). `livePrice` cũng phải lấy từ snapshot server-side — KHÔNG tin giá client gửi.

### 2.4 Edge cases

- Session end giữa chừng khi khách đang checkout → reject rõ, khách mua giá thường nếu muốn
- Unpin trong live → item biến mất khỏi trang khách (realtime đã có) + checkout reject
- livePrice > price gốc → reject ở pin API (400)

## 3. FILES TẠO/SỬA

- Sửa: `LivestreamSessionEntity` (snapshot schema — JSON, không cần column mới nếu deserialize dynamic) · `LivestreamDtos.cs` pin request/response · `LivestreamsController` pin endpoint · `LivestreamService.PinAsync` validate livePrice · `CreateOrderCommand`/`CreateOrder` flow enforce · KhachLink `/live/{id}` + order page badge/price · `LiveControl.razor` pin UI
- Tạo: tests `LiveOnlyDealTests` · có thể `PinItem` DTO mạnh-kiểu thay anonymous JSON

## 4. TDD

- T1 Pin với liveOnly+livePrice < price → lưu đúng snapshot
- T2 livePrice ≥ price → 400
- T3 Checkout liveOnly-item + session Live → đơn OK, giá = livePrice (server-side)
- T4 Cùng đơn + session Ended → reject với message live-only
- T5 Client gửi giá giả (tamper livePrice) → server dùng snapshot, không tin client
- T6 Session khác tenant → không áp được live-item (cross-tenant guard)

## 5. ACCEPTANCE CRITERIA

- [ ] AC1 Seller pin món live-only + giá live → khách thấy badge + giá live trên `/live/{id}`
- [ ] AC2 Checkout trong live → đơn đúng giá live + `[Live: {id}]`
- [ ] AC3 Sau khi end live → mua item đó bị reject rõ ràng
- [ ] AC4 T6 cross-tenant + T5 tamper-price pass
- [ ] AC5 T1-T6 pass

## 6. RV

- Pilot live thật: pin 1 món live-only → khách guest đặt → đơn đúng giá; end live → đặt lại bị reject.
