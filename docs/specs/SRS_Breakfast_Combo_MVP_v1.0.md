# SRS — Combo Ăn Sáng Trả Trước (MVP)
## Mua combo trên KhachLink storefront · Nhận suất bằng thẻ QR tại ShopERP POS

- **Version:** 1.0 (DRAFT)
- **Date:** 2026-12-11
- **Status:** PROPOSED
- **Thay thế:** `SRS_Breakfast_Fast_Payment_Prepaid_Meals_v1.0.md` (over-engineered — tham khảo chi tiết nếu cần, không dùng làm spec thực thi)
- **Nguyên tắc:** Reuse tối đa code hiện có, ra sản phẩm dùng được nhanh. Không xây ví, không ví liên quán, không OTP mỗi lần nhận.

---

## 1. Bài toán (1 đoạn)

Người bán quán ăn sáng một mình, giờ cao điểm vừa làm món vừa thu tiền vừa trả thừa. Khách quen mua **combo N suất trả trước (có giảm giá)** trên storefront KhachLink, thanh toán QR một lần. Mỗi sáng khách đưa **thẻ QR** (móc khóa hoặc điện thoại) → người bán quét trên POS → trừ 1 suất → giao món. Không tiền mặt, không app bắt buộc, giao dịch vài giây.

---

## 2. Phạm vi MVP

### Trong phạm vi

| # | Tính năng | Ghi chú |
|---|---|---|
| 1 | Chủ quán định nghĩa combo trên ShopERP | Tên, món áp dụng, số suất, % giảm giá (hoặc giá combo trực tiếp), **số lượng combo tối đa được bán**, hạn dùng (tùy chọn) |
| 2 | Khách mua combo trên storefront KhachLink (`{shop}.timlathay.com`) | Section "Combo khách quen" — reuse luồng **order take-away** + `QrPaymentModal` |
| 3 | **QR in tại quầy — quét là tới trang mua** | Buy-QR = static deep link `…/combo-buy/{templateId}` in dán quầy (reuse `QrCodeService.GenerateQRCode` + salesman `?ref=` attribution) — khách quét camera thường → thẳng trang mua, không cần browse storefront |
| 4 | Thanh toán QR một lần cho cả combo | VietQR đúng số tiền — xác nhận thủ công bởi người bán **hoặc** Tingee webhook nếu đã cấu hình (giống flow hiện tại) |
| 5 | Combo kích hoạt → cấp mã QR cho khách | Mã opaque, in được hoặc hiển thị trên điện thoại; khách không app vẫn dùng được (in thẻ) |
| 6 | Người bán quét thẻ trên POS để trừ 1 suất | Reuse `html5-qrcode` + `qr-scanner.js` đã có trong ShopERP; fallback tra cứu theo số điện thoại/tên |
| 7 | **Khách tự tra trạng thái combo** | QR trên thẻ encode URL public `…/combo/{accessCode}` — khách quét thẻ của mình bằng camera điện thoại → trang "Combo của tôi": còn X suất · hạn dùng · trạng thái quán hôm nay · vài lần nhận gần nhất |
| 8 | "Combo của tôi" trên Profile KhachLink | Section `MyCombos` cho khách có `customer_token` (device-identified) — tra số dư không cần mang thẻ |
| 9 | Khóa thẻ mất / cấp lại | Đơn giản: người bán khóa mã cũ, phát mã mới (link tra cũ tự chết) |
| 10 | Hoàn lượt trừ nhầm | 1 nút "Hoàn lượt vừa rồi" trong phiên POS, có lưu vết |

### Ngoài MVP (làm sau nếu có nhu cầu)

Hoàn tiền phần chưa dùng, gói liên quán, chuyển suất giữa người dùng, tự gia hạn, thẻ vô danh, báo cáo nâng cao, offline redeem, xác nhận ngân hàng tự động cho mọi tenant (chỉ có khi tenant cấu hình Tingee).

---

## 3. Mô hình đơn giản

**ComboTemplate** (ShopERP, per-tenant): Name · ProductId món áp dụng · TotalUnits (số suất) · Price (giá bán combo — tự suy ra % giảm so với giá lẻ × N) · MaxSales (số combo tối đa được bán, null = không giới hạn) · ExpiryDays (tùy chọn) · IsActive.

**CustomerCombo** (đã mua): CustomerId · ComboTemplate snapshot (tên, giá, số suất, món, hạn dùng — chốt tại lúc mua) · UnitsRemaining · AccessCode (mã QR opaque, revocable) · Status (Active / Exhausted / Expired / Locked).

**ComboRedemption**: 1 dòng/lần trừ — ComboId, Units, POS user, thời điểm, ReversedBy (nếu hoàn lượt).

