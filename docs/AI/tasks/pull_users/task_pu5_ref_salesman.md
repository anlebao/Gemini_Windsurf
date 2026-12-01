# TASK CARD PU5 — `?ref=` ATTRIBUTION + SALESMAN SURFACE

> Status: ⬜ TODO · SRS: FR-PU5 · Audit: P2/M3 · Độc lập
> Bài toán: salesman/CTV rải link MXH nhưng không có cách ghi nhận đơn về họ — backend referral (`SalesReferral` + `CoolingPeriodJob` 24h → hoa hồng) đã có sẵn, thiếu đường code đi vào đơn + màn hình cho salesman.
> Phạm vi: `?ref` capture → order column → QR generator per-code → `/my-sales` lite. KHÔNG đụng engine hoa hồng.

---

## 1. MỤC TIÊU

`store/{slug}?ref=ABC123` → đơn gắn `ReferralCode` → `SalesReferral` pipeline hiện có xử lý (approve + trả hoa hồng sau 24h). Salesman mở `/my-sales` thấy đơn + hoa hồng của mình.

**KHÔNG làm:** sửa CoolingPeriodJob/commission logic · multi-level affiliate · payout UI (chỉ read).

## 2. THIẾT KẾ

### 2.1 Capture `?ref`

- Storefront entry: `?ref=` → lưu `sessionStorage`/`CartState.ReferralCode` (giống pattern `?live=` → `CartState.LiveSessionId`)
- Validate: chỉ chữ-số ≤10 (format SalesmanCode) → sai thì bỏ qua im lặng
- Checkout: `CreateOrder` request += `ReferralCode` → server validate code tồn tại (lookup CommunityRole unique index) → lưu `Order.ReferralCode` (Q2: **column riêng**, migration) → `SalesReferral` tạo theo pipeline hiện có
- Anti-self-deal: customer có CommunityRole cùng code trên cùng tenant → không ghi nhận (tránh tự ăn hoa hồng)

### 2.2 QR/link generator per-code

- Settings page (admin): chọn salesman → hiển thị link `https://{domain}/store/{slug}?ref={code}` + QR qua `/api/orders/order-qr?url=` (R9 — không viết QR mới)
- Salesman tự xem mã của mình → tự sinh link (read-only, không cần admin thao tác)

### 2.3 `/my-sales` (KhachLink — salesman là CommunityRole = customer-level, KHÔNG backend login)

- Page mới cho CommunityRole có `SalesmanCode`: GET `/api/my/sales` (customer token) → list đơn `ReferralCode == myCode`: {orderId, total, status, commissionStatus, createdAt}
- Reuse quyền hạn customer-token hiện có — không role mới

## 3. FILES TẠO/SỬA

- Sửa: `Order` entity + migration (`ReferralCode` varchar 10 nullable, index) · `CreateOrder` request/handler · `CartState` · storefront entry param · settings QR section
- Tạo: `KhachLink/Pages/MySales.razor` · endpoint `/api/my/sales` · tests `ReferralAttributionTests`

## 4. TDD

- T1 `?ref=VALID` → order có ReferralCode → SalesReferral được tạo (pipeline hiện có nhận)
- T2 `?ref=INVALID` → order không ref, không crash
- T3 self-referral (code của chính customer) → không ghi nhận
- T4 `/api/my/sales` → chỉ thấy đơn code của mình (không lộ đơn code khác / tenant khác)
- T5 Ref code chỉ persist trong session (không leak sang đơn cửa hàng khác)

## 5. ACCEPTANCE CRITERIA

- [ ] AC1 Link `?ref=` → đặt đơn → `Order.ReferralCode` đúng → referral record sinh ra
- [ ] AC2 Admin sinh được QR/link per-code từ settings
- [ ] AC3 Salesman `/my-sales` thấy đúng đơn của mình + trạng thái hoa hồng
- [ ] AC4 Code fake/self → không ghi nhận, không crash
- [ ] AC5 T1-T5 pass

## 6. RV

- Tạo CommunityRole test có SalesmanCode → đặt đơn qua link `?ref=` prod → verify `Order.ReferralCode` + SalesReferral row → `/my-sales` hiển thị.
