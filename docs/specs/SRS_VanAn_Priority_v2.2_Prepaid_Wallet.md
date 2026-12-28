# SRS — VanAn Priority v2.2: Prepaid Wallet & Pricing Economics

**Status:** Approved direction (user decisions 2026-12-23) — implementation in progress
**Supersedes:** economic assumptions trong SRS v2.1 §ONB-1/ONB-2 (flat subscription)
**Phụ thuộc:** SRS v2.1 (mechanism toggle architecture PR6A vẫn áp dụng nguyên)

---

## 1. Mô hình kinh tế đã chốt (user decisions)

| Quyết định | Giá trị |
|---|---|
| **Tất cả đều là prepaid credit** — vé pilot lẫn membership cùng một model ví | Không còn flat subscription |
| **Membership annual** | 1.900.000đ/lần nạp |
| **Membership monthly** | 300.000đ/lần nạp |
| **Vé pilot** | 50.000đ — credit **hết hạn sau 7 ngày**, phần còn lại mất |
| **Phí sử dụng** | Mỗi check-in VIP tại tenant trừ credit theo giá **tenant tự quy định** |
| **Không hoàn tiền** — mọi credit đều non-refundable | Rollover: credit membership chuyển kỳ khi gia hạn |
| **KHÔNG có bonus x1.5** (đã hủy) | Thay bằng discount |
| **Discount cho khách mua gói annual** | Giảm 10–15% phí check-in, **mức cụ thể do tenant thiết lập** |
| **Settlement Vạn An ↔ tenant** | Định kỳ tuần/tháng — **chưa chốt chiều tiền, làm ví trước**; ledger phải ghi đủ attribution từ ngày đầu |

## 2. Ràng buộc pháp lý (non-negotiable design constraints)

1. **Thuật ngữ:** TUYỆT ĐỐI không dùng "ký quỹ/tiền gửi/lãi suất" trong code + UI + docs. Dùng **"nạp credit VIP"**, đơn vị hiển thị là đồng nhưng bản chất là credit dịch vụ — không quy ra tiền mặt ở bất kỳ đâu
2. Credit **không hoàn, không chuyển nhượng, không đổi ra tiền** — ghi rõ trong Terms khi khách nạp
3. Dịch vụ bán cho khách = **dịch vụ ưu tiên của nền tảng Vạn An** (closed-loop), không phải thu hộ tenant — tránh vùng tiền điện tử/trung gian thanh toán (NĐ 52/2013)
4. Hóa đơn VAT xuất **một lần khi nhận tiền nạp** (NĐ 123/2020) — burn-down sau đó là phân bổ nội bộ, không xuất thêm HĐ
5. Settlement với tenant sau này phải là quan hệ **B2B có hợp đồng + tenant xuất HĐ cho Vạn An** — design ledger không quyết định trước chiều tiền
6. Cần ý kiến pháp chế/kế toán xác nhận trước khi launch production: hạch toán doanh thu chưa thực hiện (TK 3387), đăng ký khuyến mãi nếu có

## 3. Data model

### 3.1 PriorityCreditAccount (mới — global, PG-only, TenantId.Empty)

```
AccountId (single-identity) | CustomerId (unique) | BalanceVnd (decimal)
Version (optimistic concurrency) | audit fields
```
- Một khách tối đa 1 account, tạo lazy khi nạp lần đầu
- Balance KHÔNG BAO GIỜ update trực tiếp ngoài luồng ledger

### 3.2 PriorityCreditLedger (append-only — hard rule giống AccountingEntry)

```
EntryId | AccountId | TenantId (Empty = platform-level entry)
Kind: Purchase | Burn | Expiry | Adjustment
AmountVnd (signed: + nạp, − trừ) | BalanceAfterVnd (snapshot)
ReferenceType + ReferenceId (payment link / checkin session / batch expiry)
IdempotencyKey (unique — mọi mutation dedupe)
Note | CreatedAt (KHÔNG có UpdatedAt — immutable)
```
- **Attribution cho settlement tương lai:** entry Burn ghi TenantId của nơi check-in + ReferenceId = PrioritySessionId → đủ data xây settlement report mà không migrate lại
- Adjustment chỉ SystemAdmin tạo, bắt buộc Note lý do

### 3.3 CreditPackage (mở rộng PriorityPlanCatalog đã có từ PR6A — KHÔNG entity mới)

