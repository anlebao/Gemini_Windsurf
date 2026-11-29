# TASK CARD: W3 — Pickup Ticket + Reorder + Checkout fast path (SKELETON — refine khi mở wave)

> Created: 2026-11-29 · Status: **W3-1/2/3/4/5 DONE (2026-11-29) — `63ad0914`+`1598d2ea` · CD SUCCESS · RV regression 10/10 PASS** · Master plan §3-W3 · SRS §4.4/§4.5
> FR coverage: **FR-B7, B8, B9, B10** + **D1, D2, D3, D4**
> Commits: `63ad0914` (W3-1/2/4) · `8c4f3952` (RV spec) · migration `AddPickupCodes`

## Scope

1. **D1 — mã lấy đồ app-layer:** counter per-tenant per-day trong order-create/sync path (`OrderSyncSubscriber`/create), reset mỗi ngày, format A04 đọc bằng miệng; expose qua customerorders API. Không đụng Order identity/domain. Unit test: reset/day + concurrency race.
2. **Pickup Ticket page** (mode của `OrderTracking.razor` hoặc page mới): mã font ≥72px, timeline 4 node pending/confirmed/preparing/ready, **polling reuse pattern CB6** (không realtime infra mới), QR đối chiếu, nút nhắn/gọi reuse RealtimeChat/voice FAB.
3. **Reorder card "Đặt lại như cũ"** (FR-B7): khách có đơn completed ≤30 ngày → 1 chạm re-add items + note gần nhất (FR-PM4).
4. **Checkout fast-path additive** (FR-B8): pickup slots Ngay/15/30/hẹn giờ (D2 đơn giản), tên prefill optional (D4), default tiền mặt/QR khi lấy — không bắt buộc trả trước (D3). **Nhánh charity/free-cart/payment hiện có nguyên vẹn (CB5) — additive-only, chạy full checkout test suite mỗi PR chạm file.**
5. **Push khi ready** → deep link Pickup Ticket (FR-B10) — reuse push order-status + delivery record infra.

## Dependencies

- W1 (storefront composition, reorder card host). W2 song song được phần board nhưng RV end-to-end cần mã từ task này.

## Test/RV (skeleton)

- Unit: counter race/reset, slot→payload mapping, reorder re-add correctness.
- E2E `takeaway-pickup.spec.ts`: đặt → vé → timeline tiến khi staff đổi status → push payload deep-link.
- RV L1 API mã đúng format · L4 end-to-end trên pilot.
