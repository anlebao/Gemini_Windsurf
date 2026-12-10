# Hướng dẫn Thanh toán Online cho Tenant (Payment Order — Tingee)

> **Phiên bản:** A3-C (Payment Gateway MVP + thông báo/TTS realtime)
> **Ngày tạo:** 2026-12-09
> **Đối tượng:** Chủ shop/HTX (tenant), thu ngân, SystemAdmin
> **Provider hiện hỗ trợ:** Tingee (tài khoản định danh / VietQR)

Tính năng cho phép tenant tạo **link thanh toán + mã QR** cho đơn hàng. Khách chuyển khoản → hệ thống **tự động xác nhận đơn** (không cần bấm tay) → ShopERP **thông báo + đọc to số tiền** qua loa.

---

## 0. Luồng tổng quan

```
┌──────────────────────────────────────────────────────────────────┐
│ SETUP 1 LẦN (SystemAdmin + Tenant)                                │
│  1. SystemAdmin nhập merchantId/shopId/VA của tenant              │
│     → /admin/commerce-mode → card "Payment Gateway"               │
│  2. Tenant nạp ví nền tảng (phí giao dịch Tingee trừ từ đây)      │
│  3. Tenant bật "Thông báo + đọc to số tiền"                        │
│     → /settings/shop-features → 💳 Thanh toán online              │
└──────────────────────────┬───────────────────────────────────────┘
                           │
┌──────────────────────────▼───────────────────────────────────────┐
│ MỖI ĐƠN HÀNG                                                      │
│  1. Tạo link/QR cho đơn → gửi khách (Zalo/tin nhắn/in QR)         │
│  2. Khách chuyển khoản qua VietQR vào VA của tenant               │
│  3. Tingee webhook → hệ thống tự xác nhận đơn (MarkPaid)          │
│  4. ShopERP: 🔔 "Đã nhận 165.000đ — đơn #abc12345"                │
│             🔊 đọc to "một trăm sáu mươi lăm nghìn đồng"          │
└──────────────────────────────────────────────────────────────────┘
```

---

## 1. Điều kiện để dùng (checklist)

| # | Điều kiện | Ai làm | Kiểm tra |
|---|---|---|---|
| 1 | Tenant có config Tingee (`merchantId`/`shopId`/VA) | SystemAdmin | `/admin/commerce-mode` → Xem configs |
| 2 | **Ví nền tảng còn dương** (Tingee thu phí mỗi giao dịch) | Tenant | Ví trong ShopERP > 0đ |
| 3 | Toggle "Thanh toán online" bật (để có thông báo + đọc tiền) | Tenant/SystemAdmin | `/settings/shop-features` |
| 4 | ShopERP đang mở trên máy tại quầy (để nghe TTS) | Thu ngân | App PWA mở/minimize |

> ⚠️ **Ví hết tiền → không tạo được link thanh toán** (hệ thống báo "ví nền tảng không đủ"). Nạp ví trước.

---

## 2. Setup — SystemAdmin (1 lần / tenant)

### 2.1 Nhập merchant config

1. Login ShopERP bằng tài khoản **SystemAdmin**.
2. Vào `/admin/commerce-mode` → card **"Payment Gateway"**.
3. Điền:

| Field | Lấy ở đâu | Ví dụ |
|---|---|---|
| **Tenant ID** | `/admin/tenants` — ID của tenant | `3fa85f64-...` |
| **Provider** | `tingee` (mặc định) | `tingee` |
| **Merchant ID** | Tingee dashboard → cửa hàng của tenant | `MRC12345` |
| **Shop ID** | Tingee dashboard → điểm bán | `SHOP678` |
| **VA Account Number** | Số tài khoản định danh Tingee cấp | `VQR9xxxxxx` |
| **VA Bank BIN** | Ngân hàng nhận tiền của VA (vd 970422 = MB) | `970422` |
| **Active** | tick = cho phép tạo link | ✓ |

4. Bấm **Lưu config** → **Xem configs** để kiểm tra lại.

### 2.2 Khi nào cần sửa config

- Tenant đổi tài khoản ngân hàng/VA → nhập lại cùng form (upsert — ghi đè).
- Tạm ngưng thanh toán online cho tenant → bỏ tick **Active** → Lưu.

---

## 3. Setup — Tenant (1 lần)

### 3.1 Bật thông báo + đọc số tiền

1. Login ShopERP (tài khoản chủ shop).
2. `/settings/shop-features` → card **"💳 Thanh toán online"**.
3. Tick **"Thông báo + đọc to số tiền khi có giao dịch"** → Lưu.

> Nếu SystemAdmin quản lý hộ: chọn đúng tenant ở đầu trang rồi bật toggle.

### 3.2 Nạp ví nền tảng

Mỗi giao dịch thành công phát sinh phí Tingee (~100–150đ/giao dịch, trừ quota gói của platform → platform thu lại qua ví nền tảng). Nạp ví theo quy trình "Phí nền tảng" hiện có trên ShopERP.

---

## 4. Sử dụng hằng ngày

### 4.1 Tạo link/QR cho đơn

