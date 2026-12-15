# SRS – VẠN AN PRIORITY v2.0

## Cross-Tenant Identity & Priority Experience Platform — REUSE-FIRST EDITION

**Product:** Vạn An Priority
**Platform:** Vạn An Ecosystem
**Version:** 2.0 (supersedes v1.0 — `SRS_VanAn_Priority_v1.0.md`)
**Date:** 15/12/2026
**Architecture:** Hybrid Global Identity + Tenant VIP + Privacy First — **built on existing codebase**
**Status:** Proposed Baseline — đã đối chiếu codebase audit 15/12/2026

---

# 0. TẦM NHÌN & ĐỊNH VỊ (giữ nguyên từ v1.0)

**One Identity – Multiple Experiences – Customer Owned Privacy.**

Vạn An Priority là lớp dịch vụ xuyên hệ sinh thái: nhận diện, phân hạng và cá nhân hóa trải nghiệm khách hàng xuyên nhiều tenant — KHÔNG phải Loyalty mới, CRM mới, hệ giám sát, hay hệ thanh toán.

**Khác biệt căn bản của v2.0:** v1.0 thiết kế như thể xây từ đầu. Audit codebase (15/12/2026) cho thấy **~70% nền tảng đã tồn tại và đang chạy production**. v2.0 định nghĩa lại Priority như một **lớp mỏng (thin layer)** phía trên các hệ thống hiện có, chỉ xây mới những gì thực sự thiếu.

---

# 1. CAPABILITY REUSE MATRIX (kết quả audit — nền của mọi quyết định)

## 1.1. ĐÃ CÓ — TÁI SỬ DỤNG TRỰC TIẾP (không xây lại)

| # | Capability | Hiện trạng | Evidence |
|---|---|---|---|
| R1 | **Global Customer Identity** | `Customer` entity đã là "Vạn An Network ID" xuyên tenant — được tham chiếu như identity toàn cục trong `Member`, `MembershipApplication`, `ConsentRecord`, `Tenant.OwnerCustomerId`. PII (Phone/Email) **đã mã hóa at-rest** (`EncryptedStringConverter`). Có `TokenVersion` để revoke. | `1_Shared/Domain.cs:892`, `CustomerConfiguration.cs:29-38`, `Member.cs:20` |
| R2 | **Tiered trust identity (L0–L3)** | `IdentityLevel` enum (Guest/Social/DeviceVerified/Verified/Full) + `IdentityLevelRank` + guest stubs theo `DeviceId` + `CustomerMergeService` merge guest→account. Master plan identity tiered-trust đã approved (ID-P1→P4). | `Domain.cs:865`, `3_CoreHub/Services/CustomerMergeService.cs`, `docs/AI/plans/van-an-identity-tiered-trust-master-plan.md` |
| R3 | **Customer auth (OTP + token)** | OTP CSPRNG 6-digit, purpose-bound, attempt lockout; customer token `X-Customer-Token` 30 ngày; refresh; email-first Brevo (0đ); MFA TOTP cho admin/staff; passkeys/WebAuthn + recovery codes + dispute flow ở ATRS. | `5_WebApps/ShopERP/Services/OtpService.cs`, `2_Gateway/Controllers/CustomerIdentityController.cs`, `11_Atrs/` |
| R4 | **Multi-tenancy enforcement** | `BaseEntity.TenantId` + `IMustHaveTenant` + EF global query filters động cho mọi entity + claim-based `tenant_id` resolution. Tenant isolation đã enforce ở DB layer. | `VanAnDbContext.cs:519-575`, `1_Shared/Domain/Common.cs:75-117` |
| R5 | **Tenant VIP score + rank** | ĐÃ TỒN TẠI dưới tên khác: `Customer.LoyaltyPoints` + `CustomerTier` (Bronze/Silver/Gold/Platinum) **per-tenant**, `LoyaltyRewards` wallet per-tenant, `LoyaltyIssuanceRecord` idempotency + reversal, `LoyaltyPointLedgerService` ledger, `LoyaltyPointsConfig` formula configurable, refund reversal qua `RefundOrchestrationService`. | `Domain.cs:898-921,3263-3394`, `3_CoreHub/Services/LoyaltyPointLedgerService.cs` |
| R6 | **Rule engine cho scoring** | `Mission` + `MissionType` + `MissionCompletion` — event-triggered points engine với per-tenant config; `LoyaltyTenantConfig`/`LoyaltyGlobalConfig` versioned. | `Domain.cs:1143-1238,3448-3546` |
| R7 | **QR check-in / presence** | `StoreVisitEvent` với `VisitSource` (QR/Plate/device/geofence) + `VisitConfidence` + `DedupeKey` + `ArrivalNote`; API self check-in `POST /api/customer-context/me/check-in`; `Booking.CheckIn()`; `QRChannel`; Guard QR verify. QR scan (html5-qrcode) + generate (QRCoder) cả hai chiều. | `Domain.cs:6746`, `CustomerContextController.cs:261`, `Pages/Scan.razor` |
| R8 | **Booking/đặt dịch vụ** | Full lifecycle: PendingConfirmation→Confirmed→StaffAssigned→CheckedIn→InService→Completed/NoShow + deposit + commission + staff assignment. KhachLink có 5 trang booking flow. | `Domain.cs:7675-8068`, `3_CoreHub/Services/Booking/` |
| R9 | **Chat realtime + concierge** | Unified conversation layer (`Conversation`/`ConversationParticipant` generic), 9 SignalR hubs, `ConciergeController`, AI↔human handoff bridge đã production (I3), inbox KhachLink + ShopERP. | `2_Gateway/Hubs/`, `docs/AI/plans/interaction-ecosystem-master-plan.md` |
| R10 | **Voice/video calls** | `vanan-voice`: WebRTC signaling hoàn chỉnh — state machine 14 state, guest calls zero-barrier, TURN creds HMAC short-lived, metering-gated, 65/65 tests, **đã deploy production**. Media = P2P WebRTC. | `10_Voice/vanan-voice/Hubs/VoiceHub.cs` |
| R11 | **Push notification** | Full Web Push stack: VAPID, PushManager subscribe, service worker push handler, server `PushNotificationService` + `IPushSubscriptionRepository`, stale cleanup, campaign push. | `3_CoreHub/Services/PushNotificationService.cs`, `pwa.js:442-505` |
| R12 | **Notification center in-app** | `NotificationCenterService` + `NotificationsHub` + `NotificationHubNotifier` + trang Notifications KhachLink. | `3_CoreHub/Services/`, `2_Gateway/Hubs/NotificationsHub.cs` |
| R13 | **Event bus + outbox + idempotency** | NATS + `OutboxMessage` (retry backoff) + `NatsSyncWorker` + resend-until-ACK + `ProcessedSyncEvent` dedupe + subject routing theo ShopInstanceId. PG↔SQLite bidirectional. | `3_CoreHub/Services/NatsSyncWorker.cs`, `Infrastructure/Messaging/NatsEventPublisher.cs` |
| R14 | **Metering / usage billing** | `vanan-metering`: prepaid credit wallet, rate cards scoped (Tenant>TenantType>Status>Global) append-only versions, usage ingest idempotent (`Idempotency-Key`), topup qua Tingee/VietQR VA + webhook HMAC, enforcement MeterOnly/Deny. Có thể meter **bất kỳ serviceCode nào** — bao gồm priority usage. | `8_Metering/vanan-metering/` |
| R15 | **Payment gateway** | `IPaymentProvider` + `TingeeProvider` + `PaymentGatewayService` — checkout link, webhook verify+dedupe, wallet settlement. | `3_CoreHub/Services/Payments/` |
| R16 | **Audit trail append-only** | `AuditLog` immutable + `AuditActionType` + async batch writer; ATRS `AccountSecurityEvent`; metering audit. | `1_Shared/Domain/Audit/AuditLog.cs` |
| R17 | **Staff organization** | `Shift` entity + `ShiftType/ShiftStatus` + `BookingStaffAssignment` + `ShiftAlert` — ca làm việc và phân công nhân viên đã model. | `Domain.cs:2099-2200,7976` |
| R18 | **Staff JWT auth cho realtime** | `StaffJwtValidator` + `RealtimeAuthorizerLookup` — staff device authorization cho hubs đã có. | `2_Gateway/Realtime/` |
| R19 | **E-invoice** | Viettel provider + orchestrator + obligation queue — chứng từ VAT cho phí dịch vụ Priority có thể tái dùng pipeline này. | `3_CoreHub/Services/Providers/EInvoice/` |
| R20 | **ATRS security platform** | WebAuthn/passkeys, device credentials, risk policies, dispute+evidence, admin audit — nền cho device trust và anti-abuse. | `11_Atrs/` |
| R21 | **TenantAI** | AI assistant platform (RAG, intent router, quota) — nền cho Contextual Service Guidance sau này. | `9_TenantAI/` |

