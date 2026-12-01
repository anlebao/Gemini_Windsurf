# TASK CARD PU3 — HOT-MOMENT OPT-IN (PUSH + EMAIL)

> Status: ⬜ TODO · SRS: FR-PU3 · Audit: P1/P3
> Bài toán: opt-in push hiện giấu trong Profile settings → gần như không ai bật → PU2 broadcast/trigger gửi cho không ai. Phải hỏi đúng "lúc nóng": sau checkout thành công + lần nhận điểm đầu.
> Phạm vi: KhachLink (order-confirm + loyalty moment) + Customer.EmailOptIn + migration. KHÔNG đổi subscribe endpoint (đã có).

---

## 1. MỤC TIÊU

Sau khi đặt hàng xong, khách thấy card: "🔔 Bật thông báo — biết ngay khi shop live/có deal" + field "Email nhận bill & điểm". 1 chạm = xong. iOS (không PushManager) chỉ hiện email.

**KHÔNG làm:** đổi `POST /api/notifications/push/subscribe` (giữ nguyên) · email template engine · double-opt-in (v1 single opt-in + link unsub).

## 2. THIẾT KẾ

### 2.1 Component `OptInPrompt` (KhachLink, reuse 2 điểm)

- Props: `ShowPush` (detect `PushManager`+SW), `ShowEmail`, `OnDone`
- Push path: `vananPWA.subscribeToPush()` (đã có) → POST subscribe (đã có) → success state "Đã bật — shop live là bạn biết ngay"
- Email path: input → validate → `PUT /api/customers/me` hoặc endpoint mới `POST /api/notifications/email-optin` `{email}` → lưu `Customer.Email` + `EmailOptIn=true`
- iOS detect: không `PushManager` → ẩn nút push (FR-PU3.4) — **không hiện nút sẽ fail**
- Guard lặp (FR-PU3.5): localStorage `optin_prompted_{customerId}` + server check `EmailOptIn`/has-sub → đã có đủ thì không render

### 2.2 Điểm chèn

| Điểm | Trigger | Ghi chú |
|---|---|---|
| Order confirm page | sau `CreateOrder` success — màn hình xác nhận | Điểm nóng #1 (vừa có giao dịch) |
| Loyalty first-accrue | sau lần hiện "bạn vừa được X điểm" đầu tiên | Điểm nóng #2 |

### 2.3 Schema

- `Customer.Email` — check đã có column chưa (grep `Email` trong CustomerAggregate trước khi implement); `EmailOptIn` bool + `EmailOptInAt` — migration.
- Endpoint: tìm endpoint update customer hiện có; nếu không có → `POST /api/notifications/email-optin` trong `NotificationsController` (đúng chỗ, customer-token auth giống push/subscribe).

## 3. FILES TẠO/SỬA

- Tạo: `5_WebApps/KhachLink/Components/OptInPrompt.razor` · tests email-optin endpoint
- Sửa: order-confirm page (tên thật — locate khi implement, gần `?live=` flow) · `NotificationsController` += email-optin · `Customer` entity + DTO + migration · Profile.razor giữ toggle hiện có (single source status)

## 4. TDD

- T1 email-optin: token hợp lệ + email hợp lệ → Email + EmailOptIn lưu đúng
- T2 email sai format → 400; token sai → 401
- T3 idempotent: opt-in 2 lần → vẫn 1 record state đúng
- T4 (UI logic — nếu testable): iOS-no-PushManager → component ẩn push

## 5. ACCEPTANCE CRITERIA

- [ ] AC1 Checkout xong → card opt-in hiện (không block flow)
- [ ] AC2 Bấm bật push → subscription persist (row mới) → nút chuyển trạng thái đã bật
- [ ] AC3 Nhập email → `Customer.EmailOptIn=true`
- [ ] AC4 Khách đã opt-in đủ → card không hiện lại (30 ngày)
- [ ] AC5 iOS Safari → chỉ thấy email, không thấy nút push

## 6. RV

- Pilot: đặt đơn test trên prod → card hiện → bật push trên Android → verify row subscription + nhận push test từ `/api/push/send`; iOS Safari → chỉ email.
