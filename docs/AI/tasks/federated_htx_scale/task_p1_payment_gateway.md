# TASK CARD: P1 — PAYMENT GATEWAY TÍCH HỢP (thay VietQR thủ công khi scale)

> Created: 2026-10-21 (master plan Track A3)
> Status: PLANNED — await approval
> **Blocker cho:** Reseller/thu hộ scale + phí % giao dịch (rủi ro trung gian thanh toán NĐ 52/2024)

## 1. GOAL & CONTEXT

- **Vấn đề:** Luồng Reseller hiện tại = khách chuyển VietQR thủ công → admin bấm `confirm-external-payment` (đã verify `CommerceModeController`). Tiền về tài khoản công ty rồi chi lại cho shop = **chạm vùng trung gian thanh toán không phép** khi scale (NĐ 52/2024/NĐ-CP, sửa NĐ 24/2024).
- **Mục tiêu:** chọn + tích hợp cổng thanh toán **được NHNN cấp phép** hỗ trợ split-payment/sub-merchant (tiền tách thẳng về shop, platform giữ phần phí — không đỗ trên tài khoản trung gian).
- **Đã verify code:**
  - `PaymentMethodConstants`: CASH / VIETQR / CREDIT_CARD / COD / EXTERNAL — chưa có gateway thật.
  - `RefundOrchestrationService`: ghi rõ *"No payment provider integration → TODO v3.0"*.
  - `confirm-external-payment` có dedup `VietQR_TransactionId` — pattern idempotency đã sẵn để tái dùng cho webhook.
  - Adapter pattern tồn tại cho e-invoice (`IEInvoiceProvider` + registry) — replicate cho payment: `IPaymentProvider` + factory.

## 2. WORKFLOW ROUTING

- **Workflow:** `newfeaturebuild.md` (ANALYZE → IMPLEMENT)
- **Skills:** `outbox-pattern-implementation` + `domain-integrity-validation`

## 3. SCOPE

### 3.1 Phase A — Đánh giá & chọn (pure analysis, không code)
- [ ] So sánh candidates có giấy phép trung gian thanh toán NHNN: **payOS, 9Pay, VNPay, ZaloPay, SePay**:
  - Hỗ trợ sub-merchant/split settlement? (điều kiện sống còn cho mô hình thu hộ)
  - Webhook đối soát tự động + idempotency
  - Phí giao dịch + phí tích hợp vs ticket size nông thôn
  - KYC/merchant onboarding API (onboard shop hàng loạt?)
  - Refund API (cho `RefundOrchestrationService` TODO v3.0)
- [ ] **Deliverable:** bảng so sánh + recommendation + legal sign-off về flow tiền (ai nhận tiền, ai xuất HĐ, ai chịu refund/chargeback — link A2).

### 3.2 Phase B — Tích hợp (sau khi chọn provider)
- [ ] `IPaymentProvider` interface + adapter cho provider đã chọn (theo pattern `EInvoiceProvider`).
- [ ] Webhook endpoint có verify signature + idempotent (tái dùng pattern `VietQR_TransactionId` dedup + Outbox).
- [ ] Split settlement: giao dịch → tiền shop về sub-account shop, phí platform về sub-account platform.
- [ ] `RefundOrchestrationService`: nối TODO v3.0 → refund qua provider API.
- [ ] External flow giữ VietQR thủ công làm fallback pilot.

### 3.3 Tests
- [ ] Webhook: idempotent (duplicate delivery), invalid signature reject, order không tồn tại → DLQ.
- [ ] Split math: gross = shop_net + platform_fee, làm tròn.
- [ ] Refund partial/full.

## 4. OPEN DECISIONS

| # | Câu hỏi |
|---|---|
| Q1 | Provider nào? → quyết sau Phase A |
| Q2 | Vạn An đứng merchant-of-record hay mỗi shop là merchant riêng? → quyết với luật sư (ảnh hưởng A2: ai xuất HĐ) |
| Q3 | Phí % giao dịch — gắn vào pricing model nào? |

## 5. CONSTRAINTS

- KHÔNG để tiền khách vào tài khoản trung gian công ty khi chưa có phương án pháp lý — Phase B phải implement split/sub-merchant.
- Webhook bắt buộc idempotent + signature verification.
- Refund flow phải khớp ledger append-only (reversal entry, không sửa giao dịch gốc).

## 6. DoD

- [ ] Provider được chọn có văn bản pháp lý xác nhận flow không vi phạm NĐ 52
- [ ] Order paid qua gateway → auto-confirmed qua webhook (không cần admin bấm)
- [ ] Split settlement chạy end-to-end trên staging
- [ ] Refund qua API