## 1.2. PARTIAL — CẦN MỞ RỘNG (không xây mới)

| # | Capability | Hiện trạng | Gap |
|---|---|---|---|
| P1 | **Consent** | `ConsentRecord` entity tồn tại nhưng scope = HTX membership documents; `EmailOptIn` = marketing consent; `OptInPrompt` cho push. | Thiếu **general-purpose granular consent registry** theo mục đích (purpose-based) — phải MỞ RỘNG pattern `ConsentRecord` hiện có, không tạo song song. |
| P2 | **Metering → subscription** | Credit wallet + packages one-shot. | Thiếu subscription lifecycle (renewal, hết hạn, grace). Phí nền tảng tenant = scoped rate-card sẵn; membership monthly cần renewal job nhỏ. |
| P3 | **Cross-tenant identity** | `Customer.Id` là network ID nhưng entity `IMustHaveTenant` — replicated per-tenant SQLite. | Cần định nghĩa rõ: bản ghi canonical ở Gateway PG, replication qua NATS (pattern đã có sẵn cho user/order sync). |
| P4 | **Customer preferences** | `CustomerPreferenceLabel` (staff-confirmed) + `CustomerStaffProfile` tồn tại. | Thiếu customer self-service preference editing + sharing scope. |
| P5 | **Dead-letter** | Outbox có `MarkAsFailed` + backoff. | Không có DLQ subject/consumer — chấp nhận được ở quy mô hiện tại, nâng cấp khi volume tăng. |
| P6 | **SMS** | OTP qua email (Brevo) + authenticator. | Không có SMS provider — chấp nhận email-first (đã là quyết định identity tiered-trust). |

## 1.3. MISSING — PHẢI XÂY MỚI (phần lõi của Priority)

| # | Capability | Ghi chú |
|---|---|---|
| M1 | **Granular Consent & Privacy Engine** | Purpose-based consent registry + revocation enforcement + privacy dashboard + data access audit. **Đây là trái tim của Priority** — phần duy nhất thực sự mới về domain. |
| M2 | **Cross-tenant sharing grants** | Khách chọn tenant nào được xem phần nào của profile. Mới hoàn toàn. |
| M3 | **Data export / erasure workflow** | Privacy rights (xem/xuất/xóa/hạn chế xử lý). Mới hoàn toàn. |
| M4 | **Subscription billing** | Recurring membership. Nhỏ — mở rộng metering. |
| M5 | **Table/room resource booking** | Booking hiện tại = appointment/dịch vụ, không có table/room resource. Thêm khi có tenant khách sạn/nhà hàng thực tế yêu cầu. |

> ~~BLE proximity~~ và ~~native mobile apps~~ đã bị loại khỏi scope hoàn toàn (D-PRES) — không còn là MISSING vì không còn là yêu cầu.
## 1.4. CONFLICT — PHẢI GIẢI QUYẾT TRƯỚC KHI IMPLEMENT

| # | Xung đột | Quyết định |
|---|---|---|
| C1 | **Loyalty 2 modes:** Silo (per-tenant SQLite `LoyaltyRewards`) vs Alliance (PG `AllianceWallet`) gated bởi `LoyaltyMode`. Priority cần biết score nào authoritative. | **D-VIP1 (§3):** Priority dùng Silo per-tenant làm mặc định (đúng bản chất "tenant độc lập"); Alliance là opt-in riêng của hệ sinh thái, KHÔNG phải Priority feature. |
| C2 | `Customer` là `IMustHaveTenant` nhưng đóng vai trò global identity. | **D-ID1 (§3):** Giữ nguyên pattern hiện tại (đang chạy production) — canonical customer record ở Gateway PG, không tách GlobalCustomer entity mới. Chống drift bằng ràng buộc rõ ràng trong spec. |
| C3 | `3_CoreHub` hiện là `<OutputType>Exe</OutputType>` — vi phạm hard rule "pure class library". | Tech debt hiện hữu, KHÔNG thuộc scope Priority. Priority code viết như module trong CoreHub theo đúng rule (class library logic, host ở ShopERP/Gateway). Ghi nhận debt, không nhân rộng vi phạm. |

---

# 2. SCOPE v2.0

## 2.1. In Scope (đã re-baseline theo reuse)

| Hạng mục | v1.0 giả định | v2.0 thực tế |
|---|---|---|
| Global Identity | Xây mới | **Mở rộng `Customer` + IdentityLevel hiện có** |
| Tenant VIP Score + Rank | Xây mới | **Mở rộng Loyalty ledger/tier/mission hiện có** |
| QR Check-in | Xây mới | **Tái dùng `StoreVisitEvent` + check-in API hiện có** |
| Booking | Xây mới | **Tái dùng Booking module hiện có** |
| Chat/Voice/Video | Xây mới | **Tái dùng conversation layer + vanan-voice hiện có** |
| Notification | Xây mới | **Tái dùng push + notification center + SignalR hiện có** |
| Billing/usage | Xây mới | **Tái dùng metering + Tingee payment hiện có** |
| **Consent & Privacy Engine** | Xây mới | **Xây mới — CORE DELIVERABLE của Priority** |
| **Cross-tenant sharing** | Xây mới | **Xây mới** |
| **Privacy dashboard + data rights** | Xây mới | **Xây mới** |
| **Staff Priority Inbox** | Xây mới | **Xây mới (UI) trên nền notification/push hiện có** |
| **Premium UX (Priority Hub + theme)** | Không có trong v1.0 | **Xây mới (thin) — elevation trong cùng KhachLink PWA + vanity entry `priority.khachvip.online`** (D-UX1, §8) |
| Presence/Arrival detection | BLE proximity | **QR + geofence check-in + push hiện có — BLE LOẠI BỎ khỏi scope** (xem D-PRES) |

