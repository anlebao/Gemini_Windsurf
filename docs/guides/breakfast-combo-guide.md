# 🎁 Combo Khách Quen (Combo Ăn Sáng) — Hướng dẫn vận hành

> **Dành cho:** chủ quán & nhân viên quầy (seller), khách mua gói (buyer)
> **Spec:** `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` · **Cards:** `docs/AI/tasks/breakfast_combo/` (BC0–BC2)
> Cập nhật: 2026-12-12 · Trạng thái: **deployed** (`81898e31`) — chờ pilot BC3

Khách mua trước 1 gói N suất ăn (giá gói rẻ hơn mua lẻ). Mỗi lần đến quán, khách
đưa mã thẻ — nhân viên quét và bấm **Giao 1 suất** là trừ dần.

---

## 📑 MỤC LỤC

1. [Luồng tổng quan](#1-luồng-tổng-quan)
2. [Chủ quán: tạo gói combo](#2-chủ-quán-tạo-gói-combo)
3. [In QR bán hàng đặt tại quầy](#3-in-qr-bán-hàng-đặt-tại-quầy)
4. [Khách mua gói (2 lối vào)](#4-khách-mua-gói)
5. [Xác nhận thanh toán → thẻ kích hoạt](#5-xác-nhận-thanh-toán)
6. [Nhân viên: giao suất tại quầy](#6-nhân-viên-giao-suất-tại-quầy)
7. [Khách tự tra thẻ](#7-khách-tự-tra-thẻ)
8. [Thẻ mất: khóa & cấp mã mới](#8-thẻ-mất-khóa--cấp-mã-mới)
9. [Trạng thái thẻ & vòng đời](#9-trạng-thái-thẻ--vòng-đời)
10. [Lưu ý vận hành & giới hạn pilot](#10-lưu-ý-vận-hành--giới-hạn-pilot)
11. [Sự cố thường gặp](#11-sự-cố-thường-gặp)

---

## 1. Luồng tổng quan

```
Chủ quán                    Khách                       Nhân viên quầy
─────────────────────────────────────────────────────────────────────
/pos/combos tạo gói  →
In QR bán hàng       →   quét QR → /combo-buy
                         điền tên+SĐT → trả QR VietQR
                                                     ← xác nhận tiền về
                         (thẻ Active, có mã + ảnh QR)
                         đến quán lần sau       →   /pos/combo-redeem
                                                     quét mã → [Giao 1 suất]
                                                     → đơn bếp giá 0 tự tạo
                         quét thẻ tự tra → /combo/{mã} xem số dư
```

---

## 2. Chủ quán: tạo gói combo

**Vào:** ShopERP → menu **Vận hành → "Combo — Gói đã bán"** (`/pos/combos`).

Card **"Tạo gói combo mới"** — điền 6 trường:

| Trường | Ý nghĩa | Ví dụ |
|---|---|---|
| Tên gói | Hiển thị trên storefront & thẻ | `Combo phở 10 suất` |
| Món | Dropdown chọn từ **Sản phẩm đã có** | `Phở bò` |
| Số suất | N suất trong gói | `10` |
| Giá combo | Giá bán cả gói (đ) | `250 000` |
| Số combo tối đa | Giới hạn số gói được bán | `30` |
| Hạn dùng | Số ngày có hiệu lực từ lúc kích hoạt (bỏ trống = không hạn) | `30` |

- **% giảm** tự tính và hiển thị badge readonly (so với giá lẻ × N) — chỉ để tham
  khảo, không lưu.
- Bấm **Tạo gói** → gói xuất hiện trong bảng "Gói đang có" và **ngay trên
  storefront** (section "🎁 Combo Khách Quen" trên trang cửa hàng KhachLink).

### Sửa / ngừng bán

- Gói **chưa bán được cái nào**: bấm **Sửa** để đổi thông số.
- Gói **đã có khách mua** (`Đã bán — chỉ ẩn`): **không sửa được điều khoản** —
  chỉ được **Ẩn / Ngừng bán** (bảo vệ khách đã mua). Muốn đổi → tạo gói mới.
- Ngừng bán → card biến mất khỏi storefront và `/combo-buy` báo "Hết combo";
  thẻ đã bán vẫn dùng bình thường.

---

## 3. In QR bán hàng đặt tại quầy

Tại `/pos/combos`, bảng "Gói đang có":

1. Bấm **"In QR bán hàng"** ở dòng gói → panel **"QR bán hàng"** hiện ảnh QR
   lớn + link dưới QR.
2. Bấm **"Tải ảnh QR"** → file PNG `combo-buy-qr.png` → in dán tại quầy / bàn.
3. Khách quét QR đó → mở thẳng trang mua `/combo-buy/{gói}`.

> **CTV/người giới thiệu:** gắn thêm `?ref={SALESMAN_CODE}` vào link QR —
> hệ thống tự ghi attribution vào pipeline hoa hồng có sẵn (không cần cấu hình
> gì thêm).

---

## 4. Khách mua gói

Khách có **2 lối vào** — không bắt buộc đăng nhập:

| Lối | Đường đi |
|---|---|
| **QR tại quầy** | Quét QR in → `/combo-buy/{gói}` |
| **Storefront** | Vào trang cửa hàng trên KhachLink → section **"🎁 Combo Khách Quen"** → nút **Mua combo** (section tự ẩn khi hết gói/ngừng bán) |

Trên trang mua:

1. Xem lại gói: tên, số suất, giá gói, hạn dùng.
2. Điền **Họ tên + Số điện thoại** (tìm lại thẻ theo SĐT khi mất).
3. Bấm **"Mua combo — {giá}đ"** → hệ thống tạo đơn + đăng ký thẻ (đơn được đánh
   dấu `[COMBO:{id}]` trong ghi chú để kế toán/POS nhận diện).
4. **QR thanh toán (VietQR)** hiện lên → khách chuyển khoản → bấm **"Tôi đã
   chuyển khoản"** (hoặc quán xác nhận tay — mục 5).
5. **Màn thành công**: QR thẻ lớn (encode link `/combo/{mã}`) + nút **"⬇ Tải
   ảnh thẻ"** + link **"Xem trạng thái thẻ"**. Khách lưu ảnh QR vào điện thoại —
> đó là "thẻ" duy nhất cần mang khi đến quán.

> ⚠️ **Quan trọng:** thẻ chỉ **dùng được sau khi tiền xác nhận** (mục 5).
> Trước đó thẻ ở trạng thái *Chờ thanh toán* — nhân viên không giao suất được.

---

## 5. Xác nhận thanh toán

Có 2 đường — đường nào xong trước đều kích hoạt thẻ (idempotent):

| Đường | Khi nào | Cơ chế |
|---|---|---|
| **Tự động (Tingee)** | Quán đã cấu hình `PaymentProviderConfig` | Webhook tingee báo tiền về → đơn → Paid → thẻ → Active tự động |
| **Thủ công (POS)** | Mặc định | Nhân viên mở đơn trên **Đơn hàng** hoặc màn **Thanh toán** → bấm **Xác nhận thanh toán** → thẻ → Active |

- Đơn chưa trả **quá 24h** → hệ thống tự hủy thẻ chờ (trạng thái *Hết hạn*) và
  **trả lại lượt bán** cho gói — không cần dọn tay.
- Khách bỏ dở giữa chừng vẫn chiếm 1 lượt bán trong 24h (by design).

---

## 6. Nhân viên: giao suất tại quầy

**Vào:** ShopERP → menu **Vận hành → "Combo — Giao suất"** (`/pos/combo-redeem`).

### 6.1 Tra thẻ khách (3 cách)

| Cách | Thao tác |
|---|---|
| **Quét QR thẻ** | Bấm **Quét QR** → cho camera đọc ảnh QR thẻ khách đưa |
| **Nhập tay** | Gõ mã thẻ vào ô → **Tra cứu** (dùng khi camera hỏng/điện thoại khách tối) |
| **Tìm theo SĐT/tên** | Gõ SĐT hoặc tên khách → chọn đúng thẻ trong danh sách kết quả |

### 6.2 Giao suất

- Card thẻ hiện: **tên khách · gói · món · số suất còn lại (chữ to)**.
- Bấm **[✅ Giao 1 suất]** → trừ 1 suất + **tự tạo đơn bếp giá 0đ** (đơn hiện
  trên màn Bếp/Đơn hàng như đơn thường, đã Paid).
- Nút chỉ bấm được khi thẻ **Đang dùng** và còn suất; thẻ *Chờ thanh toán /
  Hết suất / Hết hạn / Đã khóa* hiện badge cảnh báo, không trừ được.
- **Quét xong KHÔNG tự trừ** — luôn phải bấm nút xác nhận (chống trừ nhầm).

### 6.3 Sửa sai

- **[↩ Hoàn lượt vừa rồi]** — chỉ hoàn **lượt giao mới nhất trong phiên hiện
  tại** (đổi khách / reload trang là mất).
- **[👤 Khách khác]** — reset màn hình để tra thẻ tiếp theo.

---

## 7. Khách tự tra thẻ

Khách quét QR thẻ (hoặc vào link `/combo/{mã}`) → trang public hiện:

- **Số suất còn lại** (chữ to) + badge trạng thái.
- **"Quán: Đang mở / Nghỉ"** — theo trạng thái nhận đơn hiện tại của quán.
- **Hạn dùng** (nếu gói có).
- **Nhận gần đây** — vài lượt giao gần nhất (ngày giờ, số suất).
- Thẻ khóa → báo rõ **"Thẻ đã khóa — liên hệ quán"**; mã sai → **"Mã thẻ không
  hợp lệ"**.

> Trang này **không hiển thị SĐT/địa chỉ** — khách có thể chuyển tiếp link cho
> người nhà đi nhận thay.

**Khách đã đăng nhập KhachLink:** vào **Profile → mục "Combo của tôi"** — liệt kê
tất cả thẻ đã mua (không cần giữ link).

---

## 8. Thẻ mất: khóa & cấp mã mới

Tại `/pos/combos`, bảng **"Combo đã bán"** (khách · SĐT · gói · còn X/N suất ·
trạng thái):

| Nút | Tác dụng |
|---|---|
| **Khóa** | Vô hiệu thẻ ngay (khách quét → "Thẻ đã khóa — liên hệ quán") — dùng khi báo mất/sự cố |
| **Cấp mã mới** | Sinh mã thẻ mới, mã cũ vô hiệu → in/đưa mã mới cho khách |
| **In thẻ lại** | Hiện QR của mã hiện tại → tải ảnh in lại cho khách |

---

## 9. Trạng thái thẻ & vòng đời

| Trạng thái | Hiển thị | Ý nghĩa |
|---|---|---|
| `Pending` | Chờ thanh toán | Đã đăng ký, chưa xác nhận tiền — **chưa giao suất được** |
| `Active` | Đang dùng | Trừ suất bình thường |
| `Exhausted` | Hết suất | Đã dùng hết N suất |
| `Expired` | Hết hạn | Quá hạn dùng hoặc chờ trả >24h (tự động) |
| `Locked` | Đã khóa | Quán khóa (báo mất) — cấp mã mới để dùng lại |

Mọi lượt giao/hoàn đều ghi log (append-only) — đối chiếu được ai trừ, lúc nào.

---

## 10. Lưu ý vận hành & giới hạn pilot

- **Một ShopERP/tenant:** combo lưu trên SQLite của ShopERP quán — khách phải
  mua và dùng đúng quán đã cấu hình.
- **Link QR** dùng domain từ cấu hình `ExternalUrls:KhachLink` (mặc định
  `https://shopai.timlathay.com`) — kiểm tra trỏ đúng domain storefront trước
  khi in hàng loạt.
- **"Quán đang mở"** trên trang thẻ = flag *Kitchen workflow đang nhận đơn* —
  không phải giờ mở cửa thật.
- **Đơn mua combo** là đơn take-away thường, đánh dấu `[COMBO:{id}]` trong ghi
  chú — nhìn thấy trong Đơn hàng/kế toán như mọi đơn khác.
- **Đơn giao suất** là đơn giá 0đ đã Paid (`PaidByCombo`) — không phát sinh
  doanh thu lần 2, nhưng xuất hiện trên màn bếp như order thường.
- Rate-limit chống spam trên các endpoint public (mua thẻ, tra mã).

---

## 11. Sự cố thường gặp

| Triệu chứng | Nguyên nhân | Cách xử lý |
|---|---|---|
| Khách quét QR bán → "Hết combo" | Gói ngừng bán hoặc hết lượt | Bật lại `IsActive` hoặc tạo gói mới |
| Thẻ "Chờ thanh toán" mãi không Active | Webhook Tingee chưa về / quán chưa xác nhận | Nhân viên vào Đơn hàng → Xác nhận thanh toán tay |
| Quét thẻ → "Mã thẻ không hợp lệ" | Mã cũ đã bị thu hồi (cấp mã mới) hoặc gõ sai | Kiểm tra bảng Combo đã bán → In thẻ lại / Cấp mã mới |
| Khách quên/mất ảnh QR | — | Tra thẻ theo SĐT trên `/pos/combo-redeem`, hoặc In thẻ lại từ `/pos/combos` |
| Trừ nhầm 1 suất | Bấm nhầm Giao | Bấm **[↩ Hoàn lượt vừa rồi]** ngay (chỉ lượt mới nhất cùng phiên) |
| Nút Giao mờ không bấm được | Thẻ chưa Active hoặc hết suất | Kiểm tra badge trạng thái trên card thẻ |
| Storefront không thấy section combo | Gói hết lượt/ngừng bán, hoặc tenant chưa có gói | Tạo/bật gói tại `/pos/combos` |

---

## Phụ lục — API public (kỹ thuật)

Tất cả qua YARP `{gateway}/shoperp/...` → ShopERP; rate-limit `combo-public`.

| Endpoint | Dùng cho |
|---|---|
| `POST /api/combo-purchases` | Đăng ký thẻ trước khi hiện QR trả tiền (idempotent theo orderId) |
| `GET /api/public/combo-templates` | Section storefront (chỉ gói còn bán) |
| `GET /api/public/combo-templates/{id}` | Trang `/combo-buy` |
| `GET /api/public/combos/{mã}` | Trang `/combo/{mã}` — số dư/hạn/trạng thái/lịch sử (ẩn PII) |
| `GET /api/customer/combos` | "Combo của tôi" trên Profile (header `X-Customer-Token`) |
