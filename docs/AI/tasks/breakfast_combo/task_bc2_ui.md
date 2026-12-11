# TASK CARD BC2 — COMBO ĂN SÁNG: UI (P2 — POS + Storefront)

> Status: ✅ CODE DONE `1edd7da0` (2026-12-12, local — chờ push/deploy; T15–T34 TDD green 39 ShopERP.Tests + 9 Core.Tests · guard-check PASS · E2E `combo-flow.spec.ts` viết xong, chạy lại sau deploy) — BC1 DONE+DEPLOYED (`26999b96`) · SRS `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` · Plan `docs/AI/plans/breakfast-combo-master-plan.md`
> Phạm vi: ShopERP POS redeem + admin combo + combo API (host **ShopERP**) + KhachLink storefront/status/buy pages. UI Platform only.
>
> **TDD bắt buộc (như BC1):** viết test T15–T38 (§5) TRƯỚC, xem fail, mới implement. Không implement endpoint/component chưa có test.
>
> **Quyết định đã chốt qua code review (không tranh luận lại):**
> - **Host API = ShopERP.** KhachLink gọi qua YARP route có sẵn `{gateway}/shoperp/{**}` → ShopERP `{**}` (appsettings.json `shoperp-route`). ZERO code Gateway mới. Limitation: 1 ShopERP instance/tenant — đủ cho pilot.
> - **POS pages dùng IComboService in-proc** (Blazor Server, như Scan.razor dùng IGuardService) — KHÔNG cần HTTP endpoint cho POS.
> - **Manual confirm KHÔNG qua NATS:** `PaymentConfirmedSubscriber` chỉ bắt Tingee/Gateway webhook. Manual confirm đi qua `OrderService.ConfirmPaymentAsync` in-proc (`Payment.razor:412`, `Orders/Detail.razor:577`) → **phải gọi `IComboService.ActivateAfterPaymentAsync(orderId)` sau mỗi ConfirmPaymentAsync thành công** ở 2 call-site đó (idempotent, no-op với order thường — rẻ).
> - **Purchase register-before-QR:** đăng ký combo PHẢI xong trước khi khách thấy QR trả tiền; endpoint purchase đồng thời check order đã Paid → activate ngay (chống race Tingee webhook nhanh).
> - **SoldCount++ ngay lúc tạo purchase** (đã implement) → đơn bỏ dở chiếm lượt. Quyết định: pending TTL **24h** → lazy-expire (`Status=Expired` + `SoldCount--`) khi đọc template/purchase — implement `ExpirePendingAsync` gọi trong ListTemplates/CreatePurchase.

---

## 1. MỤC TIÊU
1. `5_WebApps/ShopERP/Components/Pages/POS/ComboRedeem.razor` — `/pos/combo-redeem`
2. `5_WebApps/ShopERP/Components/Pages/POS/Combos.razor` — `/pos/combos` (template + combo đã bán)
3. Storefront combo section — KhachLink `Store.razor` (sau header, trước menu — take-away layout đã có)
4. Flow mua: `ComboPurchase` order → `QrPaymentModal` → màn xác nhận hiển thị QR + tải ảnh thẻ
5. **`ComboStatus.razor` — `/combo/{accessCode}`** (KhachLink, public anonymous): số dư, hạn dùng, trạng thái quán, vài lần nhận gần nhất + endpoint `GET /api/public/combos/{accessCode}` (Gateway, rate-limit)
6. `MyCombosSection` trên Profile KhachLink — resolve `customer_token` → list combo của Customer (pattern `MyConversationsSection`)
7. **`ComboBuy.razor` — `/combo-buy/{templateId}`** (KhachLink, public): trang mua rút gọn cho Buy-QR in tại quầy — hiển thị combo → tên+SĐT → `QrPaymentModal`, preserve `?ref=` → checkout; template ngừng/hết → "Hết combo"
8. Nút "In QR bán hàng" trên `/pos/combos` — QR PNG của URL buy (reuse `QrCodeService.GenerateQRCode` — generic, xác nhận host ở A7-BC0)

## 2. POS REDEEM (`/pos/combo-redeem`)
- Reuse `wwwroot/js/lib/qr/html5-qrcode.min.js` + `qr-scanner.js` (pattern init/dispose lấy từ `Guard/Scan.razor.cs` — Blazor Server, verify A3 của BC0)
- Ô nhập tay mã + tìm theo SĐT/tên (fallback khi camera hỏng)
- Sau quét: card to — tên khách, món, số suất còn → nút **[Giao 1 suất]** lớn → kết quả + âm thanh thành công/thất bại
- Nút nhỏ "Hoàn lượt vừa rồi" (chỉ redemption mới nhất cùng phiên) + lý do
- Quét **không tự trừ**; disable nút khi đang xử lý; đổi khách = reset state
- Client giữ `IdempotencyKey` per phiên-xác-nhận (guid mới mỗi lần bấm Giao)