## 2.2. Out of Scope — v2.0 (giữ nguyên v1.0 + bổ sung)

- Nhận diện khuôn mặt, camera surveillance. *(v1.0)*
- Thu thập GPS liên tục. *(v1.0)*
- Suy luận tài sản/thu nhập. *(v1.0)*
- Mua bán dữ liệu. *(v1.0)*
- Tự động thanh toán / giữ tiền thay khách. *(v1.0)*
- Thay thế kế toán / hóa đơn điện tử. *(v1.0)*
- **BLE proximity — LOẠI BỎ HOÀN TOÀN khỏi scope** (D-PRES, quyết định 15/12/2026). Presence = QR/geofence check-in + push notification.
- **Native mobile app** (customer hoặc staff) — KhachLink PWA + ShopERP PWA là surface duy nhất trong v2.0. *(v2.0 mới)*
- **Table/room booking** — defer tới khi có tenant thực tế yêu cầu. *(v2.0 mới)*

---

# 3. ARCHITECTURAL DECISIONS (thay thế các giả định v1.0)

## D-ID1: Global Identity = `Customer` hiện có, KHÔNG tạo entity GlobalCustomer mới

- `Customer.Id` (UUIDv7, single-identity pattern) chính là Global Customer ID — đã là "Vạn An Network ID" trong thực tế.
- Canonical record ở **Gateway PG** (source of truth); ShopERP SQLite giữ replica per-tenant phục vụ nghiệp vụ local (đúng pattern order sync hiện tại).
- KHÔNG dùng phone/email làm khóa chính — đã đúng sẵn (PK = UUID).
- Identity trust dùng `IdentityLevel` L0–L3 hiện có + roadmap ID-P1→P4 đã approved. Priority KHÔNG xây identity stack riêng.

## D-ID2: Priority KHÔNG xây auth mới

- Customer auth: OTP email-first + `X-Customer-Token` + refresh + passkeys (ATRS) — tái dùng nguyên vẹn.
- Staff auth: JWT `tenant_id` claim + MFA TOTP — tái dùng nguyên vẹn.

## D-VIP1: Tenant VIP = lớp mở rộng trên Loyalty hiện có

- VIP Score per-tenant = `LoyaltyPoints`/ledger hiện có + `TenantVIPProfile` (mới, thin) chứa rank snapshot + benefit overrides.
- Rank thresholds per-tenant = mở rộng `LoyaltyTenantConfig` (đã versioned, per-tenant).
- Rule engine = `Mission`/`MissionType` pattern hiện có, thêm event types mới (check-in, booking completed, credential shared).
- Ledger immutability + idempotency: tái dùng `LoyaltyIssuanceRecord` + reversal pattern — đã compliant với governance append-only.
- **Không đụng vào Alliance mode** — đó là sản phẩm riêng.

## D-PRIV1: Consent Engine là domain MỚI duy nhất — xây theo pattern metering

- Service logic mới trong CoreHub (module `Priority`), data ở Gateway PG.
- Kế thừa pattern `ConsentRecord` hiện có (EvidenceReference, versioning) nhưng generalize thành purpose-based registry.
- **Append-only consent ledger** — revocation là event mới, không UPDATE (consistent với governance).
- Enforcement: mọi API trả customer data qua tenant boundary PHẢI qua consent check — implement như middleware/service trong Gateway (nơi đã có tenant authorization).

## D-PRES: BLE LOẠI BỎ KHỎI SCOPE — Presence = QR/geofence check-in + push (quyết định 15/12/2026)

**Sự thật kỹ thuật (audit 15/12/2026):**
- Customer surface = KhachLink **Blazor WASM PWA**. Web Bluetooth **không hỗ trợ advertising/peripheral mode**; iOS Safari không hỗ trợ Web Bluetooth scanning → khách dùng PWA không thể phát BLE.
- Staff surface = ShopERP/GuardApp PWA — cũng không scan BLE background được.
- BLE bắt buộc phải có native app riêng cho cả customer lẫn staff — chi phí build/vận hành/phát hành 2 nền tảng native không tương xứng với giá trị marginal so với QR/push đã có sẵn.

**Quyết định (chủ dự án, 15/12/2026):**
1. **BLE proximity loại bỏ hoàn toàn khỏi yêu cầu sản phẩm** — không phải defer, không optional phase. Toàn bộ spec v1.0 §8 (rotating ephemeral identifier, RSSI zones, anti-replay…) không áp dụng.
2. **Presence/Arrival = QR check-in + geofence self check-in** (đã có sẵn `StoreVisitEvent` + `POST /api/customer-context/me/check-in` + booking check-in) + **push/SignalR notification** cho staff (đã có sẵn). Trải nghiệm "khách tới, nhân viên biết và chuẩn bị phục vụ" đạt được bằng nền tảng hiện có.
3. Nghiệm thu presence dựa trên luồng QR/geofence — không có bất kỳ acceptance criteria nào liên quan BLE.

## D-COMM: Communication = tái dùng tuyệt đối

- Chat: unified conversation layer + ConciergeController + handoff (production).
- Voice/video: `vanan-voice` signaling (production) — guest call zero-barrier đúng tinh thần concierge. KHÔNG xây WebRTC mới (v1.0 đã yêu cầu — v2.0 xác nhận khả thi).
- Notification: push + in-app + SignalR hiện có.

## D-BILL: Billing = metering rate-cards + subscription extension nhỏ

- **Phụ thu VIP trên order** = doanh thu của shop, xử lý theo D-FEE (KHÔNG qua metering — metering chỉ đo usage phí nền tảng thu từ tenant).
- **Membership monthly/annual** = cần `PrioritySubscription` entity nhỏ + renewal job — phần mới duy nhất về billing.
- **Tenant SaaS fee** = metering scoped rate-cards (Tenant > TenantType > Status > Global) — sẵn.
- **Hóa đơn VAT cho mọi khoản thu của Vạn An từ tenant** = pipeline e-invoice Viettel hiện có.
- **Thanh toán** = Tingee/VietQR hiện có (đã chạy cho topup metering + breakfast combo).

## D-FEE: Phụ thu VIP = PHÍ PHỤC VỤ CỦA BÊN BÁN (phân tích kế toán/thuế — thay thế quan điểm "defer chờ legal review" của bản trước)

### D-FEE.1. Định tính nghiệp vụ

Khoản phụ thu VIP (1–2% giá trị order HOẶC cố định vd 10.000đ/lượt khách) là **đối giá của dịch vụ phục vụ ưu tiên do chính shop cung cấp cho khách**: ưu tiên chỗ ngồi/vị trí, nhân viên phục vụ riêng, ưu tiên xếp hàng, chào đón cá nhân hóa, hỗ trợ đặc biệt. Đây là dịch vụ có chất xám thật, do shop thực hiện, khách hưởng trực tiếp từ shop.

**Shop là bên thu và bên hưởng khoản phí này.** Vạn An không thu, không giữ hộ, không chuyển hộ — dòng tiền chảy từ khách vào shop như một phần giá bán hàng hóa/dịch vụ của shop.

### D-FEE.2. Cơ sở kế toán/thuế

