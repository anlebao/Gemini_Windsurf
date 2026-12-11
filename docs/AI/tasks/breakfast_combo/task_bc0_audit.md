# TASK CARD BC0 — COMBO ĂN SÁNG: AUDIT & QUYẾT ĐỊNH — ✅ DONE (P0 — ANALYZE ONLY)

> Status: ✅ DONE (2026-12-11) — A1–A8 verified; D1–D5 duyệt (D1 revised: Tingee auto-confirm
> khi có PaymentProviderConfig → fallback manual POS). Gate 5 entities approved → BC1 (commit 3df56ed8).
> SRS `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` · Master plan `docs/AI/plans/breakfast-combo-master-plan.md`
> Mode: ANALYZE — chỉ đọc code, KHÔNG sửa file code, KHÔNG implement.

---

## 1. MỤC TIÊU
Xác nhận reuse matrix trong master plan + chốt 4 quyết định còn mở → deliverable là decision log cho user duyệt trước P1.

## 2. KIỂM CHỨNG CẦN LÀM (đã có sơ bộ, cần đọc kỹ)
| # | Kiểm tra | File bắt đầu |
|---|---|---|
| A1 | `QrPaymentModal` confirm path: manual confirm gọi endpoint nào, đã idempotent chưa? | `5_WebApps/KhachLink/Components/QrPaymentModal.razor`, `2_Gateway/Controllers/WebhookController.cs` |
| A2 | `CustomerMergeService` + guest stub: mua combo không cần đăng nhập → CustomerId tạo thế nào, merge sau này có mất combo không? | `3_CoreHub/Services/CustomerMergeService*` |
| A3 | `html5-qrcode` init/dispose pattern trên ShopERP (Blazor Server — khác WASM KhachLink) | `5_WebApps/ShopERP/Components/Pages/Guard/Scan.razor.cs`, `wwwroot/js/qr-scanner.js` |
| A4 | Flow take-away checkout reuse được cho `ComboPurchase` không (order source type, status, tracking)? | `KhachLink/Pages/Checkout.razor`, `OrderSourceType` enum trong Domain |
| A5 | `Order.PaidByComboId` hay OrderType mới — xem OrderStatus/OrderSource hiện có trước khi đề xuất | `1_Shared/Domain.cs` (Order entity) |
| A6 | `?ref=` capture + `Order.ReferralCode` hoạt động cho đơn ComboPurchase không (preserve qua trang combo-buy → checkout)? | `Store.razor` L1449-1460, `Checkout.razor` L1562+, `SalesmanService.ResolveBareSalesmanCodeAsync` |
| A7 | `QrCodeService.GenerateQRCode` generic endpoint — host ở đâu cho POS in QR (ShopERP có inject được không, hay cần proxy)? | `3_CoreHub/Services/QrCodeService.cs`, `2_Gateway/Controllers/AssistantLinkController.cs` |
| A8 | **DONE** — Tingee verified-confirm đã có production pipeline: `PaymentGatewayService.CreateLinkAsync` + `TingeeProvider` + `PaymentProviderConfig` per-tenant + `PaymentsWebhookController /api/payments/{provider}/webhook` (HMAC verify + amount check + MarkPaid + dedup) | `3_CoreHub/Services/Payments/PaymentGatewayService.cs`, `Providers/Payments/TingeeProvider.cs`, `2_Gateway/Controllers/PaymentsWebhookController.cs`; pattern metering: `8_Metering/.../TingeeWebhookService.cs` |

## 3. QUYẾT ĐỊNH CẦN CHỐT
| # | Q | Đề xuất |
|---|---|---|
| D1 | Confirm mode MVP? | **REVISED — auto-confirm Tingee khi tenant có `PaymentProviderConfig`** (reuse `PaymentGatewayService` Reseller pipeline, KHÔNG viết code payment mới); fallback manual confirm POS khi chưa provision. Điều kiện: quán có merchant account Tingee (ops, không phải code). Min 2.000đ — combo vượt xa |
| D2 | Entity shape? | ComboTemplate + CustomerCombo + ComboRedemption (ShopERP SQLite, single-identity pattern); order liên kết qua `Order.PaidByComboId` nullable thay vì OrderType mới |
| D3 | Accounting posting? | Tiền combo = thu trước; redeem → đối ứng 3387→doanh thu theo pattern `CreateDepositOffset`. Chi tiết TK chốt với Tech Lead — KHÔNG tự ý hạch toán |
| D4 | Thẻ gắn Customer hay vô danh? | Gắn Customer (hiển thị tên để đối chiếu, merge sau này không mất số dư); mã AccessCode opaque revocable |
| D5 | Buy-QR: static link hay QRChannel? | **Static** `/combo-buy/{templateId}` — không token table; revocation = template ngừng bán. `?ref=` reuse attribution sẵn có (A6 verify) |

## 4. DELIVERABLE
- Decision log D1–D4 + bằng chứng file:line cho A1–A5
- Danh sách file dự kiến tạo/sửa ở P1/P2
- Trình user duyệt → mới được vào P1 (Gate 5 cần duyệt Domain entity mới)

## 5. ACCEPTANCE
- [ ] Mọi câu hỏi A1–A5 có evidence path:line, không phỏng đoán
- [ ] D1–D4 được user duyệt
- [ ] Không sửa file code nào trong phase này
