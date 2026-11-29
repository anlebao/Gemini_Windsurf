# TASK CARD: W4 — Preference Memory "quán nhớ khách" (SKELETON — refine khi mở wave)

> Created: 2026-11-29 · Status: DRAFT — refine sau W1 (cần QuickSheet API) · Master plan §3-W4 · SRS §12
> FR coverage: **FR-PM1..PM6, PM8** + **D8, D9, D10** · FR-PM7 (structured v2) gated W6

## Scope

1. **FR-PM1** endpoint `GET /api/customer-preferences/me?tenantId=` trong ShopERP — pattern `CustomerContextController` (CB10): query `CustomerId OR CustomerDeviceId`, group `OrderItem.Notes`/`ItemNoteText` theo ProductId lấy **note mới nhất không rỗng** + số đơn + last-visit. Fail-open. Cache + invalidate theo pattern `CustomerRecommendationService` (M5).
2. **D8 confidence:** note rỗng không xoá memory; giảm confidence sau 2 đơn liên tiếp không-note → chip hiển thị mờ.
3. **FR-PM2 + D10 buyer:** memory chip trong Quick Sheet "♥ Lần trước: ít cà phê [Dùng lại]" — 1 chạm apply; toast cảm xúc giới hạn 1 lần/phiên.
4. **FR-PM3 + D9 seller:** banner trên board card "KHÁCH QUEN · đơn #N — lần trước: …" + nút confirm copy note vào đơn hiện tại (**không bắt buộc** — vòng lặp tự học khép kín, xem SRS §12.3). Reuse notes-block pattern CB7.
5. **FR-PM6 privacy:** chỉ match cùng tenant; test cross-tenant không lộ.
6. **FR-PM8 KPI:** MeterOnly events memory-hit / memory-confirm / memory-apply.

## Dependencies

- W1 (QuickSheet component host), W2 (board card host), W3 (reorder prefill FR-PM4).

## Test/RV (skeleton)

- Unit: extraction latest-note-per-product, confidence decay, cross-tenant isolation (bắt buộc).
- E2E `takeaway-memory.spec.ts`: đơn 1 có note → đơn 2 chip hiện → apply → staff banner confirm.
- RV L1 endpoint shape · L4 kịch bản 2-đơn trên pilot tenant Vạn An Cafe.