1. **Thuế GTGT** — Thông tư 219/2013/TT-BTC (Điều 7, sửa đổi bổ sung TT 26/2015/TT-BTC): giá tính thuế hàng hóa/dịch vụ bán ra **bao gồm cả khoản phụ thu và phí thu thêm mà cơ sở kinh doanh được hưởng**. → Phụ thu VIP tính thuế GTGT **theo thuế suất của hàng hóa/dịch vụ chính**, xuất **trên cùng hóa đơn** với order (dòng riêng "Phụ thu dịch vụ ưu tiên" hoặc phân bổ vào giá — khuyến nghị dòng riêng để minh bạch).
2. **Hộ kinh doanh (TT 152/2025/TT-BTC — đúng chuẩn tenant hiện tại của hệ thống):** phụ thu cộng vào **doanh thu cung cấp dịch vụ** của hộ trong kỳ, là căn cứ tính thuế theo phương pháp áp dụng (kê khai/khoán tùy hộ). Không tạo sắc thuế mới.
3. **Doanh nghiệp (TT 200/2014/TT-BTC):** hạch toán Nợ 111/112/131 — Có 5113 (doanh thu cung cấp dịch vụ) — Có 3331 (VAT đầu ra). Qua voucher framework hiện có (`VoucherTypeRegistry`) như một dòng doanh thu của chứng từ bán hàng — KHÔNG cần voucher type mới.
4. **Vì sao KHÔNG phải phí trung gian thanh toán:** dịch vụ trung gian thanh toán (Nghị định 101/2012/NĐ-CP, sửa đổi NĐ 80/2016/NĐ-CP) xuất hiện khi một bên thứ ba **đứng giữa dòng tiền** — thu hộ/chi hộ/giữ tiền của người mua để chuyển cho người bán. Ở đây: (a) Vạn An không chạm dòng tiền của order; (b) khoản phụ thu là doanh thu của chính người bán, không phải tiền "đi qua" hệ thống; (c) giá trị khách nhận là dịch vụ thật do shop cung cấp. → **Không phát sinh nghĩa vụ giấy phép trung gian thanh toán NHNN** cho mô hình này.
5. **Phần Vạn An hưởng (nếu có):** cấu trúc như **phí SaaS/dịch vụ nền tảng thu từ tenant** — Vạn An xuất hóa đơn dịch vụ phần mềm cho shop (metering scoped rate-card, vd `priority.platform` tính trên usage hoặc % doanh thu priority của tenant do tenant khai báo/chốt kỳ). Quan hệ B2B tách bạch hoàn toàn khỏi dòng tiền khách→shop. KHÔNG bao giờ cấu trúc Vạn An thu trực tiếp từ khách rồi chia lại shop.
6. **Refund:** khách được hoàn/hủy order → phụ thu hoàn lại cùng order, xử lý qua reversal append-only hiện có (`RefundOrchestrationService`).

> **Lưu ý trung thực:** phân tích trên dựa trên văn bản thuế/kế toán phổ biến; trước khi thu tiền thật cần kế toán trưởng/đại lý thuế của từng tenant xác nhận cách trình bày trên hóa đơn theo công văn hướng dẫn cục bộ (một số chi cục thuế yêu cầu phụ thu phân bổ thuế suất riêng nếu order hỗn hợp nhiều mức thuế). Đây là checklist vận hành, KHÔNG phải rào cản triển khai — không còn trạng thái "defer chờ legal review".

### D-FEE.3. Cấu hình động bởi owner shop — TUYỆT ĐỐI KHÔNG HARDCODE

- Mức phí do **owner shop tự thiết lập** trong `TenantPriorityConfig`:
  - `ServiceFeeMode`: `None` / `PercentOfOrder` / `FixedPerVisit` / `FixedPerOrder`.
  - `ServiceFeePercent`: owner tự nhập (vd 1%, 2% — platform chỉ đặt ceiling tối đa, vd 10%, là guard chống nhập nhầm).
  - `ServiceFeeFixedVnd`: owner tự nhập (vd 10.000đ/lượt).
  - `EffectiveFrom`/`EffectiveTo` + version — mức phí mới chỉ áp dụng cho order tạo sau thời điểm hiệu lực, **không retroactive** (cùng pattern `LoyaltyTenantConfig` versioned + metering rate-card append-only).
- Con số 1–2% và 10.000đ trong tài liệu này chỉ là **ví dụ cấu hình**, không xuất hiện trong code.
- Thay đổi cấu hình là thao tác của owner trong ShopERP admin — audit log append-only hiện có.

### D-FEE.4. Minh bạch với khách (bắt buộc)

- Phụ thu hiển thị **trước khi khách xác nhận order** (dòng riêng tại checkout: "Phụ thu dịch vụ ưu tiên — X đ").
- Khách có quyền không dùng Priority service → không phụ thu.
- Hóa đơn/chứng từ thể hiện dòng phụ thu riêng.
- Không tự động cộng phụ thu khi khách chưa chấp thuận (giữ nguyên nguyên tắc v1.0 §16.4).

## D-UX1: Premium = Elevation trong cùng một PWA — KHÔNG app riêng, KHÔNG reskin toàn app (chốt 15/12/2026)

- Trải nghiệm VIP = 3 lớp nâng cấp bên trong KhachLink: premium theme variant (UI Platform tokens) + Priority Hub `/priority` + service moments. Chi tiết §8.
- **Vanity entry chốt: `priority.khachvip.online`** — cùng một PWA, mở thẳng Priority Hub với premium theme; một codebase, một install, một identity.
- Nguyên tắc: *"Luxury is service, not skin"* — ưu tiên đầu tư service moments trước thẩm mỹ.

## D-ARCH1: Priority là module trong hệ sinh thái hiện có — KHÔNG service mới

- Priority logic = module trong `3_CoreHub` (class library) hoặc host trong Gateway/ShopERP theo ranh giới hiện có.
- Tenant-scoped data → per-tenant SQLite (ShopERP) khi thuần nghiệp vụ tenant; cross-tenant (consent, sharing grants, global profile) → Gateway PG.
- Events qua NATS outbox pattern hiện có — không thêm broker.
- KHÔNG tạo `.csproj` host mới (hard rule). KHÔNG microservice mới cho đến khi volume chứng minh cần thiết (consistent với v1.0 §12.1 "modular monolith").

## D-LEGAL: Compliance requirements (MỚI — bổ sung lỗ hổng v1.0)

1. **Nghị định 13/2023/NĐ-CP (PDPD):** Priority xử lý dữ liệu cá nhân + dữ liệu nhạy cảm (sở thích sức khỏe, dị ứng, vị trí) → phải có: đăng ký xử lý dữ liệu nhạy cảm, DPIA trước khi launch consent engine, quy trình đáp ứng quyền chủ thể trong 72h.
2. **Phụ thu VIP trên order:** đã giải quyết bằng cấu trúc kế toán — là doanh thu phí phục vụ của bên bán, không phải phí trung gian (xem D-FEE). Không còn trạng thái defer. Việc còn lại là checklist xác nhận với kế toán trưởng tenant trước khi bật thu phí thật (D-FEE.2 note).
3. **Trẻ vị thành niên:** account khách dưới 16 tuổi cần consent của người giám hộ — implement như flag + restricted mode trong Phase consent.
4. **Hóa đơn:** mọi khoản phí Priority phải xuất hóa đơn VAT qua pipeline hiện có trước khi thu tiền thật.