**Cách 1 — qua UI (SystemAdmin/operator):**
`/admin/commerce-mode` → card Payment Gateway → nhập **Order ID** của đơn → **Tạo link** → hệ thống hiện:

- **CheckoutUrl** — gửi link này cho khách qua Zalo/SMS
- **QR content** — nội dung VietQR (hiển thị/in cho khách quét)
- **Status** — `Pending`

> Idempotent: tạo lại cho cùng đơn + cùng số tiền → trả lại link cũ, không sinh trùng.

**Cách 2 — qua API** (cho app/website bán hàng gọi trực tiếp): xem [Phụ lục A](#phụ-lục-a--api-reference).

### 4.2 Khách thanh toán

- Khách mở link → checkout Tingee → quét VietQR/chuyển vào VA.
- Tiền về **thẳng tài khoản ngân hàng của tenant** — platform không giữ tiền.

### 4.3 Xác nhận tự động

Khi ngân hàng ghi có:

- Tingee gọi webhook → hệ thống đối chiếu số tiền → **đơn tự chuyển Paid + chạy flow xác nhận** (giống nút "Xác nhận thanh toán" thủ công — gồm accounting/loyalty như thường).
- Nếu toggle bật: thông báo 🔔 "Đã nhận {số tiền} — đơn #{mã}" + **đọc to số tiền** (≤ vài giây).

> 💡 TTS chỉ kêu khi ShopERP đang mở (kể cả minimize). Máy quầy nên để app chạy nền — hệ thống đã bật Wake Lock chống tắt màn hình khi toggle ON.

### 4.4 Fallback — xác nhận thủ công

Nếu webhook chưa về (mạng/ngân hàng trễ): vào đơn hàng → nút **"Xác nhận thanh toán"** (flow VietQR thủ công cũ vẫn nguyên vẹn). Khi webhook về sau → hệ thống bỏ qua vì đơn đã Paid (idempotent, không ghi đè).

---

## 5. Kiểm tra trạng thái

| Muốn xem | Cách |
|---|---|
| Payment mới nhất của đơn | `GET /api/admin/payments/link/{orderId}` hoặc card Payment Gateway |
| Config của tenant | `/admin/commerce-mode` → Xem configs |
| Lịch sử thông báo tiền về | Chuông 🔔 → `/notifications` (category Thanh toán) |

**Trạng thái GatewayPayment:** `Pending` → `Paid` (kèm `PaidAt`, `ProviderReference` = mã giao dịch Tingee).

---

## 6. Troubleshooting

| Triệu chứng | Nguyên nhân thường gặp | Xử lý |
|---|---|---|
| Tạo link báo "ví nền tảng không đủ" | Ví platform ≤ 0đ | Nạp ví nền tảng rồi tạo lại |
| Tạo link báo "no active config" | Chưa nhập merchant config / Active tắt | §2.1 |
| Khách trả tiền nhưng đơn không tự confirm | Webhook trễ / số tiền khác với đơn | Kiểm tra lại số tiền khách chuyển; fallback §4.4 |
| Không nghe đọc số tiền | Toggle tắt / ShopERP không mở / browser chặn audio | §3.1; mở app + click vào trang 1 lần |
| Webhook 401 trong log | Sai ClientSecret/WebhookSecret | Báo SystemAdmin kiểm tra `Tingee__*` env |
| Nhiều provider (sau này payOS) | Phải chỉ định `provider` khi tạo link | API param `provider` |

---

## Phụ lục A — API reference

Tất cả endpoint yêu cầu JWT **SystemAdmin**. Base: `https://api2.khachvip.online`.

### Tạo/cập nhật config tenant

```
PUT /api/admin/payments/config
{
  "tenantId": "<guid>", "provider": "tingee",
  "merchantId": "...", "shopId": "...",
  "vaAccountNumber": "...", "vaBankBin": "970422",
  "isActive": true
}
```

### Tạo payment link cho đơn

```
POST /api/admin/payments/link
{ "tenantId": "<guid>", "orderId": "<guid>",
  "provider": "tingee",            // optional — bắt buộc nếu tenant có >1 provider active
  "returnUrl": "https://..." }     // optional — trang khách quay về sau checkout
→ 200 { orderId, provider, providerOrderRef, amount,
        checkoutUrl, qrCodeContent, status, paidAt, providerReference }
```

### Xem payment của đơn / config tenant

```
GET /api/admin/payments/link/{orderId}
GET /api/admin/payments/config/{tenantId}
```

### Webhook (Tingee → hệ thống, không gọi tay)

```
POST /api/payments/tingee/webhook     — đã đăng ký trên Tingee dashboard
Header: x-request-timestamp + x-signature (HMAC-SHA512)
```

---

## Ghi chú vận hành

- **Tiền không qua platform** — VA Tingee ghi có thẳng TK ngân hàng tenant; platform chỉ nhận biến động số dư qua webhook (mô hình direct-to-shop, sạch pháp lý TGTT).
- **Phí:** tenant gánh gián tiếp qua ví nền tảng; platform trả Tingee theo gói cước.
- **Multi-provider:** kiến trúc đã sẵn sàng cắm provider khác (payOS...) — config thêm 1 dòng provider cho tenant là đủ, không đổi flow.
