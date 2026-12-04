# Hướng dẫn sử dụng — Khách tại quầy (Customer Context)

> Tính năng giúp nhân viên quầy **nhận biết khách quen**: cách gọi tên, số lần đến,
> gu món, những món khách **không dùng**, và các sự cố trước đây — ngay khi khách bước vào.
>
> Áp dụng: ShopERP (nhân viên quầy, thu ngân, chủ shop). Version: 1.0 — 2026-12-03.

---

## 1. Mở trang

**Menu:** Vận hành → **Khách tại quầy**
**Hoặc URL:** `https://app2.khachvip.online/counter/customer-context`

Trang có 2 lối tra khách:

| Ô | Dùng khi |
|---|---|
| **Tìm tên** | Khách đã từng được lưu cách gọi (tên/nickname) |
| **Tra biển số** | Xe khách đã từng gửi ở bãi giữ xe của shop |

---

## 2. Đọc thẻ thông tin (card)

Sau khi chọn khách (hoặc tra biển số), card hiện theo thứ tự ưu tiên — đọc từ trên xuống:

| Khu vực | Ý nghĩa |
|---|---|
| **KHÔNG DÙNG** (khung đỏ) | Món/thành phần khách từng yêu cầu **không cho** (vd: không đường, không hành). Luôn nằm trên cùng, cần đọc trước khi gợi ý. |
| **Cách gọi** | Ví dụ "Anh Hùng". Chỉ hiện khi đã được nhân viên xác nhận — hệ thống **không đoán giới tính** từ tên. |
| **XE QUEN + Lần thứ N** | Số lần xe này đã ghé (tính từ ngày bật tính năng). Biển số chỉ là **bí danh** — không hiển thị như tên khách. |
| **Nhãn gu** | `Đã xác nhận` (nhân viên duyệt, dùng tối đa 6 tháng) và `Đề xuất gu — cần xác nhận` (hệ thống gợi từ ≥3 lần đặt giống nhau — chờ duyệt). |
| **Gợi ý** | Ví dụ "như lần trước: trà đào ít đường" hoặc "hợp gu: ít ngọt (đã đúng 4 lần)". Mỗi gợi ý **luôn kèm lý do** — không có lý do thì không hiện. |
| **Đơn gần nhất** | 5 đơn mới nhất kèm món và ghi chú. |
| **Hay dùng** | Món khách gọi thường xuyên (tổng hợp tự động). |
| **Sự cố (nội bộ)** | Ghi nhận chỉ nội bộ xem: "đã xử lý N ngày" hoặc "(chưa xử lý)". |

Nếu biển số chưa từng ghé shop → hiện *"Không có lần đến nào cho biển số này trong shop."*

---

## 3. Thao tác trên card

| Nút | Hiện khi | Tác dụng |
|---|---|---|
| **Sửa cách gọi** | Đã xác định khách | Nhập tên + danh xưng (Anh/Chị/…). Sau khi lưu, lần sau card hiện ngay cách gọi này. |
| **Ghi nhận sự cố** | Đã xác định khách | Lưu sự cố/khiếu nại (chỉ nội bộ xem). |
| **Gán khách** | Tra bằng biển số chưa gắn khách | Gắn xe này cho một khách đã có trong sổ → từ lần sau tra biển hiện đầy đủ thông tin khách. |
| **Không phải khách này** | Mọi card | Đóng/ẩn card khỏi màn hình (chỉ xoá phía client — không lưu, lần tra sau vẫn hiện lại). |
| **Đúng / Sai** | Trên từng nhãn "Đề xuất gu" | Duyệt nhãn gu do hệ thống đề xuất. Bấm **Sai** → hệ thống không đề xuất lại nhãn đó trong 6 tháng. |

Dòng **"như lần trước"** trong khu vực Gợi ý là gợi ý nhanh đơn giống đơn gần nhất — đọc để nhắc khách, không phải nút.

---

## 4. Luồng giữ xe (tự động)

Tính năng đã nối sẵn với module giữ xe — nhân viên **không phải làm gì thêm**:

