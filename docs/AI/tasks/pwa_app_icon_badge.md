# Task BADGE-01: PWA app icon badge — hiện số thông báo chưa đọc trên icon KhachLink

> **Nguồn:** user request 2026-12-13 (muốn badge count như Zalo để thúc đẩy user mở app) · **Mode:** ANALYZE → IMPLEMENT · **Ưu tiên:** trung bình (engagement feature, không block flow hiện tại)

## 1. MỤC TIÊU
Khi khách có thông báo chưa đọc → icon PWA KhachLink đã cài hiện số (vd `3`). Khi user đọc hết / mở trang Notifications và đọc xong → badge biến mất. Cơ chế: **Badging API** (`navigator.setAppBadge(n)` / `clearAppBadge()`).

## 2. AUDIT — TRẠNG THÁI HIỆN TẠI (đã verify 2026-12-13)

### Đã sẵn sàng
- **Manifest installable**: `display: standalone`, icons 192/512 + maskable, `id`, `scope`. → `5_WebApps/KhachLink/wwwroot/manifest.json`
- **SW push handler**: `push` + `notificationclick` đầy đủ (prefs sound/vibrate qua Cache API, click tracking beacon). → `service-worker.js:752-819`
- **Push subscription flow**: `pwa.js` có `pushManager.subscribe/unsubscribe`, prefs lưu Cache API. → `js/pwa.js:474-517`
- **Unread count sẵn cả 2 chiều**:
  - Service: `INotificationCenterService.UnreadCountForCustomerAsync(customerId)` / `UnreadCountForOwnerAsync(tenantId)`
  - API: `GET /api/v1/notifications/customer/unread-count` (X-Customer-Token), `GET .../owner/unread-count` (staff JWT) → `2_Gateway/Controllers/NotificationsController.cs`
  - Client: `NotificationHttpService.GetUnreadCountAsync` đã có, `MainLayout.razor` đã hiện unread dot trong app.

### Còn thiếu (gap)
1. Push payload **không chứa unreadCount** — 3 payload builders trong `3_CoreHub/Services/PushNotificationService.cs`: `CreateOrderStatusPayload` (~L394), `CreateLoyaltyPointsPayload` (~L214), `CreateCampaignPayload` (~L375).
2. SW `push` handler **không gọi `setAppBadge`**.
3. Client **không gọi `clearAppBadge`** khi user đọc hết (`Notifications.razor` MarkAllRead/OpenItem, hoặc app resume).

### Lưu ý platform
- Android Chrome/Edge + Windows/macOS installed PWA: hỗ trợ tốt.
- iOS: chỉ ≥16.4 VÀ đã Add to Home Screen; badge chỉ cập nhật khi push đến (SW awake) — không fetch được khi app đóng nếu không có push.
- `'setAppBadge' in navigator` guard bắt buộc (fallback silent).

## 3. THIẾT KẾ ĐỀ XUẤT

### Bước 1 — Backend: gửi kèm unreadCount trong payload
- Trong `PushNotificationService`, sau `CreateDeliveryRecordAsync` → gọi `UnreadCountForCustomerAsync(customerId)` (hoặc query trực tiếp count `PushNotificationDeliveries` IsRead=false — delivery vừa tạo đã count sẵn) → nhét `unreadCount` vào payload (top-level + `data.unreadCount`).
- Áp cho cả 3 send path: order status, loyalty, bulk/campaign.
- Chú ý: bulk loop per-customer — count query 1 lần/customer là OK (đã có index IsRead theo customer? verify `PushNotificationDeliveryConfiguration`).

### Bước 2 — SW: set badge khi push đến
```js
// trong push handler, sau parse payload:
if ('setAppBadge' in navigator) {
  const n = parsed?.unreadCount ?? parsed?.data?.unreadCount;
  if (typeof n === 'number') event.waitUntil(navigator.setAppBadge(n).catch(() => {}));
}
```
- Merge vào `prefsPromise` chain, cùng `event.waitUntil` với `showNotification`.
- **Bump cache version** `v33-js-swr → v34-...` theo convention (sửa service-worker.js + có thể pwa.js → client cũ phải re-fetch).

### Bước 3 — Client: clear/set badge khi đồng bộ trạng thái đọc
- JS helper trong `pwa.js` (hoặc file riêng): `window.vananBadge.set(n)` / `.clear()` — check `'setAppBadge' in navigator`.
- Gọi sau các điểm thay đổi unread count trong `Notifications.razor`:
  - `MarkAllRead` thành công → `clear()`
  - `OpenItem` mark read → set(unread-1) hoặc refetch `GetUnreadCountAsync` rồi set
  - `LoadData` xong → set(count chưa đọc trong `_items`) — tự heal nếu badge lệch.
- MainLayout nơi đã có unread count → đồng bộ badge luôn tại đó (single place nếu feasible).

### Bước 4 — Edge cases
- User đọc trên thiết bị A → badge thiết bị B chỉ cập nhật khi push tiếp theo hoặc khi B mở app + LoadData set lại. Chấp nhận được (giống Zalo hành xử tương tự).
- Guest/chưa login: không có customer token → không có badge (đúng).