## 7. PHASE A FINDINGS — 2026-12-08 (research, không code)

### 7.1 Bảng so sánh provider

| Provider | Giấy phép TGTT | Mô hình tiền | Sub-merchant / split | KYC shop | Phí | Webhook/idemp | Refund API |
|---|---|---|---|---|---|---|---|
| **payOS** (Casso) | **Không** — A2A, không phải TGTT | Tiền thẳng về TK ngân hàng của merchant (không qua Casso) | Không split — mỗi shop 1 tài khoản payOS; có `x-partner-code` cho chương trình đối tác tích hợp | Nhẹ: CCCD + TK ngân hàng; đăng ký ~30' | Rất thấp (được bank tài trợ, "free 99%" so với cổng truyền thống) | Webhook realtime + HMAC signature + orderCode dedup | Có kênh chi (payout API) |
| **SePay** | **Không** — "không phải trung gian thanh toán" | Tiền thẳng về TK merchant | Không — mỗi shop link bank riêng; VA chỉ gắn vào TK chính | Nhẹ cho VietQR; NAPAS/thẻ cần hồ sơ | Phí cố định/giao dịch (VietQR) | Webhook + `id` dedup (retry-safe) | Không phải focus |
| **9Pay** | **Có** (60/GP-NHNN) — đủ dịch vụ ví+cổng+**thu chi hộ** | Tiền qua tài khoản đảm bảo 9Pay (hợp pháp vì họ được phép) | **Có — marketplace split-payment nêu rõ trong docs** + C&D (collection & disbursement) | Nặng hơn (hợp đồng TGTT) | MDR thương lượng | Có | Có payout API |
| **VNPay** | **Có** (15/70/GP-NHNN) | PSP giữ tiền T+1/T+2 settlement | Không public sub-merchant API — custom enterprise deal | Nặng | ~1-1.5% ngành | IPN + secure hash | Refund qua merchant tool/API |
| **ZaloPay** | **Có** (Zion) | PSP giữ tiền | Không public — merchant onboarding từng shop riêng (ĐKDN + CCCD + ảnh địa điểm — nặng cho HKD nông thôn) | Nặng | 1.0-1.2% | Callback MAC | Có refund API |

### 7.2 Hai mô hình pháp lý — quyết định kiến trúc tiền

- **Model D (direct-to-shop):** provider KHÔNG giữ tiền (payOS/SePay A2A) — khách chuyển thẳng vào TK của shop/HTX. Platform không đứng vào luồng tiền → **không chạm NĐ 52**. Phí platform thu riêng qua hóa đơn SaaS (đã có trong A2 matrix: `SaasFeeBilling` → VatInvoice). Shop tự là merchant-of-record → shop xuất HĐ (A2 `OrderSale` đã map).
- **Model S (sub-merchant/aggregator):** platform ký với TGTT có phép (9Pay C&D) — tiền đi qua tài khoản đảm bảo của đơn vị ĐƯỢC PHÉP → platform sạch pháp lý nhưng tiền qua trung gian có phép. Cho phép split tự động (platform fee trừ nguồn).

### 7.3 Recommendation

**Chọn Model D + payOS cho pilot/G0, giữ Model S (9Pay) là đường scale.**