> Quyết định host: **ShopERP SQLite** — cùng DB với Order/POS, redeem atomic local, không phụ thuộc Gateway PG. Gateway chỉ relay payment webhook nếu dùng Tingee.

**Luồng mua (reuse take-away):**
1. Storefront hiển thị card combo: `BÁNH MÌ — 10 suất · 225.000đ (giảm 10%) · còn 8/20 suất`.
2. Khách nhập tên + SĐT (đã là pattern khách hàng hiện có) → tạo order đặc biệt `ComboPurchase` → `QrPaymentModal` hiển thị VietQR.
3. Thanh toán xác nhận (Tingee webhook nếu có, hoặc người bán bấm xác nhận trên POS như hiện tại) → tạo `CustomerCombo` + `AccessCode`.
4. Khách nhận QR ngay trên màn hình xác nhận + link lưu thẻ (in/tải ảnh); người bán cũng in được từ POS.

**Luồng mua nhanh qua Buy-QR (reuse salesman referral pattern):**
1. Chủ quán in QR từ `/pos/combos` — QR encode **static URL** `https://{shop-domain}/combo-buy/{templateId}` (reuse `QrCodeService.GenerateQRCode` — generic, đang dùng cho AssistantLink; hoặc client-side `vananQR` như `SalesmanQR.razor`).
2. Khách quét camera thường/Zalo → mở `/combo-buy/{templateId}` — trang rút gọn: hiển thị combo → tên+SĐT → `QrPaymentModal`, **không cần đi qua storefront**.
3. Template ngừng bán/hết lượt → trang báo "Hết combo" — revocation miễn phí, không cần token table.
4. URL có thể kèm `?ref={salesmanCode}` → reuse sẵn capture `?ref=` (Store.razor → localStorage → `Order.ReferralCode` → commission) — mở đường CTV bán combo mà không viết thêm code attribution.

> **Phân biệt 2 loại QR — KHÔNG trộn:**
> | QR | Chứa | Ai dùng | Bảo mật |
> |---|---|---|---|
> | **Buy-QR** | `/combo-buy/{templateId}` (public link) | Khách mới quét để mua | Link thường — hết hàng = tự vô hiệu |
> | **AccessCode-QR** | `/combo/{accessCode}` (credential) | Khách đã mua — tra số dư + bị POS quét để trừ | Opaque revocable; khóa = chết cả tra lẫn trừ |

**Luồng nhận suất:** POS mở chế độ "Nhận combo" → camera quét `AccessCode` → hiển thị tên khách, món, số suất còn → 1 nút **"Giao 1 suất"** → trừ trong 1 transaction → hiển thị số dư mới + âm thanh.

**Luồng khách tự tra (một mã phục vụ 2 phía):** `AccessCode` trên thẻ encode dạng URL `https://{shop-domain}/combo/{accessCode}`.
- Người bán quét trên POS → POS bóc `accessCode` ra khỏi URL → trừ suất (cần auth POS).
- Khách tự quét thẻ bằng camera điện thoại → mở trang public "Combo của tôi" → xem số dư/hạn/trạng thái quán (anonymous read — giống pattern `PublicOrdersController` cho order tracking).
- **Xem ≠ trừ:** ai có link đều xem được số dư (chấp nhận — số dư không nhạy cảm), nhưng trừ suất vẫn cần quyền POS. Thẻ bị khóa → link tra cũng chết.

---

## 4. Yêu cầu chức năng (tối thiểu)

| ID | Yêu cầu |
|---|---|
| F-01 | Combo template CRUD cho chủ quán; khóa sửa sau khi đã có gói bán (chỉ cho ẩn/ngừng bán) |
| F-02 | Storefront section combo: chỉ hiển thị combo `IsActive` và còn `MaxSales`; ẩn khi hết lượt bán |
| F-03 | Mua combo → order `ComboPurchase` → QR VietQR đúng giá combo → xác nhận → kích hoạt đúng 1 lần (idempotent) |
| F-04 | `AccessCode` = mã ngẫu nhiên khó đoán, không chứa số dư/dữ liệu cá nhân; khóa/cấp lại không đổi số dư |
| F-05 | Quét thẻ **không tự trừ** — phải có nút xác nhận "Giao N suất"; retry cùng giao dịch không trừ lặp (idempotency key) |
| F-06 | Trừ suất atomic: không âm số dư; 2 thiết bị quét đồng thời chỉ 1 giao dịch thắng |
| F-07 | Ghi nhận redemption liên kết Order (reuse order hiện có — 1 order 0đ hoặc order thường có flag `PaidByCombo`, để kitchen/POS hiển thị món như bình thường) |
| F-08 | Hoàn lượt: chỉ cho phép hoàn redemption gần nhất, cùng phiên/ca, ghi lý do + ai thực hiện |
| F-09 | Hết hạn/hết suất → thẻ quét báo rõ lý do; không trừ |
| F-10 | Mọi thao tác giới hạn tenant; tra cứu thẻ qua API chỉ trong POS có auth |
| F-11 | `AccessCode` encode dạng URL `…/combo/{accessCode}`; endpoint public `GET /api/public/combos/{accessCode}` trả: tên combo, UnitsRemaining, hạn dùng, trạng thái, vài redemption gần nhất, trạng thái mở cửa của quán — anonymous, rate-limit, không trả dữ liệu nhạy cảm (SĐT/địa chỉ) |
| F-12 | `MyCombos` section trên Profile KhachLink — resolve Customer qua `customer_token`, liệt kê combo của khách (reuse pattern `MyConversationsSection`) |
| F-13 | Buy-QR = static URL `/combo-buy/{templateId}` — KHÔNG tạo token/bảng mới; trang resolve template → nếu `!IsActive` hoặc hết `MaxSales` → báo "Hết combo" |
| F-14 | `/combo-buy` preserve `?ref={salesmanCode}` khi chuyển checkout — reuse capture sẵn có, KHÔNG viết attribution mới |