---

# 4. DATA MODEL — DELTA (chỉ liệt kê entity MỚI/mở rộng)

> Tuân thủ governance: entities vào `1_Shared/Domain.cs` (single source of truth), single-identity pattern (`Id = BusinessKey.Value`, business key VO `Ignore` trong EF), append-only cho ledger/consent/audit.

## 4.1. MỚI — Consent & Privacy (Gateway PG, cross-tenant)

| Entity | Mục đích | Ghi chú |
|---|---|---|
| `ConsentPurpose` | Catalog mục đích (versioned text) | Identity processing, presence, profile sharing, preference sharing, credential sharing, personalization, proactive comms, marketing, recording |
| `CustomerConsent` | Append-only consent ledger: CustomerId, PurposeId, TenantId nullable, Scope, GrantedAt/RevokedAt (event rows), ConsentVersion, Source, EvidenceReference | Mở rộng pattern `ConsentRecord` hiện có; KHÔNG update in place |
| `SharingGrant` | CustomerId × TenantId × DataCategory × ExpiresAt nullable — cross-tenant sharing | Trái tim của portable profile |
| `PrivacyRequest` | Yêu cầu xem/xuất/xóa/hạn chế — workflow state machine + SLA deadline (72h PDPD) | Mới |
| `DataAccessAudit` | Ai/tenant nào/truy cập field nào/mục đích/khi — append-only | Tách với `AuditLog` hệ thống vì volume + retention khác |
| `CustomerPrivacySetting` | Hide/show granular cho check-in history, profile sections | Mới |

## 4.2. MỚI — Priority thin layer

| Entity | Mục đích |
|---|---|
| `PriorityMembership` | Customer × global membership level × status (trả phí hay free) |
| `TenantPriorityConfig` | Per-tenant opt-in vào Priority network + notification policy + zone config + **cấu hình phụ thu động** (`ServiceFeeMode`/`ServiceFeePercent`/`ServiceFeeFixedVnd` + `EffectiveFrom`/`EffectiveTo` versioned — owner shop tự set, không hardcode, xem D-FEE.3) |
| `TenantVIPProfile` | Customer × Tenant × rank snapshot + benefit override — ledger gốc vẫn là loyalty hiện có |
| `PrioritySubscription` | Membership recurring: period, renewal, grace, cancel — extension nhỏ của metering |
| `PriorityVisitSession` | Phiên hiện diện: mở khi check-in (QR/geofence), đóng khi checkout/timeout — thay thế vai trò "presence session" của BLE trong v1.0 |

## 4.3. MỞ RỘNG — entities hiện có (additive only, migration ADD COLUMN)

| Entity | Thêm |
|---|---|
| `Customer` | `PriorityEnabled`, `PriorityMode` opt-in flags; `MinorRestricted` (D-LEGAL.3) |
| `LoyaltyTenantConfig` / Mission rule | Event types: `PriorityCheckIn`, `BookingCompleted`, `CredentialShared` |
| `StoreVisitEvent` | `PrioritySessionId` nullable link |
| `ShopFeatureSettingsEntity` | `Priority_Enabled` feature flag (pattern `AIChat_Enabled`) |

## 4.4. KHÔNG TẠO (v1.0 đề xuất nhưng v2.0 loại bỏ vì đã có)

~~GlobalCredentialIssuer~~ (defer — Phase cuối), ~~ChatSession~~ (Conversation), ~~VoiceSessionReference~~ (voice_calls), ~~StaffDevice~~ (ATRS DeviceCredential + StaffJwtValidator), ~~NotificationDelivery~~ (push infra), ~~PresenceZone~~ + ~~EphemeralIdentifier~~ (BLE artifacts — loại khỏi scope theo D-PRES).

---

# 5. API CONTRACT — DELTA

Base: `/api/v1/priority` — host ở Gateway (cross-tenant) và ShopERP (tenant-scoped) theo ranh giới hiện có. Auth: JWT staff / `X-Customer-Token` customer — tái dùng.

## 5.1. Consent & Privacy (mới — Gateway PG)

- `GET /consents/me` · `POST /consents` · `POST /consents/{id}/revoke`
- `GET /privacy/access-history` · `POST /privacy/requests` · `GET /privacy/requests/{id}`
- `GET /privacy/export` (data portability — PDPD)
- `GET/PUT /privacy/settings` (hide/show granular)

## 5.2. Sharing (mới)

- `GET /sharing/me` · `POST /sharing/grants` · `DELETE /sharing/grants/{id}`

## 5.3. Priority experience (thin — reuse)

- `POST /priority/check-in` → wrap `customer-context/me/check-in` hiện có + mở `PriorityVisitSession` + fan-out staff notification
- `POST /priority/check-out` / session timeout
- `GET /tenants/{id}/vip/me` → đọc loyalty points/tier hiện có + benefit override
- `GET /staff/priority/inbox` · `POST .../acknowledge` · `POST .../complete` — mới, nhưng notification delivery qua SignalR/push hiện có

## 5.4. Membership & billing (thin)

- `GET/PUT /tenants/{id}/priority-config` → owner shop cấu hình phụ thu động (`ServiceFeeMode`/`ServiceFeePercent`/`ServiceFeeFixedVnd`, versioned — D-FEE.3)
- Phụ thu VIP tính **trong checkout order hiện có** (dòng riêng của order) — KHÔNG có endpoint thu phí riêng, vì tiền thu cùng order của shop (D-FEE.1)
- `POST /priority/membership/subscribe` · `POST .../cancel` → `PrioritySubscription` + metering
- Consent-revocation fan-out: event `ConsentRevoked` qua NATS outbox hiện có

## 5.5. API security (tái dùng tất cả)

JWT/OIDC hiện có, `tenant_id` claim enforcement, rate limiting hiện có (`realtime-public` pattern), `Idempotency-Key` pattern từ metering/loyalty, correlation ID + audit hiện có. **Mọi API trả customer data cross-tenant PHẢI qua consent enforcement layer — không ngoại lệ.**

---

# 6. EVENTS — DELTA (qua NATS outbox hiện có)

Mới: `ConsentGranted`, `ConsentRevoked`, `SharingGrantCreated`, `SharingGrantRevoked`, `PriorityCheckInCompleted`, `PrioritySessionEnded`, `VIPRankChanged` (reuse tier change), `PrivacyRequestCreated`, `PrivacyRequestCompleted`.

Tái dùng nguyên vẹn: `OrderCompleted`, `BookingCompleted`, `TransactionRefunded` (đã flow qua `RefundOrchestrationService`), payment confirmed events.

Yêu cầu xử lý: outbox + idempotent consumer (`ProcessedSyncEvent`) + retry backoff — TẤT CẢ đã có sẵn trong infrastructure.

Khi `ConsentRevoked`: invalidate cache, dừng sharing, chặn xử lý event tương lai thuộc mục đích đã thu hồi — implement trong consumer với consent check at processing time.

---

# 7. CUSTOMER JOURNEY — v2.0 (đã điều chỉnh theo reuse)

## 7.1. Registration — ĐÃ CÓ