PlanCatalog đã có: code, name, priceVnd, durationDays, isActive. Bổ sung additive:

```
ExpiryPolicy: CreditExpiresWithDuration | CreditRolloverOnRenew
GrantsAnnualDiscount: bool
SortOrder int
```
- Seed plans (giá từ user decision):
  - `vip-ticket-week`: 50.000đ, 7 ngày, ExpiryPolicy=CreditExpiresWithDuration, discount=false — mechanism **VipTicket**
  - `vip-member-monthly`: 300.000đ, 30 ngày, rollover, discount=false — mechanism **Subscription**
  - `vip-member-annual`: 1.900.000đ, 365 ngày, rollover, **discount=true** — mechanism **Subscription**

### 3.4 Tenant config mở rộng (TenantPriorityConfig — additive)

```
VipCheckinFeeVnd decimal (default 0 — tenant tự đặt giá mỗi lần check-in)
AnnualDiscountPercent int? (null/khoảng 10–15 — chỉ áp cho annual passholder)
```

### 3.5 Quan hệ với PriorityMembership/Subscription hiện có

- `PrioritySubscription` PR3B giữ nguyên cho lifecycle payment (link, webhook, activate) — purchase credit chạy QUA subscription flow: payment confirm → Activate + **grant credit vào ví** theo plan snapshot
- Membership Active = đang trong thời hạn gói; credit balance là khái niệm độc lập (có thể hết credit mà vẫn còn hạn member, và ngược lại vé hết hạn → credit vé mất)
- Annual passholder status: suy ra từ subscription Active có plan.GrantsAnnualDiscount — KHÔNG thêm entity

## 4. Luồng nghiệp vụ

### F1 — Nạp credit (mua gói)
```
Khách chọn gói (plan picker) → SubscribeAsync(planCode) → payment link Tingee/VietQR
→ webhook confirm → subscription Activate + ledger Purchase +amount (idempotent qua paymentId)
→ e-invoice VAT xuất 1 lần (reuse pipeline PR3B)
```
- Mechanism gate: plan thuộc VipTicket → check `VipTicket`; Subscription → check `Subscription` (global-only vì platform-level)

### F2 — Burn-down khi check-in
```
Check-in thành công (bất kỳ method) → hook post-checkin:
  fee = tenant.VipCheckinFeeVnd
  nếu fee > 0 và khách là VIP (member Active hoặc vé còn hạn):
    nếu annual passholder và tenant.AnnualDiscountPercent có giá trị:
      fee = fee × (1 − discount%)
    ledger Burn −fee (TenantId=tenant, ReferenceId=session, idempotency=sessionId)
    balance insufficient → KHÔNG chặn check-in (grace degradation: trừ âm tối đa = 0 floor, log low-balance event)
```
- Quyết định thiết kế: **check-in không bao giờ bị chặn vì hết credit** — trải nghiệm VIP không được gãy giữa chừng; số dư âm không cho phép, burn chỉ trừ đến floor 0 và đánh dấu `partial` trong Note. (Có thể revisit sau pilot.)

### F3 — Expiry vé
```
Worker quét hàng giờ: credit vé (plans CreditExpiresWithDuration) quá duration
kể từ purchase mà chưa dùng hết → ledger Expiry −remainder, ReferenceType=plan
```
- Expiry tính trên **phần credit của gói vé**, không ảnh hưởng credit membership trong cùng ví
- ⚠️ Để tách được phần nào là credit vé vs membership: ledger Purchase ghi ReferenceType=plan+planCode; khi Burn, trừ theo thứ tự **credit sắp hết hạn trước** (FEFO). Tracking per-lot → xem §5 thiết kế lot

### F4 — Rollover membership
- Credit membership không expire trong thời hạn gói; khi gia hạn gói mới, balance cũ giữ nguyên (không làm gì — rollover là default vì ví không reset)
- Không gia hạn: credit membership giữ nguyên hiệu lực **vô hạn** cho đến khi dùng hết (vì không hoàn tiền + không hứa expiry — tránh tranh chấp "tiền của khách"). Chính sách này có thể siết lại sau bằng Terms, nhưng pilot chọn phương án an toàn nhất về mặt pháp lý/tranh chấp

## 5. Thiết kế lot (credit lots) — FEFO

