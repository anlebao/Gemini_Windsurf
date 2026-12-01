# SRS — "KÉO KHÁCH VỀ SÂN NHÀ" (Pull Users to Platform) v1.0

> Status: DRAFT — chờ owner duyệt · Ngày: 2026-12-01
> Audit: `docs/AI/tasks/pull_users/pu0_codebase_audit.md` (PU-0 — bắt buộc đọc trước)
> Master plan: `docs/AI/plans/pull-users-to-platform-master-plan.md`
> Tài liệu liên quan: `docs/guides/livestream-guide.md` · `docs/design/livestream-architecture.md`

---

## 0. Bối cảnh & vấn đề

Tenant VanAn đang bán hàng qua Fanpage/TikTok/Zalo — dữ liệu khách nằm ngoài hệ thống, mỗi lần tiếp cận lại khách là trả "thuế thuật toán" MXH. Mục tiêu: **biến FB/TikTok thành phễu acquisition thuần**, kéo giao dịch + tương tác về platform (KhachLink storefront/live) — dần làm Zalo/Messenger không cần thiết.

**Bài học từ phản biện v1 (đã chấp nhận):**
- KHÔNG simulcast/kéo "người xem" — kéo **người mua tại điểm intent**. MXH = sân khấu, storefront = quầy thu ngân.
- "Tích điểm" là mồi yếu cho lần chuyển đầu — mồi phải là **delta giá trị tức thì** (giá/combo/tồn kho chỉ có trên sân nhà).
- KHÔNG chờ Zalo "tự chết" — phải hút cạn chủ động (AI trả lời nhanh hơn inbox + playbook staff).
- iOS không có web push → email là lớp re-engage **bắt buộc**, không optional.
- Kéo traffic trước khi có CDN = tự crash node live.

## 1. Mục tiêu (North-star + guardrail)

| Metric | Định nghĩa | Mục tiêu pilot |
|---|---|---|
| **% đơn sân nhà** | Đơn qua KhachLink storefront/live ÷ tổng đơn tenant | tăng đều theo tuần, ≥30% sau 4 tuần pilot |
| Opt-in rate | % khách sau đơn đầu bật push HOẶC để lại email | ≥40% |
| Re-engage reach | % khách opt-in mở push/email "shop đang live" | ≥10% |
| Quota guardrail | Live node không quá tải (viewer > capacity) | 0 sự cố giật/crash phiên live |

**KHÔNG đo:** click lẻ, lượt xem, follower — chỉ đo đơn và khách quay lại.

## 2. Phạm vi

### Trong phạm vi (SRS này)
- FR-PU1 Gate hạ tầng: CDN cho HLS segments + capacity check
- FR-PU2 Trigger "đang live" → push/email tới khách opt-in
- FR-PU3 Hot-moment opt-in (push + email) sau checkout/nhận điểm
- FR-PU4 Live-only deal (giá/combo chỉ redeem trên storefront/live)
- FR-PU5 Attribution `?ref=` + QR per-campaign/salesman + salesman dashboard lite
- FR-PU6 North-star report cho owner

### Ngoài phạm vi (ghi rõ để chống scope creep)
- KHÔNG build lại push sender/broadcast/referral engine — đã production (R5-R7)
- KHÔNG tích hợp Zalo OA / FB API / TikTok API — chiến lược này **không cần API bên thứ 3**
- KHÔNG VOD, không scheduled streams, không multi-channel chat unification
- KHÔNG thay vận hành: playbook staff/storytelling seller = tài liệu, không phải code

## 3. Persona & DoD tóm tắt (chi tiết DoD trong master plan §5)

| Vai trò | DoD cốt lõi |
|---|---|
| Buyer | Xem live MXH → vào link bio/QR → **đặt deal live-only không cần login** → opt-in push/email 1 chạm → nhận "shop đang live" lần sau → mua lại không qua FB |
| Seller | QR Larix → bấm phát → badge ĐANG PHÁT; chỉ đọc 1 script CTA; AI gánh chat sân nhà |
| Owner | Dashboard: % đơn sân nhà, opt-in rate; cài live-only deal không cần dev; broadcast push segmented (đã có) |
| Staff | Inbox handoff từ AI; playbook trả Zalo bằng link platform |
| Salesman | QR/link `?ref=code` rải MXH → thấy đơn + hoa hồng của mình |
| Shipper | Đơn sân nhà vào luồng giao hàng thường; túi/hộp có QR |

## 4. Functional Requirements

### FR-PU1 — CDN & Capacity Gate (điều kiện tiên quyết)
- FR-PU1.1: Cloudflare (hoặc tương đương) đứng trước `live.timlathay.com`, cache HLS segments (`.ts/.m4s` cacheable TTL ngắn, `.m3u8` no-store hoặc ≤2s).
- FR-PU1.2: Capacity check định lượng: load-test hoặc công thức băng thông → ngưỡng viewer an toàn sau CDN ≫500.
- FR-PU1.3: KHÔNG được kick-off chiến dịch kéo traffic trước khi PU1 pass RV.

### FR-PU2 — Trigger "đang live" (re-engage tự động)
- FR-PU2.1: Khi `OnPublishAsync` mark session Live → gửi push tới customers của tenant đó **có push subscription** (reuse `PushNotificationService.SendBulkNotificationAsync` — KHÔNG viết sender mới).
- FR-PU2.2: Rate-cap: tối đa 1 push "đang live"/tenant/6h (anti-spam — khách khoá push thì mất kênh vĩnh viễn).
- FR-PU2.3: Action URL = `/live/{id}` tuyệt đối (mở thẳng trang xem).
- FR-PU2.4: Tenant có thể tắt trigger (setting `Livestream_PushNotify`, default ON).
- FR-PU2.5: Email fallback: khách có email nhưng không push-sub → queue email (reuse `BrevoEmailService`) — Phase 2 của card, có thể tách nếu card phình.