## 4. PHẠM VI
- **IN:** KhachLink customer notifications (PWA installed).
- **OUT:** Owner/staff badge (ShopERP chưa là PWA-installed flow), native push parity iOS <16.4, badge khi không có push subscription (không thể — cần push để wake SW).

## 5. TESTS + RV
- [ ] Unit: payload builder chứa `unreadCount`; service gọi count 1 lần/push.
- [ ] RV prod (Android Chrome installed PWA): trigger push → icon hiện số = unread; mở app → Notifications → đọc hết → icon mất badge.
- [ ] RV iOS ≥16.4 installed PWA (nếu có máy test).
- [ ] Verify không crash khi `setAppBadge` unsupported (desktop tab không install).

## 6. FILES DỰ KIẾN ĐỤNG
- `3_CoreHub/Services/PushNotificationService.cs` — thêm unreadCount vào 3 payload + count query.
- `5_WebApps/KhachLink/wwwroot/service-worker.js` — setAppBadge + bump cache v34.
- `5_WebApps/KhachLink/wwwroot/js/pwa.js` — `vananBadge` helper.
- `5_WebApps/KhachLink/Pages/Notifications.razor` (+ có thể `Components/Layout/MainLayout.razor`) — gọi helper đồng bộ badge.

## 7. STATUS
- 2026-12-13: card tạo sau audit code.
- 2026-12-13: **IMPLEMENTED (TDD)** — approved + implemented cùng ngày:
  - `PushNotificationService`: inject `INotificationCenterService?` (optional, graceful); tất cả 8 send path giờ tạo delivery record TRƯỚC khi build payload → `unreadCount` (top-level + `data.unreadCount`) gồm cả thông báo vừa tạo. 8 payload builders → `internal static` + tham số `int? unreadCount` (testable qua InternalsVisibleTo).
  - `service-worker.js`: push handler gọi `navigator.setAppBadge(unreadCount)` / `clearAppBadge` khi count=0; cache bump v33 → `v34-app-badge`.
  - `pwa.js`: `window.vananBadge.set(n)` / `.clear()` helper (guard `'setAppBadge' in navigator`).
  - `Notifications.razor`: `SyncAppBadge()` sau `LoadData` + `OpenItem` mark-read (self-heal badge lệch).
  - `MainLayout.razor`: `RefreshUnreadAsync` (poll 60s) đồng bộ badge khi count đổi.
  - Tests: 5 case BADGE-01 mới trong `PushNotificationFanOutTests` — 32/32 pass. Build KhachLink pass, `node --check` SW + pwa.js pass.
  - Note: Moq/Castle không khớp optional ctor param → các Mock<PushNotificationService> trong tests truyền đủ 6 args.
  - **Chưa RV prod** — cần deploy rồi test trên installed PWA (Android Chrome / iOS ≥16.4).
- 2026-12-13: **+ "Duy trì trạng thái đăng nhập" (sliding renewal)** — badge chỉ hữu ích khi user còn session:
  - `ShopERP/Controllers/CustomerIdentityController`: `POST /api/customer-identity/token/refresh` — token hợp lệ → token 30 ngày mới.
  - `Gateway/Controllers/CustomerIdentityController`: forward `token/refresh`, 503 retryable khi ShopERP down.
  - `CustomerAuthHttpService.RefreshTokenAsync` — phân biệt 401 (token thật sự hết hạn) vs lỗi tạm thời.
  - `MainLayout.razor`: refresh token mỗi app start → user hoạt động không bao giờ chạm hạn 30d.
  - `Profile.razor`: chỉ xoá `customer_token` khi 401/403; 5xx/network/HTML fallback → `_sessionError` + nút "Thử lại" (fix logout oan trong deploy window).
  - Build KhachLink + ShopERP + Gateway: pass.
- 2026-12-14: **DEPLOYED + RV — CLOSED**:
  - Push `f91bb8e6` → CD Multi-VPS success. CI đỏ chỉ vì `AM-S24 impersonation` — flake pre-existing (fail y hệt commit trước), unrelated.
  - RV server-side (`diemthuong2.khachvip.online` + VPS vanan-shop-a): SW `v34-app-badge` live ✓; `token/refresh` → 401 đúng ✓; ShopERP+Gateway chạy image `f91bb8e6` ✓; push thật 00:09 → delivery rows `IsRead=0` tạo đúng trong SQLite ShopERP ✓.
  - **Finding prod:** push `0/1 sent` — subscription `95ffe337` hết hạn (`WebPushException: unsubscribed or expired` 410). Device phải re-subscribe (Profile → tắt/bật lại push) → sau đó badge hiện đúng (user xác nhận).
  - **Platform limitation (accepted):** Android Chrome chỉ hiện **chấm đỏ**, KHÔNG hiện số — launcher quyết định, Badging API không override được. Số thật chỉ có trên Windows/macOS installed PWA + iOS ≥16.4. Không khắc phục được ở tầng web; cần native wrapper (Capacitor/TWA + ShortcutBadger) nếu muốn số trên Android.
  - **Tech debt phát hiện (OUT of scope, ghi nhận):** single-send paths (order/loyalty/promo) không soft-delete subscription 410/404 — chỉ bulk path có. Sub chết sẽ fail lặp mỗi push + `push/status` vẫn báo `enabled:true`.