Khách đăng ký qua KhachLink (OTP email-first, tiered trust L0→L3, merge guest stubs). Priority chỉ thêm: màn giới thiệu Priority + opt-in riêng trong Profile. **Không bắt buộc bất kỳ consent nào để dùng app** — giữ nguyên v1.0.

## 7.2. Arrival — v2.0 (KHÔNG BLE)

1. Khách bật Priority Mode (opt-in, per-purpose consent).
2. Khách đến tenant → **quét QR tại cửa/quầy** (flow Scan.razor hiện có) hoặc **self check-in geofence** (API hiện có) hoặc **booking check-in** (Booking.CheckIn hiện có).
3. `POST /priority/check-in`: verify consent → mở `PriorityVisitSession` → tạo `StoreVisitEvent` → xác định staff eligible (Shift + tenant permission hiện có) → push/SignalR notification (hiện có) với **thông tin tối thiểu theo sharing grant**.
4. Staff nhận Priority Inbox, acknowledge, phục vụ theo preference được chia sẻ.

## 7.3. During visit — reuse: gọi nhân viên/chat/voice/video qua conversation layer + vanan-voice; thay đổi preference/sharing bất cứ lúc nào; tắt Priority Mode → session đóng ngay.

## 7.4. Departure — checkout hoặc session timeout → `PrioritySessionEnded` → loyalty points theo Mission rules hiện có → hóa đơn pipeline hiện có → đánh giá trải nghiệm (reuse review/dispute hiện có).

---

# 8. EXPERIENCE DESIGN — PREMIUM AS ELEVATION (chốt 15/12/2026)

## 8.1. Nguyên tắc nền tảng

> **"Luxury is service, not skin."** Cảm giác đẳng cấp thể hiện qua (1) được nhận diện, (2) được ưu tiên thật, (3) kiểm soát dữ liệu của chính mình — trước khi thể hiện qua thẩm mỹ. Thẩm mỹ chỉ là chất xúc tác, không phải nền.

**Quyết định kiến trúc trải nghiệm: KHÔNG nâng cấp toàn bộ KhachLink sang phong cách luxury, KHÔNG build entry point/app riêng cho VIP.** Priority là **một lớp nâng cấp trải nghiệm bên trong cùng một KhachLink PWA** — tự động elevate theo đẳng cấp khách.

Lý do loại 2 phương án kia:

1. **Reskin toàn app:** KhachLink phục vụ mass-market đa ngành (bãi xe, căng tin, HKD nhỏ). Luxury skin áp cho mọi người → lệch tone, giảm conversion mass-market, khách thường cảm thấy "không phải chỗ của mình". Và skin đẹp mà service moment thiếu = premium giả.
2. **App/entry riêng:** vi phạm tầm nhìn *One Identity* — 2 PWA maintain kép, 2 install base, khách VIP ở tenant này nhưng khách thường ở tenant khác không biết dùng app nào. 70% nền tảng trùng nhau → chi phí gấp đôi cho giá trị marginal.

## 8.2. Kiến trúc trải nghiệm 3 lớp (Elevation Layers)

| Lớp | Nội dung | Nền tảng tái sử dụng |
|---|---|---|
| **L1 — Visual Elevation** | **Premium theme variant** trong UI Platform design tokens (vd ink + gold accent, serif display font, spacing rộng, motion tinh tế). Áp dụng khi: Priority Mode ON, hoặc `CustomerTier` cao, hoặc truy cập qua vanity entry. KHÔNG reskin toàn app — chỉ elevate các surface của khách VIP: Priority Hub, Profile, checkout, thẻ thành viên | `IThemeProvider` + tenant theming đã có trong UI Platform — premium chỉ là một token set mới, không phải app mới |
| **L2 — Priority Hub** `/priority` | "Home" của khách VIP bên trong KhachLink: **thẻ thành viên số** (digital membership card — Display Name, rank, QR check-in cá nhân), nút **concierge 1-chạm** (chat/voice), phiên hiện diện hiện tại, benefits đang hưởng, lịch sử được phục vụ, lối tắt vào privacy dashboard | QR generation, conversation/voice, loyalty tier — tất cả đã có |
| **L3 — Service Moments** *(quan trọng nhất — quyết định cảm giác premium thật)* | Được chào đúng tên khi check-in; nhân viên gọi đúng Display Name; badge ưu tiên tại checkout; skip-queue/ưu tiên xếp hàng thể hiện rõ; concierge phản hồi nhanh có cam kết; staff biết preference được chia sẻ | Greeting cá nhân hóa CC-W1 (`PreferredName`/`Salutation`) đã có; flow check-in + Priority Inbox ở Phase 2 |

**Ưu tiên đầu tư: L3 > L2 > L1.** Một trải nghiệm L3 hoàn hảo với UI bình thường vẫn premium; một L1 đẹp mà L3 thiếu là premium giả.

## 8.3. Vanity entry — CHỐT: `priority.khachvip.online`

- **Cùng một KhachLink PWA** — domain `priority.khachvip.online` serve cùng app nhưng mở thẳng vào **Priority Hub** với **premium theme mặc định bật**.
- Khách VIP có "cánh cửa riêng" — dễ khoe, dễ share, tạo cảm giác exclusivity cho marketing — trong khi kỹ thuật vẫn: một codebase, một install, một identity, một consent registry.
- Implement: host header detection (nginx/PWA bootstrap) → route vào `/priority` + set theme flag. Chi phí gần bằng 0 so với app riêng.
- Khách chưa đủ điều kiện Priority truy cập vanity domain → trang giới thiệu Priority (premium-styled marketing page trong app) + lối gia nhập — đây là acquisition funnel, không phải dead-end.

## 8.4. Privacy as Luxury

Privacy dashboard (xem ai truy cập hồ sơ, kiểm soát sharing, thu hồi quyền) là **một luxury feature thực sự** theo đúng positioning *Customer Owned Privacy* — khách VIP trả cho sự tôn trọng và quyền kiểm soát hơn là cho màu sắc. Đây là điểm khác biệt cạnh tranh mà không loyalty app nào trên thị trường có. Privacy dashboard PHẢI được thiết kế với cùng chuẩn thẩm mỹ premium như Priority Hub — không phải trang settings công nghiệp.

## 8.5. Ràng buộc kỹ thuật

- Premium theme variant implement trong **UI.Platform design tokens** — hard rule: không custom CSS rời ngoài token system.
- Theme elevation quyết định server-driven: client đọc trạng thái Priority/tier từ profile API — không hardcode host check rải rác trong components.
- Mass-market default experience không thay đổi — regression test bắt buộc cho non-Priority user journey.

---

# 9. STAFF APP — v2.0

**Không build staff app mới ở phase đầu.** Staff surface = ShopERP PWA (đã installable, có push):

1. **Priority Inbox page** trong ShopERP — VanAn UI Platform components (hard rule), data từ `/staff/priority/inbox`.
2. Notification delivery: SignalR (đã có StaffJwtValidator) + web push (đã có).
3. Customer Mini Profile: hiển thị ĐÚNG phần sharing grant cho phép — enforcement server-side.
4. Interaction: Accept/Decline/Assign/Escalate/Mark Served — state trên `PriorityVisitSession` + `Shift` hiện có.
5. Contextual guidance: rule-based trước (template từ preference labels hiện có); AI gợi ý (TenantAI) ở phase sau, CHỈ trên dữ liệu được consent.


