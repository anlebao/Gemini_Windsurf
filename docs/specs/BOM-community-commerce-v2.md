# BOM — Mô hình kinh doanh Vạn An Community Commerce (v2)

> Bản viết lại mô hình kinh doanh ở 2 cấp độ, neo vào kiến trúc đang chạy trong code
> (`CommerceMode` Reseller/Marketplace, 5-leg wallet split, remittance, metering "phí nền tảng").
> Ngày: 2026-10-30 · Trạng thái: Draft — chờ tech-lead duyệt.

---

## CẤP ĐỘ 1 — Quy mô nhỏ: "Đại lý phân phối cộng đồng" (Reseller-led)

**Nguyên tắc thiết kế:** platform là **người bán duy nhất** — không phải sàn, không giữ tiền hộ ai.
Đây là cách né cả 2 rào cản pháp lý nặng nhất: đăng ký sàn TMĐT (NĐ 85/2021) + phép trung gian
thanh toán NHNN (NĐ 52/2024).

### 1.1 Các bên & vai trò pháp lý

| Bên | Vai trò pháp lý | Không phải |
|---|---|---|
| **Platform (Vạn An)** | Người bán (merchant of record) — mua đứt hàng từ shop ở `CostPrice`, bán `SellPrice` cho buyer, xuất HĐ toàn phần | Sàn TMĐT, trung gian thanh toán |
| **Shop/HTX** | Nhà cung cấp của platform — xuất HĐ bán cho platform theo `CostPrice` | Người bán trên sàn |
| **Shipper** | Cộng tác viên giao hàng + **thu hộ cho platform** (COD = nợ phải remit về platform) | Đại lý thu hộ của shop |
| **Salesman** | CTV marketing của platform, hưởng hoa hồng do platform trả (khấu trừ TNCN nếu cần) | Nhân viên |
| **Buyer** | Mua của platform, trả tiền cho platform (qua shipper thu hộ hoặc CK) | Khách của shop |

### 1.2 Dòng tiền (COD)

```
Buyer ──tiền mặt COD──► Shipper ──remit──► Platform
                                             │ (bút toán 5-leg tại confirm-cod)
                                             ├─► Shop:        Settlement = CostPrice
                                             ├─► Shipper:     DeliveryFee
                                             ├─► Platform:    PlatformFee + margin ròng
                                             ├─► Community:   CommunityFund
                                             └─► Salesman:    Commission (CoolingPeriodJob, sau 24h)
```

Điểm mấu chốt: **shipper thu hộ cho chính platform** — là hoạt động thu hộ nội bộ của người bán,
KHÔNG phải trung gian thanh toán. Platform không giữ tiền của bên thứ ba nào; các leg wallet là
**bút toán phân bổ doanh thu của chính platform**, không phải escrow.

### 1.3 Kiểm soát rủi ro tiền mặt (bắt buộc kèm)

1. **Ngưỡng COD outstanding**: shipper chỉ nhận đơn COD mới khi tổng pending-remittance ≤ ngưỡng
   (2–3tr). Code đã có `wallet/pending-remittances`, chỉ thiếu gate trong accept-order.
2. **SLA remit 24–48h** → quá hạn: FraudFlag + suspend nhận đơn (`HeldTimeoutJob` hourly đã có
   sẵn khung).
3. **Ký quỹ shipper**: nạp trước 1–2tr vào wallet (`ShipperDeposit` leg mới) trước khi nhận đơn
   COD đầu tiên.
4. Khuyến khích **buyer CK trước giá trị đơn, shipper chỉ thu phí ship tiền mặt** — giảm ~90%
   tiền shipper ôm mà không đổi mô hình pháp lý (tiền CK đi thẳng tài khoản platform = platform
   thu tiền của chính mình).

### 1.4 Nguồn thu của platform

- `PlatformMargin` = SellPrice − CostPrice (trừ PlatformFee + CommunityFund + Commission)
- Phí nền tảng metering (subscription) — đã có sẵn `/wallet/phi-nen-tang`
- KHÔNG thu "phí sàn" của shop — quan hệ là mua-bán, không phải dịch vụ sàn

### 1.5 Pháp chế cần thiết (mức thấp)

- **Thông báo website bán hàng** với Bộ Công Thương (online.gov.vn) — thủ tục nhẹ, không cần
  đăng ký sàn
- Hóa đơn điện tử khởi tạo từ phần mềm (đã tích hợp einvoice)
- Hợp đồng cung cấp hàng với shop/HTX; hợp đồng CTV với shipper/salesman (kèm điều khoản thu
  hộ + ký quỹ)
- Thuế: platform kê khai doanh thu toàn phần SellPrice; khấu trừ TNCN hoa hồng CTV nếu ≥ ngưỡng
  (enum `TncnWithholding=15` đã có sẵn)

### 1.6 Giới hạn của mô hình

- Platform gánh toàn bộ rủi ro tín dụng (đã settle cho shop mà tiền COD chưa về) — nhưng bù lại
  tránh được phép sàn + phép TGTThanh toán
- Không scale được khi số shop lớn (platform phải đứng tên người bán, chịu trách nhiệm chất
  lượng mọi đơn)