### FR-PU3 — Hot-moment opt-in (push + email)
- FR-PU3.1: Sau checkout thành công (trang xác nhận): 1-chạm "Bật thông báo khi shop live" → gọi `subscribeToPush` + `POST /api/notifications/push/subscribe` (endpoint đã có). KHÔNG tự bật không hỏi.
- FR-PU3.2: Cùng chỗ: field email optional "nhận bill + điểm + tin live qua email" → lưu `Customer.Email` + flag `EmailOptIn` (marketing consent tách biệt transactional).
- FR-PU3.3: Prompt tương tự sau lần nhận điểm loyalty đầu tiên (điểm nóng thứ 2).
- FR-PU3.4: iOS detect (không có PushManager) → chỉ hiện email option, không hiện nút push sẽ fail.
- FR-PU3.5: Prompt không lặp quá 1 lần/30 ngày/khách (localStorage + server flag).

### FR-PU4 — Live-only deal (delta giá trị)
- FR-PU4.1: Owner đánh dấu món "live-only" khi ghim: item chỉ mua được khi session đang Live (kèm giá live nếu khác giá thường).
- FR-PU4.2: Thẻ ghim trên `/live/{id}` hiện badge "Giá live" + giá riêng; sau phiên → item biến mất hoặc về giá thường (không mua được giá live ngoài live).
- FR-PU4.3: Checkout enforce server-side: đơn chứa live-item mà session không Live → reject/strip (KHÔNG tin client).
- FR-PU4.4: Tối giản v1: chỉ "live-only availability" (không cần engine combo/flash-sale phức tạp).

### FR-PU5 — Attribution & salesman surface
- FR-PU5.1: Storefront/checkout nhận `?ref={salesmanCode}` → persist vào order (field/column mới hoặc notes convention quyết định trong card — ưu tiên column để query được) → `SalesReferral` pipeline hiện có nhận diện.
- FR-PU5.2: Trang cài đặt sinh QR/link per-salesman-code (reuse `/api/orders/order-qr?url=` — KHÔNG viết QR engine mới).
- FR-PU5.3: Salesman dashboard lite: `/my-sales` xem đơn đã attribute + hoa hồng pending/paid (đọc `SalesReferral` — KHÔNG viết lại engine hoa hồng, CoolingPeriodJob đã chạy).

### FR-PU6 — North-star report
- FR-PU6.1: Owner page (hoặc section trong dashboard hiện có): % đơn sân nhà/tổng đơn theo tuần, opt-in rate (push+email), số đơn `[Live: {id}]`, số khách quay lại.
- FR-PU6.2: Đọc từ dữ liệu có sẵn (orders + notes convention + push subscriptions + email opt-in) — KHÔNG pipeline BI mới.

## 5. Non-functional Requirements

- **NFR-1 Anti-spam:** mọi kênh re-engage có rate-cap + opt-out 1 chạm (FR-PU2.2, PU3.5). Vi phạm = mất kênh vĩnh viễn.
- **NFR-2 Consent:** push/email marketing phải opt-in tường minh; email marketing ≠ transactional (bill/order không cần consent, deal/live thì cần).
- **NFR-3 Fail-open UX:** push/email service lỗi → không chặn checkout hay live (fire-and-forget + circuit breaker như MeteringClient pattern).
- **NFR-4 Capacity guard:** PU1 phải pass trước khi bật FR-PU2 trigger (push "đang live" gây spike viewer).
- **NFR-5 Privacy:** `?ref=` chỉ chứa code, không PII; email lưu theo chuẩn Customer data hiện có.
- **NFR-6 TDD:** mọi logic mới (deal enforce, ref capture, trigger rate-cap, opt-in flags) có unit test trước code — theo convention task card.

## 6. Rủi ro & giảm thiểu

| Rủi ro | Xác suất | Giảm thiểu |
|---|---|---|
| Kéo traffic → crash live node | Cao nếu bỏ PU1 | PU1 là hard gate trước chiến dịch |
| Seller khai báo deal live-only nhưng lười đổi → tranh chấp giá | Trung | FR-PU4.3 enforce server-side, UI thể hiện rõ trạng thái |
| Push spam → khách tắt notification hàng loạt | Trung | Rate-cap 6h + chỉ push khi tenant thật sự live + opt-out dễ |
| `?ref=` bị fake (tự gán code để ăn hoa hồng) | Trung | CoolingPeriodJob 24h + order-cancel reject đã có sẵn trong referral pipeline |
| Email opt-in thấp → kênh iOS rỗng | Trung | Offer rõ giá trị ("nhận bill+điểm"), không chỉ "đăng ký nhận tin" |

## 7. Thứ tự thực thi (dependency)

```
PU1 CDN gate ──┐
               ├─→ PU2 live-push trigger (NFR-4: chỉ sau PU1)
PU3 hot opt-in ┘        │
PU4 live-only deal ─────┤  (PU4 song song độc lập, không phụ thuộc)
PU5 ref+salesman ───────┤  (độc lập)
PU6 north-star ─────────┘  (cuối — đọc dữ liệu các FR trước)
```

Pilot gate: 1 tenant (Vạn An Cafe?) chạy đủ vòng KẸP→CHỐT→KHÓA end-to-end trước khi nhân rộng.