Lý do:
1. HTX là pháp nhân có TK ngân hàng riêng → HTX tự làm merchant payOS, tiền về thẳng HTX (đúng Luật HTX — tiền không qua platform).
2. Onboarding nhẹ nhất (CCCD + TK, ~30') phù hợp nông thôn; phí thấp nhất cho ticket nhỏ.
3. Phí SaaS platform thu qua invoice riêng (A2 đã map `SaasFeeBilling` → HĐGTGT Vạn An xuất cho HTX) — không cần split.
4. `x-partner-code` của payOS cho phép platform tích hợp 1 lần, nhiều merchant (multi-HTX scale sau).
5. 9Pay dự phòng cho mô hình aggregator khi có nhiều shop nhỏ lẻ không tự KYC được — cần thương lượng MDR + sub-merchant contract.

**Q1 → payOS (pilot) / 9Pay (scale, đánh giá lại khi volume lớn).**
**Q2 → shop/HTX là merchant-of-record** (Model D): platform chỉ là phần mềm + billing SaaS — sạch NĐ 52, khớp A2 (issuer = seller tenant). Nếu sau này sang Model S → mở lại câu hỏi ai xuất HĐ.
**Q3 → phí % giao dịch KHÔNG nên gắn vào Model D** (platform không giữ tiền → không có cơ chế trừ nguồn); phí platform = SaaS/phần trăm trên invoice định kỳ (gắn metering vanan-metering đã có).

### 7.4 Ghi chú cho Phase B (khi được duyệt)

- `IPaymentProvider` adapter: payOS = create-payment-link (QR theo đơn) + webhook HMAC-SHA256 verify + `orderCode` idempotency (tái dùng `VietQR_TransactionId` dedup pattern).
- Per-shop credential: `TenantPaymentConfig` (clientId/apiKey/checksumKey per tenant) — shop tự đăng ký payOS, platform chỉ cầm key.
- Webhook endpoint `POST /api/payments/payos/webhook`: verify signature → map orderCode→Order → auto-confirm (bỏ bước admin bấm `confirm-external-payment`) → Outbox.
- VietQR thủ công giữ làm fallback (đã có sẵn flow).

## 8. PHASE B PIVOT — 2026-12-08 (user directive: hệ thống đã tích hợp Tingee)

- Tingee đã tích hợp trong `8_Metering` (P8 topup payment-link, P9 dynamic QR qua VA, P12 VA reconciler) với webhook HMAC-SHA512(`timestamp:body`) + signature verify + retry-safe handling.
- Tingee **Master Merchant API**: platform tạo merchant con + shop qua API (`merchantId`/`shopId`), VA gắn TK ngân hàng thật của từng shop; `accountType` hỗ trợ `business-household-account` (HKD). → Model D giữ nguyên: tiền về thẳng TK shop, không qua platform → sạch NĐ 52.
- **Quyết định: Phase B dùng Tingee thay payOS.** Secrets ở platform-level env (`Tingee__ClientId/ClientSecret` — đã có trong metering config); per-tenant `PaymentProviderConfig` chỉ giữ `MerchantId/ShopId/VaAccountNumber/BankBin`, không giữ secret.
- `GatewayPayment.ProviderOrderCode` là `string` (Tingee billId/orderId). Webhook endpoint Gateway-side replicate pattern `TingeeWebhookService` (không xuyên boundary metering — metering chỉ phục vụ phí nền tảng).
- 9Pay vẫn giữ là đường scale aggregator (Model S) nếu cần trừ phí nguồn.

## 9. IMPLEMENTATION LOG — Phase B (Tingee) 2026-12-08

- **Domain** `PaymentAggregate/GatewayPayment.cs`: `PaymentProviderConfig` (Provider + MerchantId/ShopId/VaAccountNumber/VaBankBin — no secrets) + `GatewayPayment` (ProviderOrderRef string, Pending→Paid/Failed/Expired).
- **Provider** `3_CoreHub/Services/Providers/Payments/`: `IPaymentProvider` (mirror IEInvoiceProvider) + `TingeeProvider` — HMAC-SHA512(ts:body) sign/verify, `v1/payment-gateway/create-link` với merchantId/shopId khi có; `TingeeGatewayOptions` từ env `Tingee__*` (chung metering).
- **Service** `Services/Payments/PaymentGatewayService.cs`: CreateLink (idempotent reuse Pending cùng order+amount; amount=SellPrice+DeliveryFee; orderRef=`GP{orderId:N}`) + HandleTingeeWebhook (verify→match→amount check→MarkPaid+`ConfirmExternalPaymentAsync`). WebhookResult 7 trạng thái.
- **API** `PaymentsWebhookController`: `POST /api/payments/tingee/webhook` [AllowAnonymous], auth=signature; url-validation reject nhẹ; retry-safe responses.
- **EF** `PaymentGatewayConfiguration` + migration `20261208141527_PaymentGateway` (2 bảng, unique (Provider,OrderRef), partial unique (TenantId,Provider) WHERE IsActive).
- **DI** Program.cs ~1399: TingeeGatewayOptions singleton + HttpClient IPaymentProvider→TingeeProvider + PaymentGatewayService scoped.
- **Tests** `PaymentGatewayTests.cs`: 13/13 — signature verify/tamper/wrong-secret/non-success, create-link headers+merchantId, lifecycle pending/replay/no-config/happy/replay-webhook/bad-sig/unknown-ref/amount-mismatch.
- **Còn lại (Phase C):** admin UI cấu hình merchant per tenant + nút "Tạo link thanh toán" trên order + dynamic QR (v1/generate-dynamic-qr khi tenant có VA) + RV prod khi có Tingee creds thật.
