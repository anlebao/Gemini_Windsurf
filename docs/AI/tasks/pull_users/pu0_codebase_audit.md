# PU-0 — CODEBASE AUDIT: "KÉO KHÁCH VỀ SÂN NHÀ"

> Audit date: 2026-12-01 · Chiến lược: `docs/specs/SRS_PullUsers_ToPlatform_v1.0.md`
> Mục đích: phân loại REAL (production) / PARTIAL (có nhưng chưa đủ) / MISSING — trước khi viết task card, tránh build lại thứ đã có.
> Phương pháp: grep + đọc code thật, KHÔNG suy đoán. Mọi claim có file tham chiếu.

---

## A. REAL — đã production, tái dùng nguyên

| # | Năng lực | Bằng chứng code | Dùng cho |
|---|---|---|---|
| R1 | Guest xem live không login + thẻ ghim ≤5 + đơn gắn `[Live: {id}]` | KhachLink `/live/{id}` hls.js · `CartState.LiveSessionId` → checkout notes | B1/B2 funnel |
| R2 | Loyalty: điểm + tier + `/my-loyalty` + cross-tenant total | `MyStoresResult {stores, totalPointBalance}` · LoyaltyCard | B6 retention |
| R3 | AI chat `?chat=ai` + handoff nhân viên + inbox `/community/messages` + unread badge | `PublicAssistantLinkController` · `AiChatWidget` · I1/I2 shipped | B5/T1 |
| R4 | Identity ladder L0 device → L1 email/passkey → L3 | `Customer.IdentityLevel` · DeviceTokenValidator · passkey/WebAuthn | B8 |
| R5 | **Push infra END-TO-END**: SW subscribe + persist + bulk send | `pwa.js:subscribeToPush` (VAPID key embedded L482) · `POST /api/notifications/push/subscribe` (X-Customer-Token — L0 device có token) · `PushNotificationService.SendBulkNotificationAsync` · `PushNotificationBackgroundService` · `PushSubscription` entity+repo | B3/B4 |
| R6 | **Broadcast push UI+API per-tenant**: segment theo tier/identity/spend/last-order | `POST /api/push/send` · `PromoPushComposer.razor` · `PushCampaignsAdmin.razor` · `CampaignPushJob` tracking sent/failed | O4 |
| R7 | **Salesman attribution đầy đủ hơn dự kiến**: `SalesmanCode` (unique 10ch trên CommunityRole) + `SalesReferral` entity + `AppInstallAttributionService` + `CoolingPeriodJob` auto-approve + trả hoa hồng sau 24h | `CommunityRoleConfiguration` · `SalesReferralConfiguration` · `CoolingPeriodJob.cs` | M1/M2 |
| R8 | Email giao dịch: `BrevoEmailService` (MFA, merchant signup) — infra tái dùng cho re-engage | `3_CoreHub/Services/BrevoEmailService.cs` | B3 email fallback |
| R9 | QR PNG endpoint nhận URL bất kỳ | `GET /api/orders/order-qr?url=` (ShopERP) — đang tái dùng cho Grove | O6/M1 |
| R10 | Live badge storefront + webhook-truth liveness + Grove QR seller flow | `LivestreamService.OnPublishAsync` · `LivestreamGroveLink` · `LiveControl.razor` | S1-S3 |
| R11 | Governance 3 tầng: global flag / grant / force-end | `LivestreamAdminController` · `/admin/livestreams` | P4 |

## B. PARTIAL — có nền nhưng chưa đủ cho chiến lược

| # | Tình trạng | Thiếu gì | Task |
|---|---|---|---|
| P1 | Push opt-in **chỉ nằm trong Profile settings toggle** (`Profile.razor` L757/970) | Không có prompt "lúc nóng" (sau checkout / nhận điểm / xem live) → opt-in rate thấp | PU3 |
| P2 | `SalesmanCode`+referral đã đủ backend | (a) Không có `?ref=` capture trên storefront/checkout; (b) salesman không xem được đơn/hoa hồng của mình (no dashboard); (c) không có QR/link generator per-code | PU5 |
| P3 | `BrevoEmailService` transactional only | Chưa có luồng capture email tại checkout + campaign re-engage (iOS không có web push → email là lớp nền) | PU3 |
| P4 | Push `/api/push/send` manual | Không có trigger TỰ ĐỘNG "shop vừa mở live" → khách opt-in nhận push | PU2 |

## C. MISSING — chưa có gì, phải build mới

| # | Gap | Tại sao cần | Task |
|---|---|---|---|
| M1 | **CDN trước `live.timlathay.com`** — e2-small chỉ ~150-200 viewer direct; kéo traffic thành công = crash node | Gate 0 điều kiện tiên quyết | PU1 |
| M2 | **Live-only deal mechanism** — giá/combo/suất tồn kho chỉ redeem trên storefront/live | "Delta giá trị" = mồi duy nhất kéo được khách qua link | PU4 |
| M3 | `?ref={salesmanCode}` capture trên storefront → đơn attribution | Mở khóa kênh CTV rải link MXH | PU5 |
| M4 | North-star report: `% đơn sân nhà / tổng đơn`, opt-in rate | Không đo = không biết chiến lược chạy hay không | PU6 |
| M5 | First-scan QR reward (voucher/point khi quét QR offline lần đầu) | Bẫy chuyển đổi offline→online | PU5 (optional scope) |

## D. Kết luận audit

- **~60% cơ chế đã có sẵn** (push end-to-end, broadcast, loyalty, AI chat, salesman commission, QR, guest live) — chiến lược này chủ yếu là **nối dây** chứ không phải build mới.
- 3 gap chặn funnel nghiêm trọng nhất: **M1 CDN** (crash khi traffic tới), **M2 live-only deal** (không có mồi), **P1 hot opt-in** (không gom được kênh re-engage).
- Sai lầm cần tránh: KHÔNG build lại push sender/broadcast/referral — đã có; chỉ thêm trigger + opt-in placement + attribution param.
- iOS: web push không hoạt động trên Safari iOS (cần PWA installed + iOS 16.4+) → email re-engage (P3) là **bắt buộc**, không optional.