## 3. COMBO ADMIN (`/pos/combos`)
- Form tạo template 5 trường: Tên · Món (dropdown Products) · Số suất · Giá combo (hiển thị % giảm so với giá lẻ × N, readonly tính ra) · Số combo tối đa · Hạn dùng (ngày, tùy chọn)
- Template đã có gói bán → chỉ cho ẩn/ngừng bán, không sửa
- Danh sách combo đã bán: khách/SĐT · còn X/N suất · trạng thái · nút Khóa / Cấp mã mới / In thẻ lại

## 4. STOREFRONT (KhachLink)
- Section card "🎁 Combo khách quen" hiển thị khi tenant có template IsActive còn MaxSales — reuse pattern section storefront + `KhachLinkNavFlags`/capability nếu cần flag
- Mua: reuse checkout take-away (tên + SĐT, không bắt đăng ký) → order `ComboPurchase` → `QrPaymentModal`
- Sau confirm: màn xác nhận QR to + nút "Tải ảnh thẻ" + hướng dẫn "Đưa mã này khi đến quán — quét để xem số suất còn lại"
- Hết lượt bán (SoldCount ≥ MaxSales) → ẩn card hoặc hiển thị "Hết combo"
- **QR encode URL** `https://{shop-domain}/combo/{accessCode}` — một mã phục vụ 2 phía: POS bóc code để trừ, khách quét để xem

## 4.1. COMBO STATUS PAGE (`/combo/{accessCode}` — public anonymous)
- Endpoint `GET /api/public/combos/{accessCode}` — theo pattern `PublicOrdersController.GetPublicOrder`: anonymous, trả số dư/hạn/trạng thái/vài redemption gần nhất + trạng thái mở cửa quán; **KHÔNG trả SĐT/địa chỉ khách**; rate-limit theo IP + code
- Page `ComboStatus.razor`: số dư chữ to + hạn dùng + "Quán: Đang mở/nghỉ" + lịch sử nhận gần; thẻ khóa → báo "Thẻ đã khóa — liên hệ quán"
- `MyCombosSection` trên Profile: chỉ render khi có `customer_token`; gọi API resolve Customer → list combos; không đăng nhập vẫn dùng được Option A (quét thẻ)

## 4.2. Backend cần thêm — TẤT CẢ trên ShopERP, public qua `/shoperp/` YARP route
- `POST /api/combo-purchases` — `{templateId, orderId, name, phone}` → find-or-create guest Customer (theo phone, reuse pattern POS) → `CreatePurchaseAsync` → nếu order đã Paid → `ActivateAfterPaymentAsync` ngay → trả `{accessCode, statusUrl}`. Anonymous + rate-limit; **idempotent theo orderId** (gọi lại → trả combo cũ, KHÔNG SoldCount++ lần 2)
- `GET /api/public/combo-templates` — list template IsActive còn lượt (cho storefront section)
- `GET /api/public/combo-templates/{templateId}` — cho `/combo-buy`; inactive/hết lượt → 404 + flag `soldOut`
- `GET /api/public/combos/{accessCode}` — số dư/hạn/status/trạng thái mở cửa quán + vài redemption gần; **KHÔNG trả SĐT/địa chỉ**; rate-limit IP+code
- `GET /api/customer/combos` — auth `X-Customer-Token` → combos của customer (cho MyCombosSection)
- In QR: reuse endpoint QR có sẵn `/api/orders/order-qr?url=` (đang dùng cho `LiveControl.razor`) hoặc `IQrCodeService` in-proc — KHÔNG viết renderer mới. Public base URL của thẻ/buy link theo config (precedent `AssistantLink__PublicBaseUrl`, default `https://shopai.timlathay.com`)

## 4.3. Buy-QR flow (reuse salesman referral — KHÔNG viết attribution mới)
- `/combo-buy/{templateId}` đọc query `?ref=` → nếu có gọi `vananAppInstall.saveReferralCode` giống `Store.razor` L1449-1460 → checkout đọc `vanan_referral_code` → `Order.ReferralCode` → commission pipeline nguyên vẹn
- KHÔNG tạo QRChannel/token cho Buy-QR — revocation = `IsActive=false` / hết MaxSales

## 4.4. Purchase orchestration (KHÉP KÍN flow — BC1 chỉ có service, chưa có caller)
1. Khách submit form (tên+SĐT) trên `/combo-buy` hoặc storefront → KhachLink tạo order qua checkout hiện có (Gateway, `SourceType="checkout"` — KHÔNG thêm "combo" vào whitelist, theo D2) → nhận `orderId`
2. Ngay sau tạo order: `POST /shoperp/api/combo-purchases` → pending `CustomerCombo` gắn `PurchaseOrderId=orderId` → trả `accessCode` + `statusUrl=/combo/{accessCode}`
3. Hiển thị `QrPaymentModal` (Tingee nếu tenant có `PaymentProviderConfig`, manual confirm nếu không) — **chỉ sau bước 2 thành công**
4. Paid (Tingee webhook → NATS subscriber, hoặc manual → hook tại ConfirmPaymentAsync call-sites) → `ActivateAfterPaymentAsync` → màn xác nhận: QR to (`statusUrl`) + "Tải ảnh thẻ" (canvas client-side: QR + tên combo + số suất, không cần server render) + hướng dẫn
- Đánh dấu đơn mua combo trong Order (vd notes `[COMBO:{templateId}]` hoặc orderType) để POS/accounting nhận diện — chốt cách mark khi implement, KHÔNG đổi SourceType whitelist

