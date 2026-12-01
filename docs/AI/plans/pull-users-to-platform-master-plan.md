# MASTER PLAN — "KÉO KHÁCH VỀ SÂN NHÀ" (Pull Users to Platform)

> SRS: `docs/specs/SRS_PullUsers_ToPlatform_v1.0.md` · Audit: `docs/AI/tasks/pull_users/pu0_codebase_audit.md`
> Ngày: 2026-12-01 · Trạng thái: DRAFT chờ duyệt
> Chiến lược: **KẸP — CHỐT — KHÓA**: MXH = sân khấu (acquisition), storefront = quầy thu ngân (conversion), giao dịch đầu = cái khóa (retention qua push/email/điểm).

---

## 1. Nguyên tắc kiến trúc (từ phản biện + audit)

1. **Không build lại thứ đã có** — push sender, broadcast segment, referral commission, AI chat, loyalty, QR endpoint đều production. Plan này = nối dây + lấp 5 gap.
2. **Delta giá trị trước, kênh sau** — không có live-only deal thì kéo link vô nghĩa.
3. **iOS không có web push** → email re-engage là bắt buộc song song, không phải nice-to-have.
4. **Capacity trước traffic** — PU1 gate cứng trước khi bật trigger kéo viewer.
5. **Đo bằng đơn, không đếm click** — north-star = % đơn sân nhà.

## 2. Waves & task cards

| Wave | Task card | Nội dung | Phụ thuộc | Effort |
|---|---|---|---|---|
| **PU1 — Gate** | `task_pu1_cdn_capacity_gate.md` | **Load test → resize e2-medium (+$13.6/th) → BunnyCDN CNAME khi cần** — impact tối thiểu, không move DNS zone | — | S (ops) |
| **PU2** | `task_pu2_live_push_trigger.md` | `OnPublish` → push/email tới subscribers, rate-cap 6h, setting tắt | PU1, R5/R8 | M |
| **PU3** | `task_pu3_hot_optin.md` | Push+email opt-in sau checkout + lần nhận điểm đầu; iOS→email-only; `Customer.EmailOptIn` | R5/R8 | M |
| **PU4** | `task_pu4_live_only_deal.md` | Pinned item flag live-only (+giá live), enforce server-side lúc checkout | R1 | M |
| **PU5** | `task_pu5_ref_salesman.md` | `?ref=` capture → order attribution; QR/link per-code; salesman `/my-sales` lite | R7/R9 | M |
| **PU6** | `task_pu6_northstar_report.md` | Owner report: % đơn sân nhà, opt-in rate, đơn [Live:], repeat rate | PU2-PU5 | S |

**Thứ tự khuyến nghị thực thi:** PU1 → (PU4 ∥ PU3) → PU2 → PU5 → PU6 → pilot gate.
- PU4+PU3 song song được (không đụng nhau); PU2 sau PU1 (NFR-4) và nên sau PU3 (có subscriber mà push).
- PU5 độc lập hoàn toàn — có thể chạy sớm nếu ưu tiên kênh CTV.
- PU6 cuối vì đọc data của các FR trước; nhưng schema query nên thiết kế sớm để PU3/PU5 ghi đúng field.

## 3. Quyết định mở (cần owner chốt trước khi implement)

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Live-only deal enforce ở đâu: chỉ availability hay cả giá riêng? | **Availability only v1** — giá riêng thêm field `LivePrice` nếu pilot cần; đừng build combo engine |
| Q2 | `?ref=` lưu đơn ở đâu? | **Column `ReferralCode` trên order** (query được) — KHÔNG nhét notes như `[Live:]` |
| Q3 | Push "đang live" gửi cho ai? | Customer của tenant có active push-subscription (đã opt-in) — không gửi khách lạ |
| Q4 | Email marketing consent tách transactional? | **Có** — `Customer.EmailOptIn` (bool) riêng; bill/đơn vẫn gửi transactional |
| Q5 | CDN chọn gì? | **CHỐT: đo trước → resize e2-medium (+$13.6/th) → BunnyCDN CNAME (~$14/th, giữ URL, không move zone)** — CF Free move zone chỉ là bước cuối khi scale ổn định |
| Q6 | First-scan QR reward có vào scope PU5? | **Defer** — nice-to-have, đánh giá sau pilot |
| Q7 | Pilot tenant? | Vạn An Cafe (đã từng làm pilot mọi feature) |

## 4. DoD tổng (pilot gate — phải pass hết)

1. Tenant pilot live TikTok/FB nói script CTA → ≥1 khách qua bio/QR vào `/live/{id}` hoặc storefront
2. Khách đặt được **live-only deal** mà không đăng nhập; đơn gắn `[Live: {id}]`
3. Sau checkout khách thấy opt-in prompt → bật push HOẶC để email
4. Lần live sau: khách opt-in nhận push/email "shop đang live" → mở → vào trang live ≤2 chạm
5. Owner mở report thấy % đơn sân nhà + opt-in rate thật
6. Live node không sự cố trong suốt chiến dịch (CDN chịu tải)
7. Salesman (nếu có): rải `?ref=` link → đơn attribute đúng → `/my-sales` thấy đơn + hoa hồng

## 5. File surface dự kiến (per wave — chi tiết trong task card)

- PU1: `docker-compose.livestream.yml` · nginx conf vanan-live · DNS/CF dashboard · RV script `livestream-infra-sweep.mjs` += CDN checks
- PU2: `LivestreamService.OnPublishAsync` (hook điểm kích hoạt) · `PushNotificationService` (reuse) · `BrevoEmailService` (reuse) · `ShopFeatureSettingsEntity.Livestream_PushNotify` · tests rate-cap
- PU3: KhachLink order-confirm page · `Customer.Email`/`EmailOptIn` (+migration ShopERP PG? — check schema store: Customer ở Gateway PG) · `pwa.js` (đã có subscribeToPush) · iOS detect · re-prompt guard
- PU4: `LivestreamSessionEntity.PinnedItems` snapshot (thêm flag per item) · `LivestreamsController` pin API · KhachLink `/live/{id}` thẻ badge · checkout validation (Gateway order create — enforce session Live)
- PU5: order `ReferralCode` column + migration · storefront `?ref` capture (CartState/sessionStorage) · settings page QR per-code · `/my-sales` page + API đọc `SalesReferral`
- PU6: Owner report page/section + query service (đọc orders/subscriptions/opt-ins)

## 6. RV & governance

- Mỗi card có RV section riêng (convention repo); sweep `livestream-infra-sweep.mjs` mở rộng cho PU1.
- Push/email: **không gửi thật trong test** — fake `IPushNotificationService`/`IEmailService`; RV production chỉ verify 1 subscriber thật (máy dev).
- Secrets: không hardcode VAPID private key — đã trong env compose; email Brevo key đã có.
- Domain integrity: `Customer.EmailOptIn` + order `ReferralCode` = field mới trên entity hiện có — theo Single-Identity rule, chỉ thêm column, không chạm business key.