Vì vé hết hạn còn membership không, ví cần biết credit nào thuộc lot nào:

### 5.1 PriorityCreditLot (mới)
```
LotId | AccountId | PlanCode | PurchasedAt | ExpiresAt (null = không hết hạn)
GrantedVnd | RemainingVnd | Status: Open | Exhausted | Expired
```
- Ledger vẫn là source of truth cho audit; lot là projection vận hành để tính FEFO + expiry
- Burn: duyệt lot Open theo ExpiresAt asc null-last → trừ lot sắp hết hạn trước, ghi ReferenceId lot vào ledger entry (json Note hoặc cột phụ)
- Expiry worker: lot Open quá ExpiresAt → Status=Expired, ledger Expiry −RemainingVnd

## 6. Discount annual (10–15% tenant-configurable)

- `TenantPriorityConfig.AnnualDiscountPercent` int? — tenant owner set trong priority settings, validate range 10–15 (null = không giảm)
- Áp khi: khách có subscription Active thuộc plan `GrantsAnnualDiscount=true` tại thời điểm check-in
- Snapshot discount% áp dụng vào ledger entry Note (audit: giá gốc, % giảm, giá thu)

## 7. Settlement (DEFERRED — thiết kế data sẵn, chưa build)

- Ledger Burn có TenantId + AmountVnd + thời điểm → settlement report = group by tenant theo tuần/tháng
- Chiều tiền chưa chốt (user defer) — khi chốt mới build: tenant statement view + đối soát + ký hiệu HĐ B2B
- Không build bất kỳ chuyển tiền tự động nào trong phase này

## 8. Mechanism gate mapping

| Mechanism (PR6A enum đã có) | Gate điểm nào |
|---|---|
| `Subscription` | Mua gói membership monthly/annual |
| `VipTicket` | Mua vé pilot |
| Check-in mechanisms (CI-A…D) | Không đổi — burn-down xảy ra sau check-in bất kể method |
| Wallet burn-down | Không có toggle riêng — tenant muốn không thu phí thì đặt fee=0 |

## 9. Acceptance criteria

- AC-2.2.1: Mua vé 50k → payment confirm → ví +50k, lot expiry = now+7d, invoice xuất 1 lần, replay webhook không double-grant
- AC-2.2.2: Check-in tại tenant fee 20k → burn đúng 20k từ lot sắp hết hạn trước, ledger có TenantId + session ref
- AC-2.2.3: Annual passholder check-in tại tenant discount 15% → thu 85% giá gốc, ledger note đầy đủ snapshot
- AC-2.2.4: Credit vé còn 30k sau 7 ngày → expiry worker trừ 30k, lot Expired, không đụng credit membership
- AC-2.2.5: Balance 5k, fee 20k → burn partial 5k về 0, check-in vẫn thành công
- AC-2.2.6: Mechanism VipTicket global OFF → endpoint mua vé 503, mua membership vẫn được
- AC-2.2.7: Ledger append-only — không có endpoint update/delete; adjustment chỉ SystemAdmin + bắt buộc lý do
- AC-2.2.8: Không một chuỗi nào trong UI/API gọi là "ký quỹ/tiền gửi/lãi"

## 10. Implementation phasing

```
PR6C1 — Wallet foundation: CreditAccount + Ledger + Lot entities/migrations,
        grant/burn/expiry services, FEFO logic, tests domain-level
PR6C2 — Vé pilot: plan catalog extension + seed, purchase qua subscription flow,
        expiry worker, UI plan picker (vé only), e2e purchase test
PR6C3 — Membership packages + burn-down hook check-in + discount tenant config
        + tenant owner UI fee/discount settings
PR6C4 — (deferred) Settlement report + B2B flow — chờ quyết định chiều tiền + pháp chế
```

## 11. Open questions còn lại

| # | Câu hỏi | Trạng thái |
|---|---|---|
| OQ-3 | Kế toán grant tặng — ĐÃ CHỐT: chi phí marketing tenant, platform audit-only | ✅ |
| Settlement | Chiều tiền + khung B2B | ⏸ user defer — ví trước |
| Pháp chế | HĐ VAT timing, TK 3387, đăng ký KM | ⏸ cần confirm trước launch production (không block pilot) |
| OQ-5 | Multi-tenant cùng tọa độ (PR6E) | ⏸ chưa trả lời |