## 5. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT (như BC1)
Project: endpoint/service → `VanAn.ShopERP.Tests` (SQLite in-memory thật, pattern ComboServiceTests) · POS bUnit → `VanAn.ShopERP.Tests/Components` · KhachLink bUnit → `VanAn.Core.Tests` (đã có bunit). Chạy local TRƯỚC push — smoke đã auto-escalate khi chạm Domain/schema.

### 5.1. Endpoint/service tests (VanAn.ShopERP.Tests — viết trước)
| # | Test |
|---|---|
| T15 | `POST /api/combo-purchases` happy path → pending CustomerCombo + accessCode + statusUrl, SoldCount+1 |
| T16 | Idempotent theo orderId: POST 2 lần cùng orderId → cùng combo, SoldCount chỉ +1 |
| T17 | Template inactive / SoldCount=MaxSales → lỗi rõ (không tạo combo) |
| T18 | Race mua lượt cuối: 2 POST đồng thời template MaxSales=1 → đúng 1 thành công |
| T19 | Order đã Paid trước khi đăng ký → purchase endpoint activate ngay (race Tingee) |
| T20 | `ExpirePendingAsync`: pending >24h unpaid → Expired + SoldCount--; pending <24h giữ nguyên |
| T21 | `GET /api/public/combos/{code}` → đúng số dư/hạn/status/lần nhận gần; **assert JSON không có phone/address field** |
| T22 | Mã sai → 404; thẻ Locked → status locked (không crash); redemption list không lộ PosUserId nhạy cảm |
| T23 | `GET /api/customer/combos` không token → 401; token đúng → chỉ combo của customer đó (isolation) |
| T24 | `GET /api/public/combo-templates/{id}` inactive → 404; active hết lượt → available=false |
| T25 | Integration: `RedeemAsync` → Order tạo `PaidByComboId` + Paid + item giá 0 → order query được trong POS/kitchen flow cùng context |
| T26 | Manual path: gọi `ActivateAfterPaymentAsync` sau ConfirmPayment giả lập → combo Pending→Active (tương đương hook UI) |

### 5.2. Component tests (bUnit — viết cùng/before UI)
| # | Test |
|---|---|
| T27 | ComboRedeem: nút [Giao 1 suất] disable khi processing; sau redeem hiển thị số dư mới |
| T28 | ComboRedeem: fallback nhập tay + tìm SĐT; đổi khách → reset state; nút Hoàn chỉ sau redeem |
| T29 | Combos admin: % giảm tính đúng readonly; SoldCount>0 → không cho sửa (chỉ ẩn/ngừng) |
| T30 | Storefront: card combo ẩn khi hết lượt/inactive |
| T31 | ComboStatus: render số dư/hạn/"Quán đang mở"; thẻ khóa → thông báo rõ |
| T32 | MyCombosSection: không render khi thiếu customer_token; có token → list |
| T33 | ComboBuy: template inactive/hết → "Hết combo"; `?ref=` → saveReferralCode được gọi |
| T34 | Màn success: QR encode đúng `/combo/{accessCode}` + nút tải ảnh |

### 5.3. E2E (Gate 4 — SAU khi implement + build xanh)
- Spec `6_Testing/e2e-tests/combo-*.spec.ts`: mua storefront → QR → manual confirm POS → redeem 1 suất → `/combo/{code}` số dư giảm · `/combo-buy/{id}` end-to-end · thẻ khóa báo lỗi.

## 6. ACCEPTANCE
- [ ] Quét → hiển thị đúng → 1 chạm trừ → số dư mới + order kitchen (PaidByCombo, giá 0) xuất hiện
- [ ] Gõ tay mã + tìm SĐT hoạt động khi không có camera
- [ ] Mua combo end-to-end cả 2 mode: Tingee webhook (nếu provisioned) VÀ manual confirm POS — cả 2 đều activate
- [ ] Đăng ký purchase trước khi khách thấy QR; pending >24h unpaid tự expire + giải phóng lượt
- [ ] Khách quét thẻ → `/combo/{accessCode}` đúng số dư/hạn/trạng thái quán; thẻ khóa báo rõ; JSON public không lộ SĐT/địa chỉ
- [ ] `MyCombosSection` hiển thị combo của khách đã định danh
- [ ] Buy-QR in được từ `/pos/combos`, quét → `/combo-buy/{id}` → mua end-to-end; `?ref=` attribution pipeline sẵn có
- [ ] UI Platform components, không custom CSS mới ngoài tokens
- [ ] **T15–T34 viết trước + PASS local** (ShopERP.Tests + Core.Tests) · build ShopERP + KhachLink PASS · guard-check PASS · E2E spec PASS (Gate 4)
- [ ] Nếu đụng Domain/EF config/migration → `SharedSchemaParityTests` PASS (smoke đã auto-check)