---

## 5. UI tối thiểu

**Storefront (KhachLink)** — chèn card combo lên đầu menu (trước products, sau header):

```text
┌──────────────────────────────┐
│ 🎁 COMBO KHÁCH QUEN          │
│ Bánh mì 10 suất              │
│ 225.000đ  ~~250.000đ~~  -10% │
│ Còn 8 suất bán               │
│ [  MUA COMBO — QUÉT QR TRẢ ] │
└──────────────────────────────┘
```

Mua xong hiển thị mã QR to + nút "Tải ảnh thẻ" + hướng dẫn "Đưa mã này khi đến quán — quét để xem số suất còn lại". Không bắt đăng ký tài khoản.

**Trang "Combo của tôi" (KhachLink `/combo/{accessCode}`)** — public, anonymous:

```text
┌──────────────────────────────┐
│ COMBO CỦA TÔI                │
│ Bánh mì — còn 7/10 suất      │
│ Hạn dùng: 31/01/2027         │
│                              │
│ Quán: ĐANG MỞ · 300m         │
│ Nhận gần nhất: 08/12, 09/12  │
│ [ Đến quán — đưa thẻ này ]   │
└──────────────────────────────┘
```

**POS (ShopERP)** — 1 màn hình duy nhất `/pos/combo-redeem`: ô quét (auto-focus, chấp nhận cả camera và gõ mã tay), card kết quả to, nút xác nhận lớn, nút hoàn lượt nhỏ. Reuse UI Platform components.

**Quản lý** — trang `/pos/combos` đơn giản: danh sách template + tạo mới (form 5 trường) + danh sách combo đã bán (khách, SĐT, còn lại, trạng thái, nút khóa/cấp lại mã).

---

## 6. Tái sử dụng đã kiểm chứng (audit nhanh 2026-12-11)

| Cần | Có sẵn | Dùng thế nào |
|---|---|---|
| VietQR theo số tiền | `VietQrService` + `VietQrController` + `QrPaymentModal` | Reuse trực tiếp trong flow mua combo |
| Xác nhận thanh toán | `WebhookController /api/webhooks/payment` (manual confirm từ KhachLink) + `PaymentGatewayService`/Tingee (verified, nếu tenant có config) | Reuse; MVP cho phép manual-confirm có audit như POS hiện tại |
| Quét QR trên POS | `ShopERP/wwwroot/js/lib/qr/html5-qrcode.min.js` + `qr-scanner.js` (Guard/Scan.razor đang dùng) | Reuse JS interop, làm component redeem mới |
| Khách hàng không app | `Customer` (guest stub, DeviceId, merge) | Gắn combo vào CustomerId |
| Order → kitchen/POS | Order + OrderItem + SignalR tracking | Redemption tạo order flag `PaidByCombo` để món hiện trong luồng quen thuộc |
| Cọc/trả trước hạch toán | `Order.DepositPaidAmount` + `CreateDepositOffset` (3387→doanh thu) | Pattern kế toán cho tiền combo — chốt chi tiết ở gate Domain |
| Trạng thái đơn take-away | `pending → confirmed → preparing → ready` | Không thêm status |
| Public anonymous lookup | `PublicOrdersController.GetPublicOrder` → `PublicOrderTrackingDto` + `OrderTracking.razor` | Pattern cho `GET /api/public/combos/{accessCode}` + `ComboStatus.razor` |
| Khách tự tra trên Profile | `customer_token` (localStorage) + `/api/customer-identity/me` + sections `MyConversations`/`MyCoop` | `MyCombosSection` — reuse nguyên pattern |
| Trạng thái quán | Storefront đã hiển thị "Mở cửa · 300m" (tenant open/closed) | Nhúng vào trang Combo status; toggle "nghỉ hôm nay" riêng = defer |
| QR PNG server-side | `QrCodeService.GenerateQRCode(string)` (generic, đang dùng AssistantLink) + QRCoder ECC-Q | `GET /pos/combos/{id}/qr.png` — in dán quầy |
| QR hiển thị client | `vananQR.generate`/`download` JS (`SalesmanQR.razor`) | Hiển thị AccessCode-QR sau mua + tải ảnh thẻ |
| Referral attribution | `?ref=` capture `Store.razor` → `vananAppInstall.saveReferralCode` → `Order.ReferralCode` → `SalesReferral` commission (`SalesmanService`, deterministic composite `{salesmanCode}\|{productShortCode}`) | Buy-QR kèm `?ref=` → CTV bán combo, commission miễn phí |