---

# 10. NON-FUNCTIONAL — v2.0

Giữ targets v1.0 với điều chỉnh:

| Operation | Target | Ghi chú |
|---|---|---|
| Consent check p95 | < 150 ms | Cache có TTL ngắn + invalidation khi revoke; fail-closed khi không xác minh được (giữ v1.0) |
| Priority check-in API p95 | < 500 ms | QR flow, không BLE |
| Staff notification sau check-in validated | < 3 s | Qua SignalR/push hiện có |
| VIP score update | < 2 s | Ledger hiện có đã đạt trong production |

Availability: consent enforcement **fail-closed** (giữ v1.0 — đây là quyết định đúng đắn nhất của v1.0). Khi notification/priority layer lỗi → tenant phục vụ quy trình thường (degraded mode đúng tinh thần edge-cell resilience hiện có).

Scalability: pilot 10 tenant → không xây hạ tầng cho 10,000 ngay từ đầu (giữ v1.0). Multi-VPS routing hiện có (ShopInstances) hỗ trợ sẵn scale-out tenant.

Security: encryption at rest đã có cho PII; consent engine phải reuse `EncryptedStringConverter` pattern cho mọi field nhạy cảm mới.

---

# 11. COMMERCIALIZATION — v2.0 (đã chốt mô hình phí theo D-FEE)

## 10.1. Dòng tiền khách → shop (KHÔNG phải doanh thu Vạn An)

| Khoản | Cơ chế | Hạch toán |
|---|---|---|
| **Phụ thu dịch vụ ưu tiên** trên order — owner shop cấu hình động: `%` giá trị order (vd 1–2%) hoặc cố định/lượt (vd 10.000đ) hoặc tắt | Tính tại checkout thành **một dòng riêng của order**, thu cùng tiền order qua kênh thanh toán hiện có của shop (tiền mặt/QR/Tingee) | **Doanh thu phí phục vụ của shop** — cùng hóa đơn, thuế suất theo dịch vụ chính, TT 219/2013 điều 7 (D-FEE.2). Vạn An không chạm dòng tiền này |

## 10.2. Dòng tiền tenant → Vạn An (doanh thu platform)

| Product | Cơ chế | Trạng thái kỹ thuật |
|---|---|---|
| Tenant SaaS (Starter/Business/Premium) | Metering scoped rate-cards (Tenant > TenantType > Status > Global) | **Sẵn sàng kỹ thuật ngay** |
| Concierge usage | Metering serviceCode per call/chat — voice đã metering-gated sẵn | **Sẵn sàng kỹ thuật ngay** |
| Priority platform fee (nếu áp dụng) | Metering rate-card `priority.platform` — Vạn An xuất hóa đơn dịch vụ phần mềm cho tenant, quan hệ B2B tách bạch khỏi dòng tiền khách (D-FEE.2.5) | **Sẵn sàng kỹ thuật ngay** |
| Premium Membership (monthly/annual) — nếu bán trực tiếp cho khách | `PrioritySubscription` + renewal job — chỉ triển khai sau khi xác định rõ khách nhận giá trị gì từ platform (không phải từ shop) | Cần build nhỏ (M4) + product validation |

## 10.3. Nguyên tắc (giữ nguyên v1.0 + chốt mới)

- Không thu phí quyền riêng tư; khách xem/sửa/rút consent/xóa dữ liệu miễn phí ở mọi gói.
- Minh bạch phí trước xác nhận; khách có thể dùng dịch vụ thường không phụ thu.
- Hóa đơn VAT đầy đủ: shop xuất cho khách (gồm dòng phụ thu); Vạn An xuất cho tenant (phí nền tảng).
- Không bán dữ liệu; không bán quyền truy cập profile.
- Mức phụ thu do owner shop quyết định — Vạn An KHÔNG hardcode, KHÔNG ép mức phí; platform chỉ đặt ceiling kỹ thuật chống nhập nhầm (D-FEE.3).

---

# 12. ACCEPTANCE CRITERIA — v2.0 (điều chỉnh)

- **AC-01 Portable Identity:** một Customer.Id dùng tại 2 tenant — verify bằng flow hiện có + merge test. *(dễ — đã gần như có sẵn)*
- **AC-02 Tenant Isolation:** test API trực tiếp — tenant A không đọc được data tenant B kể cả qua priority endpoints mới. *(global query filters hiện có + consent layer mới)*
- **AC-03 Consent Enforcement:** tenant không truy cập global profile data khi chưa có sharing grant — test ở API layer, không chỉ UI.
- **AC-04 Consent Revocation:** revoke → API deny + cache invalidate + session đóng + không notification mới từ data đã thu hồi. **Release gate bắt buộc.**
- **AC-05 VIP Ledger:** điểm đúng rule version, event lặp không double-count (idempotency hiện có), refund tạo reversal (hiện có).
- **AC-06 Check-in (thay BLE AC cũ):** QR check-in → staff notified < 3s với thông tin tối thiểu đúng grant; offline/degraded mode hoạt động; không lộ CustomerId trong payload client-side.
- **AC-07 Staff App:** notification chỉ khi đúng ca (Shift), đúng tenant permission, khách consent, đúng policy.
- **AC-08 Concierge:** call/chat đúng staff được phân quyền; không tự bật camera/mic (vanan-voice đã đảm bảo).
- **AC-09 Privacy:** khách xem/ẩn/xuất/thu hồi/yêu cầu xóa + xem access history; privacy request hoàn thành trong 72h (PDPD).
- **AC-10 Billing:** phụ thu hiển thị trước xác nhận với mức đúng config version hiệu lực tại thời điểm order; order ghi nhận phụ thu thành dòng riêng hoạch toán vào doanh thu dịch vụ của shop; refund hoàn phụ thu qua reversal; không double charge; hóa đơn VAT phát sinh đúng; thay đổi config phí không ảnh hưởng order đã tạo (no retroactive).
- **AC-11 Fee Config:** owner shop đổi được mức phụ thu (percent/fixed/tắt) không cần deploy code; không giá trị mức phí nào hardcode trong codebase — test scan chứng minh.
- **AC-12 Premium UX:** (a) `priority.khachvip.online` mở thẳng Priority Hub với premium theme — cùng một PWA, cùng identity, không app riêng; (b) khách Priority Mode ON thấy elevated theme trên Hub/Profile/checkout, khách thường không bị ảnh hưởng (regression journey mass-market pass); (c) theme implement hoàn toàn qua UI Platform tokens — không custom CSS rời; (d) khách chưa đủ điều kiện vào vanity domain thấy trang giới thiệu + lối gia nhập, không dead-end.

---

# 13. IMPLEMENTATION ROADMAP — v2.0 (re-planned theo reuse)

> Ước lượng effort giảm mạnh so với v1.0 vì 70% nền tảng đã có. Nguyên tắc giữ từ v1.0: **không commercialize trước khi minh bạch chứng từ; consent + isolation trước mọi cross-tenant feature.** BLE đã loại khỏi scope (D-PRES) nên không còn ràng buộc thứ tự về presence.

## PHASE 0 — COMPLETE (15/12/2026)

Audit codebase — kết quả chính là §1 của tài liệu này. Không cần audit lại trừ khi SRS này bị challenge.