- **Điểm xám**: nếu nhiều shop hiển thị trên cùng 1 storefront dù platform là người bán trên
  giấy, cơ quan quản lý có thể nhìn bản chất (substance over form) và coi là sàn. Muốn chắc:
  storefront thể hiện rõ platform là người bán (tên/HĐ của platform), hoặc mỗi shop một
  storefront riêng (model "chuỗi đại lý" thay vì "marketplace ảo").

---

## CẤP ĐỘ 2 — Quy mô lớn: "Sàn TMĐT cộng đồng có escrow" (Marketplace-led)

**Nguyên tắc:** platform là **sàn trung gian thật** — nhiều người bán, platform giữ tiền buyer
(escrow) và settle cho seller, bỏ COD tiền mặt hoặc chỉ giữ COD phí-ship.

### 2.1 Các bên & vai trò pháp lý

| Bên | Vai trò |
|---|---|
| **Platform** | Sàn giao dịch TMĐT (đăng ký Bộ CT) + bên điều phối escrow |
| **Shop/HTX** | Người bán trên sàn — ký quy chế sàn, xuất HĐ cho buyer; platform xuất HĐ phí dịch vụ cho shop |
| **Shipper** | Đơn vị vận chuyển của sàn (hoặc của shop) — chỉ thu phí ship, không ôm giá trị hàng |
| **Buyer** | Mua của shop, trả tiền vào escrow |
| **Cổng thanh toán** | Đơn vị được NHNN cấp phép (PayOS/SePay/e-wallet) — xử lý thu/chi/split |

### 2.2 Dòng tiền (online, không COD)

```
Buyer ──CK/thẻ──► Cổng thanh toán (licensed) ──► Escrow
                                                    │ giao thành công + hết cooling
                                                    ├─► Shop:      SellPrice − PlatformFee − CommunityFund − Commission
                                                    ├─► Platform:  PlatformFee + HĐ phí dịch vụ cho shop
                                                    ├─► Community: CommunityFund
                                                    ├─► Salesman:  Commission (CoolingPeriodJob + TNCN withholding)
                                                    └─► Shipper:   DeliveryFee (platform trả thay shop, khấu trừ vào settle)
```

**Rủi ro pháp lý then chốt:** platform giữ tiền escrow của bên thứ ba = hoạt động trung gian
thanh toán → phải **đi qua cổng được cấp phép hỗ trợ escrow/split-payment** (tiền nằm ở cổng,
platform chỉ nhận thông báo + hướng dẫn split), hoặc xin phép TGTThanh toán nếu muốn tự ôm
float. Không có lựa chọn thứ 3 hợp pháp.

### 2.3 Năng lực bắt buộc phải build thêm (code chưa có)

- **Refund/chargeback flow**: leg `Refund` đảo chiều về buyer (hiện không có
  `WalletTransactionType` nào cho chiều này)
- **Escrow state machine**: Held → Released/Refunded, gắn `HeldTimeoutJob`
- **Split payment integration**: webhook từ cổng thanh toán thay `ConfirmExternalPaymentAsync`
  thủ công
- **Ký quỹ shipper + seller protection fund**: quỹ bù đắp tranh chấp
- **Quy chế sàn** theo NĐ 85/2021: đăng ký sàn, quy chế hoạt động công bố, kiểm soát hàng cấm,
  cơ chế khiếu nại 3 bên, báo cáo định kỳ
- **Dispute flow**: buyer khiếu nại → hold settle → phân xử

### 2.4 Nguồn thu platform

- PlatformFee (% giao dịch) — xuất HĐ dịch vụ sàn cho shop
- CommunityFund (tách thành quỹ riêng, công khai)
- Phí nền tảng metering + phí quảng cáo/featured
- Float interest nếu tự ôm escrow (chỉ khi có phép)

---

## 3. So sánh & lộ trình chuyển đổi

| Tiêu chí | Cấp 1 — Reseller | Cấp 2 — Marketplace escrow |
|---|---|---|
| Ai là người bán | Platform | Shop |
| Ai giữ tiền | Shipper (ngắn hạn, thu hộ platform) | Cổng TT/escrow |
| Pháp chế nặng nhất | Thông báo web bán hàng | Đăng ký sàn + quan hệ/phép TGTThanh toán |
| COD | Giữ được (có cap + ký quỹ) | Loại bỏ, chỉ còn phí ship COD |
| Code hiện có khớp | **Gần như 100%** (Reseller mode + 5-leg + remittance) | Cần build refund, escrow, split-payment |
| Rủi ro tập trung ở | Platform (merchant of record) | Platform (escrow + compliance) |

**Lộ trình thực tế:** code hiện đã ở Cấp 1 (Reseller + `CostPrice/SellPrice/PlatformMargin` là
cấu trúc mặc định hợp lý cho scale nhỏ). Khi cần lên Cấp 2: bật `Marketplace` mode cho các shop
đủ lớn, tiền đi qua cổng escrow — 2 mode chạy song song được nhờ `CommerceMode` snapshot
per-order đã có sẵn.

**Điểm chuyển đổi hợp lý:** khi số shop > ~20 hoặc GMV/tháng đủ lớn để chi phí compliance sàn +
cổng TT < rủi ro platform ôm merchant-of-record.
