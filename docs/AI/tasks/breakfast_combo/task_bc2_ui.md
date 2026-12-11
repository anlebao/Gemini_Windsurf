# TASK CARD BC2 — COMBO ĂN SÁNG: UI (P2 — POS + Storefront)

> Status: 📋 PLAN — chờ BC1 xanh · SRS `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` · Plan `docs/AI/plans/breakfast-combo-master-plan.md`
> Phạm vi: ShopERP POS redeem + admin combo + KhachLink storefront mua combo. UI Platform only.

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

## 4.2. Backend cần thêm (nhỏ, có thể kéo về BC1 nếu thuận tiện)
- `GET /api/public/combos/{accessCode}` (Gateway hoặc ShopERP internal — chốt trong BC0; lưu ý ledger host = ShopERP SQLite → endpoint có thể nằm ShopERP với route public riêng, hoặc Gateway proxy)
- `GET /api/customer/combos` (auth `customer_token`) cho MyCombosSection
- `GET /api/public/combo-templates/{templateId}` cho trang combo-buy (resolve tenant từ host/instance — KHÔNG tin client; template inactive → 404/"Hết combo")

## 4.3. Buy-QR flow (reuse salesman referral — KHÔNG viết attribution mới)
- `/combo-buy/{templateId}` đọc query `?ref=` → nếu có gọi `vananAppInstall.saveReferralCode` giống `Store.razor` L1449-1460 → checkout đọc `vanan_referral_code` → `Order.ReferralCode` → commission pipeline nguyên vẹn
- KHÔNG tạo QRChannel/token cho Buy-QR — revocation = `IsActive=false` / hết MaxSales

## 5. TESTS
- Component tests: nút disable khi processing · hiển thị số dư mới sau redeem · fallback nhập tay · storefront card ẩn khi hết lượt · ComboStatus render đúng số dư/thẻ khóa · MyCombosSection chỉ render khi có token · ComboBuy "Hết combo" khi template inactive/hết lượt · `?ref=` được save
- E2E spec `6_Testing/e2e-tests/` (Gate 4 — VIẾT SAU khi implement xong + build pass; Playwright isolation theo governance): mua combo → QR → confirm → redeem 1 suất trên POS → mở `/combo/{accessCode}` thấy số dư giảm · `/combo-buy/{id}` end-to-end

## 6. ACCEPTANCE
- [ ] Quét → hiển thị đúng → 1 chạm trừ → số dư mới (target vài giây thao tác)
- [ ] Gõ tay mã + tìm SĐT hoạt động khi không có camera
- [ ] Mua combo storefront end-to-end được (manual confirm POS) và khách nhận QR in/tải được
- [ ] Khách quét thẻ → `/combo/{accessCode}` hiển thị đúng số dư/hạn/trạng thái quán; thẻ khóa báo rõ; endpoint public không lộ SĐT/địa chỉ
- [ ] `MyCombosSection` hiển thị combo của khách đã định danh thiết bị
- [ ] Buy-QR in được từ `/pos/combos`, quét → `/combo-buy/{id}` → mua end-to-end; `?ref=` attribution chạy pipeline sẵn có (không viết code mới)
- [ ] UI Platform components, không custom CSS mới ngoài tokens
- [ ] Component tests PASS · build ShopERP + KhachLink PASS · guard-check PASS