1. **Bảo vệ cấp QR gửi xe** (trang quét của guard) → hệ thống tự ghi 1 "lần đến" theo biển số.
2. **Khách quét QR claim** trên KhachLink → hệ thống tự gắn lần đến đó vào khách →
   tra biển số trên trang sẽ hiện đầy đủ thông tin khách.
3. **Trang chi tiết phiên giữ xe** có nút **Xem ngữ cảnh khách** → mở thẳng card của xe đó.

> Lưu ý: cùng một xe trong vòng 4 giờ chỉ tính 1 lần đến (chống đếm trùng).

---

## 5. Bảo vệ cấp biển số — đọc thế nào cho đúng

- Ô biển số tự điền khi camera OCR **ổn định** (≥3 khung hình khớp nhau, độ tin cậy ≥60%)
  và hiện *"Ổn định: {biển} ({độ tin cậy}%) — bấm OK nếu đúng"*.
- Nếu biển **sai format biển số VN**, khi bấm xác nhận hệ thống cảnh báo —
  phải bấm OK lần 2 mới chấp nhận. Nên sửa tay nếu đọc rõ trên ảnh.
- Khi bảo vệ đã gõ tay vào ô, camera **không ghi đè** nữa.

> OCR hiện chính xác ~65% trên dữ liệu thật → con số "Lần thứ N" là **thông tin tham khảo
> nội bộ**, chưa dùng để chào tên khách tự động.

---

## 6. Chủ shop: tắt/bật tính năng

Vào **Cài đặt → Cấu hình tính năng Shop** (`/settings/shop-features`) →
toggle **Khách tại quầy (Customer Context)**.

- BẬT (mặc định): trang + card hoạt động bình thường.
- TẮT: toàn bộ trang hiện thông báo tính năng đang tắt — không ảnh hưởng luồng bán hàng/giữ xe.

---

## 7. Quyền riêng tư & nguyên tắc

| Nguyên tắc | Chi tiết |
|---|---|
| Biển số = bí danh | Không hiển thị như tên khách; không suy ra chủ xe. |
| Không đoán giới tính | Danh xưng chỉ từ nhân viên nhập — không suy từ tên. |
| Sự cố = nội bộ | Chỉ nhân viên shop xem; khách không thấy. |
| Gợi ý phải có lý do | Mọi nhãn "hợp gu" đều kèm bằng chứng (số lần đúng). |
| Tôn trọng khách từ chối | Nút "Từ chối nhắc" → hệ thống ngừng gợi ý trong phiên. |
| Dữ liệu visit lưu 24 tháng | Sau đó cần dọn theo quy trình (hiện chưa tự xoá). |

---

## 8. Sự cố thường gặp

| Triệu chứng | Cách xử lý |
|---|---|
| Trang hiện "tính năng đang tắt" | Kiểm tra toggle trong Cấu hình tính năng Shop. |
| Tra biển số không ra | Xe chưa từng ghé (tính từ ngày bật), hoặc biển nhập sai — thử bỏ dấu gạch/chấm (vd `59X112345`). |
| Card không hiện tên dù đã lưu | "Cách gọi" chỉ hiện khi `NameSource` ≠ Imported — kiểm tra lại đã lưu đúng nút "Sửa cách gọi". |
| Nhãn gu sai | Bấm **Sai** trên nhãn — hệ thống học không đề xuất lại 6 tháng. |
| Card rỗng sau khi chọn khách | Khách chưa có đơn/lần đến nào trong shop — đây là trạng thái bình thường. |

---

## Phụ lục — bản đồ trang

| Đường dẫn | Ai dùng |
|---|---|
| `/counter/customer-context` | Nhân viên quầy / thu ngân / chủ |
| `/counter/customer-context?plate=59X112345` | Mở sẵn tra cứu một biển số (dùng từ trang giữ xe) |
| `/settings/shop-features` | Chủ shop — toggle tính năng |
| Trang phiên giữ xe → **Xem ngữ cảnh khách** | Bảo vệ / quầy |
