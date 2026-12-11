# MASTER PLAN — COMBO ĂN SÁNG TRẢ TRƯỚC (MVP)

> 📋 PROPOSED (2026-12-11) · SRS: `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` (active) — `SRS_Breakfast_Fast_Payment_Prepaid_Meals_v1.0.md` SUPERSEDED
> Mục tiêu: bán combo N suất trên KhachLink storefront → trả QR 1 lần → khách nhận suất bằng thẻ QR quét tại ShopERP POS. Reuse tối đa, MVP trước — mở rộng sau pilot.
> TDD: mọi phase code viết test fail trước (đặc biệt redeem atomic + idempotency).

---

## ĐÃ KIỂM CHỨNG TRONG CODE (audit nhanh 2026-12-11)

| Cần | Có sẵn | Dùng |
|---|---|---|
| VietQR theo đơn | `VietQrService` + `VietQrController` + `QrPaymentModal.razor` | Reuse trực tiếp |
| Xác nhận thanh toán | `WebhookController /api/webhooks/payment` (manual) + `PaymentGatewayService`/Tingee (verified nếu tenant config) | MVP = manual confirm như POS hiện tại |
| Quét QR camera | `ShopERP/wwwroot/js/lib/qr/html5-qrcode.min.js` + `qr-scanner.js` (Guard/Scan) | Reuse JS interop |
| Khách không app | `Customer` guest stub + DeviceId + `CustomerMergeService` | Gắn combo vào CustomerId |
| Order → kitchen/POS | Order + OrderItem + `pending→confirmed→preparing→ready` | Redemption tạo Order flag `PaidByCombo` |
| Thu trước → doanh thu | `Order.DepositPaidAmount` + `CreateDepositOffset` (3387) | Pattern kế toán combo |

**KHÔNG reuse:** `RedemptionService`/Loyalty (đổi điểm thưởng ≠ tiền trả trước).

**Ownership chốt:** Combo ledger host = **ShopERP SQLite** (redeem atomic cùng DB với order). Gateway chỉ relay payment webhook nếu dùng Tingee.

---

## GIAI ĐOẠN

### P0 — Audit & chốt quyết định (ANALYZE, không code)
- Xác nhận lại reuse matrix trên (đã có evidence — chỉ verify thêm: `QrPaymentModal` confirm path, `CustomerMergeService` behavior với guest combo, `html5-qrcode` init pattern từ `Guard/Scan.razor.cs`)
- Chốt D1 confirm mode (manual trước / Tingee sau) · D2 entity shape (ComboTemplate/CustomerCombo/ComboRedemption + Order.PaidByCombo flag hay OrderType) · D3 accounting posting (3387 theo DepositOffset pattern — chi tiết chốt với Tech Lead, KHÔNG tự ý hạch toán) · D4 thẻ gắn Customer (có tên đối chiếu) hay vô danh
- Deliverable: decision log + danh sách file dự kiến → user duyệt → P1

### P1 — Domain + Service (Gate 5 — TDD)
- Entities mới: `ComboTemplate`, `CustomerCombo` (snapshot điều khoản lúc mua), `ComboRedemption` — single-identity pattern (`Id = BusinessKey.Value`, `builder.Ignore`)
- `ComboService` (ShopERP SQLite): CreateTemplate · Purchase (sau payment confirm, idempotent) · **RedeemAsync** (atomic: check tenant + thẻ active + số dư > 0 → trừ + ghi redemption + tạo Order flag trong 1 transaction) · ReverseLastAsync (chỉ redemption mới nhất, cùng ca) · LockCard/ReissueCard
- **Tests viết TRƯỚC (TDD):** redeem bình thường · hết suất từ chối · thẻ khóa/sai tenant từ chối · **concurrent redeem suất cuối → chỉ 1 thắng** · **retry cùng idempotency key → không trừ lặp** · hoàn lượt không hoàn 2 lần · snapshot giữ nguyên khi sửa template
- Migration additive (ShopERP): 3 bảng mới + cột `Order.PaidByComboId` (nullable)
- **Gate 5:** Domain entity mới → cần Tech Lead duyệt trước khi implement

### P2 — UI (ShopERP POS + KhachLink storefront)
- ShopERP: `/pos/combo-redeem` (camera scan reuse qr-scanner.js + gõ tay + 1 nút "Giao N suất" + âm thanh + hoàn lượt) · `/pos/combos` (template CRUD đơn giản + danh sách combo đã bán + khóa/cấp lại mã)
- KhachLink: card "Combo khách quen" trên storefront (sau header, trước menu — giống layout take-away) → mua = flow order `ComboPurchase` reuse checkout + `QrPaymentModal` → màn xác nhận hiển thị QR to + "Tải ảnh thẻ"
- UI Platform components only · E2E spec `6_Testing/e2e-tests/` (Gate 4 — viết sau khi implement xong, Playwright isolation)
- Tests: component tests (nút disable khi đang xử lý, hiển thị số dư mới) + service-level đã cover ở P1

### P3 — Pilot 1 quán
- In thẻ mẫu, bán 5–10 combo đầu, đo: thời gian quét→xác nhận, lỗi quét, trừ nhầm, phản hồi người bán
- RV production theo `.devin/rules/runtime-verification.md` (STOP ở lớp lỗi đầu tiên)

### DEFER (ghi nhận, không làm trong MVP)
Tingee auto-confirm cho đơn lẻ · hoàn tiền phần chưa dùng · gói liên quán · thẻ vô danh · offline redeem · báo cáo nâng cao

---

## RỦI RO & KIỂM SOÁT

| Rủi ro | Giảm thiểu |
|---|---|
| QR tĩnh bị sao chép | MVP chấp nhận (món nhỏ + thẻ hiển thị tên khách đối chiếu) + khóa/cấp lại; KHÔNG quảng bá "chống gian lận" |
| Trừ lặp/âm số dư | Atomic transaction + idempotency key + test concurrent trên SQLite thật (P1) |
| Nhầm tiền combo với doanh thu | Posting 3387 theo DepositOffset pattern — chốt chi tiết D3 trước P1 |
| Ép sai RedemptionService/Loyalty | Đã loại — entity mới chuyên biệt |
| Cross-DB transaction | Ledger ở ShopERP SQLite; payment confirm đến qua flow hiện có |

## ACCEPTANCE CHUNG
- [ ] SRS §8 (9 điều kiện nghiệm thu) PASS — đặc biệt: retry không trừ lặp, hết suất không lỗi, tenant isolation
- [ ] guard-check + build project bị đụng + tests PASS mỗi phase
- [ ] Pilot 1 quán thật chạy được trước khi mở rộng

## TASK CARDS
- `docs/AI/tasks/breakfast_combo/task_bc0_audit.md` — P0
- `docs/AI/tasks/breakfast_combo/task_bc1_domain_service.md` — P1 (TDD)
- `docs/AI/tasks/breakfast_combo/task_bc2_ui.md` — P2
- `docs/AI/tasks/breakfast_combo/task_bc3_pilot.md` — P3
