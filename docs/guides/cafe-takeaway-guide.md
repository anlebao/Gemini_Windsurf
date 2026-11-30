# ☕ Cafe Take-Away — Hướng dẫn vận hành

> **Dành cho:** chủ quán & nhân viên quầy (seller), khách mua mang đi (buyer)
> **Spec:** `docs/specs/SRS_Cafe_Takeaway_Layout_v1.0.md` · **Pilot:** An Tâm (`/store/an-tam/order`)
> Cập nhật: 2026-12-01 · Trạng thái: pilot-ready

---

## 📑 MỤC LỤC

1. [Bật/tắt tính năng (feature flag)](#1-bậttắt-tính-năng)
2. [Lối vào cho khách — QR quầy & kênh phân phối](#2-lối-vào-cho-khách)
3. [Luồng khách mua mang đi (buyer)](#3-luồng-khách-mua-mang-đi)
4. [Luồng bán hàng tại quầy (seller)](#4-luồng-bán-hàng-tại-quầy)
5. [Cài đặt board (âm thanh + rush-hour)](#5-cài-đặt-board)
6. [Preference Memory — khách quen](#6-preference-memory)
7. [In bill & đối chiếu mã](#7-in-bill--đối-chiếu-mã)
8. [Sự cố thường gặp](#8-sự-cố-thường-gặp)

---

## 1. Bật/tắt tính năng

Takeaway storefront là **trang riêng** `/store/{slug}/order` — không đụng vào trang
cửa hàng cổ điển. 1 tenant có thể dùng cả 2 luồng song song (multi-storefront).

| Bước | Thao tác |
|---|---|
| 1 | Vào **ShopERP → `/settings/shop-features`** |
| 2 | Bật flag **"Trang cửa hàng ưu tiên đặt nhanh"** (`Takeaway_Mode_Enabled`) |
| 3 | Trang `/store/{slug}/order` mở được ngay — không cần restart |
| Tắt | Tắt flag → trang `/order` tự redirect về `/store/{slug}` cổ điển |

---

## 2. Lối vào cho khách

Khách **không cần gõ URL** — dùng 1 trong các lối vào sau:

### 2.1 QR quầy "Quét đặt ngay" (khuyến nghị chính)

- Vào **ShopERP → Sitemap → "🥤 QR đặt hàng nhanh"** (`/settings/order-qr`)
- Trang hiện QR trỏ thẳng `/store/{slug}/order` + nút **"🖨️ In standee quầy"** (khổ A5, tự mở hộp in)
- Đặt standee trước quầy → khách quét → đặt → nhận mã lấy đồ. **Không cần cài app, không cần đăng nhập**
- Phần **"QR theo bàn"**: nhập số bàn → in QR riêng từng bàn — khách ngồi tại bàn quét đặt, đơn tự gắn số bàn (dine-in)

### 2.2 Kênh phân phối online (không cần cài gì thêm)

Cùng 1 link `/store/{slug}/order` đặt ở nơi khách hay tìm quán:

| Kênh | Cách đặt link |
|---|---|
| **Zalo OA / nhóm Zalo** của quán | Pin tin nhắn chứa link đặt nhanh |
| **Google Business Profile** | Mục "Liên kết đặt hàng" (Order link) |
| **Facebook page** | Nút CTA "Order Now" / "Đặt hàng" |
| **Bio TikTok/Instagram** | Link bio duy nhất |

Sao chép link sẵn ở trang `/settings/order-qr` (nút "📋 Sao chép link").

### 2.3 Khách quen — trong app KhachLink

**Profile → "Cửa hàng của tôi"** → mỗi quán có nút **"🥡 Đặt nhanh"** → thẳng trang đặt.
Ghép "Đặt lại như cũ" + preference memory = **2 chạm đặt đơn** cho khách quen.

---

## 3. Luồng khách mua mang đi

### 3.1 Đặt đơn — mục tiêu ≤ 3 chạm

```
Chạm 1: chọn món trên menu (hoặc chạm thẳng nút "+")
Chạm 2: QuickSheet mở → chọn size/đường/đá/topping → bấm "Thêm — {giá}đ"
Chạm 3: bấm "ĐẶT" trên bottom bar → checkout → xác nhận
```

- **Header** gọn: chỉ có tên quán + switcher "🥡 Mang đi / 🪑 Tại bàn"
- **Menu xếp hàng ngang theo category** — chip danh mục phía trên, scroll ngang
- **"Đặt lại như cũ"**: khách quen (đơn completed ≤30 ngày) thấy card đề xuất → 1 chạm đổ lại giỏ
- **QuickSheet** có nhớ lần trước (xem §5)

### 3.2 Checkout fast-mode (giỏ TAKEAWAY từ trang `/order`)

Khi giỏ đến từ storefront đặt nhanh (loại đơn **Mang đi** sẵn), checkout **rút gọn** —
cùng 1 trang, 1 pipeline thanh toán chung, chỉ khác cách hiển thị:

- **Hình thức khóa** "🥡 Mang về — lấy tại quầy" (có link "Đổi hình thức" mở lại đầy đủ)
- **Lấy đơn lúc:** `⚡ Lấy ngay` / `15 phút` / `30 phút` / `🕐 Hẹn giờ`
- **Tên gọi đơn** (không bắt buộc, tự điền từ họ tên) — quầy dùng để gọi khách
- **Ẩn họ tên + SĐT** — không bắt buộc; link "+ Thêm tên / SĐT" mở tùy chọn
- **Thanh toán mặc định "💵 Trả tại quầy"** — nút "Đặt nhanh — trả tại quầy";
  chọn "Chuyển khoản (VietQR)" thì tên/SĐT hiện lại vì cần đối soát

Checkout cổ điển (giỏ Tại quán / Giao hàng từ trang `/store/{slug}`) **không đổi** —
vẫn đầy đủ các bước như trước.

### 3.3 Pickup Ticket — sau khi đặt xong

Trang tracking `/order-tracking/{id}` hiện:

- **Mã lấy đồ** font 72px (ví dụ `A012`) — đọc được từ xa
- **QR đối chiếu** — nhân viên quét thay vì gõ mã
- **ETA** — "⏱ Dự kiến xong sau khoảng N phút" (bếp chọn trên board)
- Timeline trạng thái đơn

---

## 4. Luồng bán hàng tại quầy

Mở **ShopERP → Kitchen Display** (`/kitchen/display`).

### 4.1 Board 3 lane

| Lane | Đơn | Nút 1-chạm |
|---|---|---|
| **Mới** | đơn vừa đặt | `5'` `10'` `15'` (nhận + gửi ETA) hoặc `⏳ Tiếp nhận` |
| **Đang làm** | đã nhận | `✅ Xong` |
| **Sẵn sàng** | chờ khách lấy | `📦 Đã giao` |

- Mỗi card hiện: badge loại đơn (🥡/🪑), mã lấy đồ, món + ghi chú món, màu **aging**
  (xanh → vàng → đỏ theo phút chờ)
- **🔎 Đối chiếu**: nhập mã lấy đồ góc trên → card tương ứng nhấp nháy

### 4.2 Nút `[5' 10' 15']` — ETA cho khách

Bấm một trong 3 nút = **nhận đơn + gửi ETA** về ticket của khách luôn (không cần
bấm 2 lần). Giờ cao điểm thì ETA tự cộng thêm (xem §4.2).

### 4.3 Đọc đơn bằng giọng nói

Nút `🔊 Đọc đơn` trên card — đọc tên món + ghi chú + số bàn ra loa (không phải
nhìn màn hình khi tay bận).

---

## 5. Cài đặt board

Bấm nút **🔔** trên header board → panel cài đặt (lưu theo **thiết bị** —
mỗi máy tính bảng quầy/bếp tự config riêng).

### 5.1 Âm thanh đơn mới

| Setting | Ý nghĩa |
|---|---|
| **Chuông đơn mới** | Bật/tắt chuông khi có đơn mới vào lane "Mới" |
| **Âm lượng** | 0–100% |
| **Lặp lại** | `Không lặp` / `Lặp 3 lần` / `Lặp đến khi xử lý` — lặp ngừng khi nhận đơn |

Đơn mới còn hiện badge **🔔 MỚI** nhấp nháy trên card — tắt khi có thao tác.

### 5.2 Rush-hour (giờ cao điểm)

| Setting | Mặc định | Ý nghĩa |
|---|---|---|
| **Rush khi ≥ đơn** | 5 | Queue lane "Mới" vượt ngưỡng → vào chế độ rush |
| **ETA cộng thêm (phút)** | 5 | Trong rush, mọi ETA gửi khách tự +N phút |

Khi rush bật:
- Header hiện **🔥 Rush hour — N đơn chờ · ETA +M'**
- Board **compact** (card thu nhỏ, nhìn được nhiều đơn hơn)
- Mỗi card lane "Mới" hiện nhãn **🔥 +M'** cạnh nút chọn phút
- Aging/màu card tính theo ETA đã pad → không đổi đỏ sớm sai

Rush tự **tắt** khi queue xuống lại ngưỡng.

---

## 6. Preference Memory — khách quen

Hệ thống nhớ ghi chú món của khách quen **theo device** (không cần đăng nhập).

### 6.1 Phía khách (buyer)

- QuickSheet hiện chip **"♥ Lần trước: {ghi chú}"** → bấm **Dùng lại** để điền lại
- Chỉ hiện khi đúng món đó có ghi chú lần trước; không hiện nếu đã gõ note mới

### 6.2 Phía quầy (seller)

Card đơn của khách quen (đã có ≥2 đơn) hiện banner hồng:

```
♥ KHÁCH QUEN · đơn #12
⚠ Cà phê sữa — lần trước: ít đường, thêm đá    [ĐÚNG — copy note]
```

- Bấm **ĐÚNG — copy note** → ghi chú chép vào món đơn hiện tại (vòng lặp tự học)
- Badge `đơn #N` = số đơn khách đã đặt tại quán

> ⚠️ Quyền riêng tư: memory gắn `customer_device_id` + `customer_id` — đơn
> anonymous không bị lẫn giữa các khách.

---

## 7. In bill & đối chiếu mã

### 7.1 Bill cho đơn TAKEAWAY

`Orders → In bill` — đơn mang đi in thêm khung nét đứt **giữa thông tin đơn và
danh sách món**:

```
━━━━━━━━━━━━━━━━━━
 ĐƠN MANG ĐI — MÃ LẤY ĐỒ
        A 0 1 2
━━━━━━━━━━━━━━━━━━
```

Bill dine-in/đơn cũ không có khung này (không ảnh hưởng format cũ).

### 7.2 Đối chiếu khi giao

2 cách, cùng trên board:

1. **Nhập mã**: gõ `A012` vào ô 🔎 → card nhấp nháy
2. **Quét QR**: khách đưa ticket, quét QR trên màn hình khách (nếu có máy quét)

Sau khi đúng mã → bấm `📦 Đã giao` → đơn về completed.

---

## 8. Sự cố thường gặp

| Triệu chứng | Nguyên nhân | Xử lý |
|---|---|---|
| Trang `/order` redirect về trang cổ điển | Flag tắt | Bật lại tại `/settings/shop-features` |
| Menu trống | Sản phẩm chưa active | Kiểm tra Products trong ShopERP |
| Không nghe chuông đơn mới | Panel 🔔 → "Chuông đơn mới" tắt, hoặc tab bị muted | Bật setting + thử nút `▶ Thử` |
| ETA khách nhận cao hơn nút bấm | Đang rush — pad tự cộng | Kiểm tra badge 🔥 trên header |
| Không thấy banner "KHÁCH QUEN" | Khách mới (≤1 đơn) hoặc đơn anonymous khác device | Đúng thiết kế — memory theo device |
| Board tự mất kết nối | SignalR rớt | Hiện "⚠️ Đang kết nối lại..." — tự reconnect; không thì bấm 🔄 |
| In bill không có mã lấy đồ | Đơn DINEIN hoặc đơn cũ trước khi có pickup code | Chỉ đơn TAKEAWAY có mã |

---

## Phụ lục — tham chiếu kỹ thuật

| Thành phần | Vị trí |
|---|---|
| Buyer storefront | `KhachLink/Pages/TakeawayStore.razor` + `Components/Takeaway/` |
| Pickup ticket | `KhachLink/Pages/OrderTracking.razor` |
| Seller board | `ShopERP/Components/Pages/Kitchen/Display.razor` |
| Âm thanh/rush settings | `ShopERP/wwwroot/js/kitchen-sound.js` (localStorage) |
| ETA sync | Outbox `OrderEtaSet` → NATS → `PickupCodeRecords.EtaMinutes` (Gateway PG) |
| Bill | `ShopERP/Components/Pages/Orders/PrintBill.razor` |
| Preference memory | `ShopERP/Services/CustomerPreferenceService.cs` |
| E2E specs | `6_Testing/e2e-tests/takeaway-*.spec.ts` |