## PHASE 1 — CONSENT & PRIVACY FOUNDATION *(core new build — phần lớn effort của cả dự án)*

- `ConsentPurpose` + `CustomerConsent` append-only + `SharingGrant` + consent enforcement layer Gateway.
- `PrivacyRequest` workflow + `DataAccessAudit` + `CustomerPrivacySetting`.
- Privacy dashboard trong KhachLink Profile (UI Platform components).
- Priority opt-in flags trên `Customer` + `Priority_Enabled` feature setting.
- Data export (PDPD portability).
- Minor restriction flag (D-LEGAL.3).
- **DPIA + legal review PDPD trước khi release.**
- Reuse: auth, tenant isolation, encryption, audit pattern, NATS events.

## PHASE 2 — PRIORITY EXPERIENCE MVP *(mostly reuse + thin UI)*

- `PriorityVisitSession` + `POST /priority/check-in` (wrap QR/geofence/booking check-in hiện có).
- Staff Priority Inbox trong ShopERP + notification fan-out (SignalR/push hiện có).
- Customer mini-profile với sharing-grant enforcement.
- `TenantPriorityConfig` + zone/notification policy.
- VIP display: đọc loyalty tier/points hiện có + `TenantVIPProfile` benefit override.
- Mission event types mới cho priority actions.
- **Premium UX (D-UX1, §8):** Priority Hub `/priority` (thẻ thành viên số + QR cá nhân + concierge 1-chạm) · premium theme variant trong UI Platform tokens · vanity entry `priority.khachvip.online` (host detection → route `/priority` + theme) · service moments: chào đúng tên (reuse CC-W1 greeting) + badge ưu tiên checkout.
- **Phụ thu VIP trên order — KÉO LÊN PHASE 2 (chốt 15/12/2026):** cấu hình động trong `TenantPriorityConfig` (`ServiceFeeMode`/`ServiceFeePercent`/`ServiceFeeFixedVnd` + versioned effective-from, owner shop tự set) → tính thành dòng riêng tại checkout → hiển thị trước xác nhận → hoạch toán doanh thu dịch vụ của shop qua voucher framework hiện có → reversal khi refund (D-FEE). Lý do kéo sớm: thu phí là incentive chính để owner shop tham gia pilot.

## PHASE 3 — COMMERCIALIZATION *(thin — phụ thu đã kéo lên Phase 2)*

- Checklist xác nhận trình bày hóa đơn với kế toán trưởng tenant trước khi bật thu thật (D-FEE.2 note) — chạy song song Phase 2 pilot.
- Tenant SaaS packages qua scoped rate-cards + `priority.platform` fee nếu áp dụng.
- `PrioritySubscription` + renewal job (sau product validation).

## PHASE 4 — CONCIERGE NÂNG CAO *(pure reuse + integration)*

- Wire voice/video vào priority flow (vanan-voice production sẵn).
- Manager escalation routing qua Shift/permission hiện có.
- Contextual guidance: rule-based → TenantAI assist (phase cuối phase này).

## PHASE 5 — CROSS-TENANT EXPANSION

- Credential issuers, partner verification, HTX deployment (Membership aggregate hiện có làm nền).
- Regional network.

> ~~Phase BLE/native~~ đã loại khỏi roadmap — BLE không còn là yêu cầu sản phẩm (D-PRES).

---

# 14. DEVELOPMENT GOVERNANCE — v2.0

Giữ nguyên v1.0 §23 + bổ sung ràng buộc repo hiện hữu:

- Entities vào `1_Shared/Domain.cs` duy nhất; single-identity pattern (constructor sync `Id = BusinessKey.Value`, EF `Ignore` VO); migrations additive.
- Consent/ledger/score: append-only — sửa sai bằng reversal event, tuyệt đối không UPDATE/DELETE history (cùng chuẩn metering `CreditLedgerEntry`).
- Domain pure: no EF Core no DbContext trong domain. `3_CoreHub` logic dạng class library — không nhân rộng vi phạm OutputType hiện hữu.
- UI: UI Platform components bắt buộc; trang mới → NavMenu + Sitemap + E2E spec (Gate 4).
- Tests: tenant isolation + consent revocation + ledger idempotency tests = release gate bắt buộc trước bất kỳ feature nào đọc cross-tenant data (giữ v1.0 §23.3).
- Không tạo service stub giả, không fake success, không hardcode tenant.
- Mọi field PII mới: `EncryptedStringConverter` pattern.
- Metering integration: caller mới `priority` — fail-open theo G9, rate-card append-only.

---

# 15. MAJOR RISKS — v2.0 cập nhật

| Risk | Mitigation v2.0 |
|---|---|
| Consent violation | Central consent engine + fail-closed + release gate AC-04 |
| Cross-tenant leakage | Global query filters hiện có + consent layer + API-level tests |
| ~~BLE~~ — loại khỏi scope (D-PRES) | Presence = QR/geofence + push — nền tảng hiện có, không rủi ro kỹ thuật mới |
| Duplicate points | Ledger + idempotency hiện có — đã proven production |
| Staff misuse data | RBAC + DataAccessAudit + alert truy cập bất thường |
| PDPD non-compliance | DPIA Phase 1, SLA 72h privacy request, trình bày hóa đơn xác nhận với kế toán trưởng tenant (D-FEE.2) |
| Phụ thu bị hiểu sai là phí sàn/trung gian | Cấu trúc D-FEE: phụ thu = doanh thu bên bán, cùng hóa đơn order, Vạn An không chạm dòng tiền; chủ trương minh bạch trên chứng từ là bằng chứng nghiệp vụ |
| Owner shop cấu hình phí sai (nhầm % cao) | Ceiling kỹ thuật + confirm 2 bước khi đổi mức phí + audit log + hiển thị mức phí hiện hành cho khách trước checkout |
| Scope creep do reuse phức tạp | Mỗi phase ship được độc lập; strict mode isolation theo governance |
| Loyalty Silo/Alliance confusion | D-VIP1 chốt Silo default; không đụng Alliance |
| `Customer` dual role (tenant entity + global identity) drift | D-ID1 documented contract + architecture tests |

---

# 16. FINAL ARCHITECTURAL DECISION — v2.0

Vạn An Priority v2.0 = **một consent & privacy engine mới (phần lõi duy nhất cần xây) + một lớp trải nghiệm mỏng phía trên nền tảng đang chạy production**: identity tiered-trust, loyalty ledger/tier/missions, booking, QR check-in, conversation/voice, push notification, metering/payment, audit — tất cả đã tồn tại.

**Không xây lại bất kỳ hệ thống nào đã có. Không BLE — presence hoàn toàn bằng QR/geofence + push hiện có. Phụ thu VIP là doanh thu phí phục vụ của bên bán, cấu hình động bởi owner shop, tuyệt đối không hardcode. Trải nghiệm premium = elevation trong cùng một KhachLink PWA (`priority.khachvip.online` → Priority Hub), không app riêng — "luxury is service, not skin". Không triển khai bất kỳ tính năng nào đọc cross-tenant data trước khi Consent + Tenant Isolation tests pass.**

**Quyết định triển khai:** Phase 0 hoàn tất (audit trong tài liệu này) → bắt đầu Phase 1 (Consent & Privacy Foundation) khi chủ dự án phê duyệt SRS này.

**END OF SRS v2.0**
