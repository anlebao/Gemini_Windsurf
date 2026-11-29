# TASK CARD: W5 — Polish + W6 KPI/Pilot Gate (SKELETON — refine khi mở wave)

> Created: 2026-11-29 · Status: DRAFT · Master plan §3-W5/W6
> FR coverage: **FR-S7, S9, FR-B11 residual, FR-PM8 dashboard, NFR-2/5** + re-open gates D11/D2/PM7

## Scope

1. Rush-hour mode toggle: compact density, âm thanh lặp, ETA auto-pad per-tenant config, global default +5ph khi queue >5 (D7) — FR-S7.
2. In bill kèm mã lấy đồ — `Orders/PrintBill.razor` — FR-S9.
3. Accessibility pass AA (NFR-5) + desktop responsive pass (NFR-2).
4. KPI dashboard queries từ `OrderStatusHistory` (CB2 — zero instrumentation): confirm latency, ETA accuracy, pickup wait; analytics events: tap-to-order, reorder usage, memory-hit rate.
5. **Re-open gates bằng data:**
   - D11 subdomain pickup hub: reorder-rate ≥25% khách-quen/30 ngày
   - D2 capacity-per-slot: queue data thật
   - FR-PM7 structured preference v2 (governance pattern M7 `ChatLearningSuggestService`): adoption memory-hit cao

## Dependencies

- W1–W4 done; pilot tenant Vạn An Cafe có traffic thật.

## DoD

- Dashboard chạy trên data pilot; gates có con số cụ thể để owner quyết.