**Không reuse:** `RedemptionService`/Loyalty (đổi điểm thưởng, khác semantics tiền trả trước) — giữ nguyên, không động vào. `QRChannel`/`QRAttributionService` (opaque token + attribution session cho booking) — pattern nặng, Buy-QR chỉ cần static link; xem lại nếu sau này cần QR giới hạn chiến dịch.

---

## 7. Ràng buộc & rủi ro chính

- **Tiền thật:** manual-confirm POS là đủ cho MVP (người bán tự xác nhận tiền vào TK của mình). Tingee verified-confirm = nâng cấp sau; không block launch. SRS cũ nêu đúng: QR tĩnh không chống sao chép — chấp nhận cho MVP vì món giá trị nhỏ + khóa/cấp lại được; thẻ hiển thị tên khách để người bán đối chiếu.
- **Atomicity SQLite:** redeem + trừ số dư + tạo order trong 1 transaction; test concurrent redeem bắt buộc trước khi pilot (F-06).
- **Domain:** `ComboTemplate`/`CustomerCombo`/`ComboRedemption` là entity mới → cần Gate 5 approval (single-identity pattern, ignore business key VO).
- **Kế toán:** tiền combo = thu trước (đối ứng 3387 khi giao suất, theo pattern DepositOffset đã có). Chi tiết posting chốt trong task card — không tự ý hạch toán.
- **UI:** UI Platform only; màn POS mới cần E2E spec theo Gate 4 khi implement xong.

---

## 8. Acceptance (nghiệm thu MVP)

1. Chủ quán tạo combo 10 suất giảm 10%, giới hạn 20 suất → storefront hiển thị đúng, hết 20 thì ẩn.
2. Khách mua → trả QR → xác nhận → nhận mã QR hiển thị/tải được.
3. Người bán quét mã → thấy tên/món/số dư → "Giao 1 suất" → còn 9 → order xuất hiện trong luồng POS/kitchen.
4. Quét lại đúng giao dịch đó (retry) không trừ thêm; quét thẻ lần 2 được trừ suất mới bình thường.
5. Hoàn lượt vừa trừ → số dư +1 → không hoàn được lần 2.
6. Khóa thẻ → quét báo "thẻ đã khóa"; cấp mã mới → vẫn còn đúng số dư.
7. Hết suất → quét báo hết, không trừ, không lỗi.
8. Khách quán A không quét được ở quán B (tenant isolation).
9. Khách quét thẻ bằng điện thoại của mình → trang "Combo của tôi" hiển thị đúng số dư mới sau khi trừ, hạn dùng, trạng thái quán; thẻ bị khóa → link tra báo rõ.
10. Buy-QR in tại quầy: quét camera thường → mở `/combo-buy/{id}` → mua được không cần browse storefront; template ngừng → trang báo hết, không lỗi; `?ref=` được preserve đến checkout.
11. Toàn bộ flow mua → trả → nhận suất đầu tiên chạy được trên 1 quán thật (RV) trước khi mở rộng.

---

## 9. Kế hoạch gọn

| Bước | Nội dung | Gate |
|---|---|---|
| P0 (đã xong phần lớn) | Xác nhận ownership ShopERP + chọn confirm mode (manual trước, Tingee sau) | Duyệt SRS này |
| P1 | Domain + migration + service redeem atomic + tests concurrency/idempotency | Gate 5 |
| P2 | POS redeem screen + combo admin + storefront card + mua/QR flow | Gate 4 E2E |
| P3 | Pilot 1 quán: in thẻ mẫu, bán 5–10 combo đầu | RV |

Mở rộng sau pilot (không nằm trong spec này): hoàn tiền, Tingee auto-confirm cho đơn lẻ, thẻ vô danh, báo cáo.
